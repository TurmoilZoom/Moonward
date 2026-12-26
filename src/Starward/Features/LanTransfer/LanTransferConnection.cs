using Starward.Features.LanSync;
using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 接收端到发送端的一条加密连接，同一时间只处理一个请求。
/// 网络上的失败一律转成 <see cref="LanTransferException"/>，与读写本机文件的 <see cref="IOException"/> 区分开。
/// </summary>
internal sealed class LanTransferConnection : IDisposable
{

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    private readonly TcpClient _tcp;

    private readonly SslStream _stream;

    private readonly CancellationToken _cancellationToken;


    private LanTransferConnection(TcpClient tcp, SslStream stream, byte[] certificateHash, CancellationToken cancellationToken)
    {
        _tcp = tcp;
        _stream = stream;
        CertificateHash = certificateHash;
        _cancellationToken = cancellationToken;
    }


    /// <summary>连接使用的本机地址，由此可以知道走的是哪个网络。</summary>
    public IPAddress? LocalAddress => (_tcp.Client.LocalEndPoint as IPEndPoint)?.Address;

    /// <summary>对方证书的 SHA-256 指纹。</summary>
    public byte[] CertificateHash { get; }


    /// <summary>
    /// 连接并完成 TLS 握手，还没有验证身份。
    /// </summary>
    /// <param name="route">发送端地址和使用的网络。</param>
    /// <param name="cancellationToken">取消令牌，在连接的整个生命周期内有效。</param>
    /// <exception cref="LanTransferException">连接失败或超时。</exception>
    public static async Task<LanTransferConnection> ConnectAsync(LanTransferRoute route, CancellationToken cancellationToken)
    {
        IPAddress? localAddress = await route.GetLocalAddressAsync(cancellationToken).ConfigureAwait(false);
        var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        SslStream? stream = null;
        try
        {
            if (localAddress is not null)
            {
                // 绑定网卡的地址后，Windows 只从这块网卡发出数据
                tcp.Client.Bind(new IPEndPoint(localAddress, 0));
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            await tcp.ConnectAsync(route.EndPoint.Address, route.EndPoint.Port, timeout.Token).ConfigureAwait(false);
            tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            stream = new SslStream(tcp.GetStream(), false);
            timeout.CancelAfter(HandshakeTimeout);
            byte[]? certificateHash = null;
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = LanTransferProtocol.CertificateHostName,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                // 自签证书过不了系统的校验，身份靠验证码证明，指纹会参与计算
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    certificateHash = certificate?.GetCertHash(HashAlgorithmName.SHA256);
                    return certificateHash is not null;
                },
            }, timeout.Token).ConfigureAwait(false);
            return new LanTransferConnection(tcp, stream, certificateHash!, cancellationToken);
        }
        catch (Exception ex)
        {
            stream?.Dispose();
            tcp.Dispose();
            if (ex is SocketException or IOException or AuthenticationException or InvalidOperationException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new LanTransferException(LanTransferErrorKind.ConnectFailed, ex.Message, ex);
            }
            throw;
        }
    }


    /// <summary>
    /// 发送请求并读取响应。
    /// </summary>
    /// <param name="request">请求。</param>
    /// <param name="timeout">等待响应的时限。</param>
    /// <returns>对方表示成功的响应。</returns>
    /// <exception cref="LanTransferException">对方返回错误，或连接中断。</exception>
    public async Task<LanTransferResponse> ExchangeAsync(LanTransferRequest request, TimeSpan timeout)
    {
        using var stall = new LanTransferStallTimer(_cancellationToken);
        stall.Restart(timeout);
        await GuardAsync(async () =>
        {
            await LanSyncFrame.WriteAsync(_stream, request, LanTransferJsonContext.Default.LanTransferRequest, stall.Token).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        return await ReadResponseAsync(timeout).ConfigureAwait(false);
    }


    /// <summary>
    /// 读取响应。对方读磁盘比较久时会定期发来提示，每次都重新计时。
    /// </summary>
    /// <param name="timeout">等待响应或提示的时限。</param>
    /// <returns>对方表示成功的响应。</returns>
    /// <exception cref="LanTransferException">对方返回错误，或连接中断。</exception>
    public async Task<LanTransferResponse> ReadResponseAsync(TimeSpan timeout)
    {
        using var stall = new LanTransferStallTimer(_cancellationToken);
        LanTransferResponse? response;
        do
        {
            stall.Restart(timeout);
            response = await GuardAsync(() => LanSyncFrame.ReadAsync(_stream, LanTransferJsonContext.Default.LanTransferResponse, LanTransferProtocol.MaxResponseLength, stall.Token)).ConfigureAwait(false);
        }
        while (response is { Ok: true, IsPending: true });
        if (response is null)
        {
            throw new LanTransferException(LanTransferErrorKind.Failed, "Empty response.");
        }
        if (!response.Ok)
        {
            throw response.Error switch
            {
                LanTransferErrorCodes.InvalidCode => new LanTransferException(LanTransferErrorKind.InvalidCode),
                LanTransferErrorCodes.Locked => new LanTransferException(LanTransferErrorKind.Locked),
                LanTransferErrorCodes.Removed => new LanTransferException(LanTransferErrorKind.Removed),
                LanTransferErrorCodes.ProtocolMismatch => new LanTransferException(LanTransferErrorKind.ProtocolMismatch),
                LanTransferErrorCodes.NotFound => new LanTransferException(LanTransferErrorKind.NotFound),
                LanTransferErrorCodes.ItemBusy => new LanTransferException(LanTransferErrorKind.ItemBusy),
                LanTransferErrorCodes.Changed => new LanTransferException(LanTransferErrorKind.Changed) { ActualSize = response.Size, ActualModifiedTime = response.ModifiedTime },
                _ => new LanTransferException(LanTransferErrorKind.Failed, response.Error),
            };
        }
        return response;
    }


    /// <summary>
    /// 读取紧跟在响应后面的文件列表。
    /// </summary>
    /// <param name="timeout">时限。</param>
    /// <exception cref="LanTransferException">连接中断或数据无效。</exception>
    public async Task<LanTransferFileList> ReadFileListAsync(TimeSpan timeout)
    {
        using var stall = new LanTransferStallTimer(_cancellationToken);
        stall.Restart(timeout);
        LanTransferFileList? list = await GuardAsync(() => LanSyncFrame.ReadAsync(_stream, LanTransferJsonContext.Default.LanTransferFileList, LanTransferProtocol.MaxFileListLength, stall.Token)).ConfigureAwait(false);
        return list ?? throw new LanTransferException(LanTransferErrorKind.Failed, "Empty file list.");
    }


    /// <summary>
    /// 读满缓冲区。每收到一段数据就重新计时，网速很慢时也不会误判为停滞。
    /// </summary>
    /// <param name="buffer">缓冲区。</param>
    /// <param name="stall">停滞计时，返回时处于暂停状态。</param>
    /// <param name="timeout">等待每段数据的时限。</param>
    /// <exception cref="LanTransferException">连接中断。</exception>
    public async Task ReadExactlyAsync(Memory<byte> buffer, LanTransferStallTimer stall, TimeSpan timeout)
    {
        await GuardAsync(async () =>
        {
            stall.Restart(timeout);
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await _stream.ReadAsync(buffer[total..], stall.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The connection was closed by the other device.");
                }
                total += read;
                stall.Restart(timeout);
            }
            stall.Pause();
            return true;
        }).ConfigureAwait(false);
    }


    /// <summary>
    /// 把网络上的失败转成 <see cref="LanTransferException"/>；外部取消时照常抛出 <see cref="OperationCanceledException"/>。
    /// </summary>
    private async Task<T> GuardAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException || (ex is OperationCanceledException && !_cancellationToken.IsCancellationRequested))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            throw new LanTransferException(LanTransferErrorKind.Disconnected, ex.Message, ex);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new LanTransferException(LanTransferErrorKind.Failed, ex.Message, ex);
        }
    }


    public void Dispose()
    {
        _stream.Dispose();
        _tcp.Dispose();
    }

}

using Starward.Features.LanSync;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 接收端与一台发送端的会话：记住验证过的密钥，需要时随时建立新连接，断线后不用再输验证码。
/// </summary>
internal sealed class LanTransferSession
{

    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private readonly string _clientId;

    private readonly byte[] _key;

    private readonly byte[] _certificateHash;


    private LanTransferSession(LanTransferRoute route, int protocol, string deviceName, string clientId, byte[] key, byte[] certificateHash, bool isRotational, IPAddress? localAddress)
    {
        Route = route;
        Protocol = protocol;
        DeviceName = deviceName;
        IsRotational = isRotational;
        LocalAddress = localAddress;
        _clientId = clientId;
        _key = key;
        _certificateHash = certificateHash;
    }


    public LanTransferRoute Route { get; }

    /// <summary>与对方商定的协议版本，比本机支持的低时不能使用之后才有的操作。</summary>
    public int Protocol { get; }

    public string DeviceName { get; }

    /// <summary>对方共享的内容里有放在机械硬盘上的。</summary>
    public bool IsRotational { get; }

    /// <summary>第一次连接时使用的本机地址。</summary>
    public IPAddress? LocalAddress { get; }



    /// <summary>
    /// 解析手动输入的地址：IPv4、IPv4:端口，或计算机名。
    /// </summary>
    /// <param name="input">用户输入。</param>
    /// <param name="channel">传输的用途，决定省略端口时用哪个。</param>
    /// <param name="network">用户指定的网络，<see langword="null"/> 时不限。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="LanTransferException">地址格式不对或解析不到 IPv4。</exception>
    public static async Task<LanTransferRoute> ResolveAsync(string input, LanTransferChannel channel, LanTransferNetwork? network, CancellationToken cancellationToken)
    {
        string text = input.Trim();
        try
        {
            // 省略端口时，局域网同步的解析会补上它自己的默认端口
            IPEndPoint endPoint = await LanSyncNetwork.ResolveAsync(text.Contains(':') ? text : $"{text}:{channel.ServicePort}", cancellationToken).ConfigureAwait(false);
            string host = text.Split(':')[0];
            if (!IPAddress.TryParse(host, out _))
            {
                // 对方有多块网卡时计算机名对应多个地址，第一个不一定连得上
                IPAddress[] addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancellationToken).ConfigureAwait(false);
                List<LanTransferNetwork> networks = network is null ? await Task.Run(LanTransferNetwork.GetAll, cancellationToken).ConfigureAwait(false) : [network];
                endPoint = new IPEndPoint(LanTransferRoute.SelectAddress(addresses, networks) ?? endPoint.Address, endPoint.Port);
            }
            return new LanTransferRoute(endPoint, network, network is not null);
        }
        catch (Exception ex) when (ex is LanSyncException or SocketException)
        {
            throw new LanTransferException(LanTransferErrorKind.InvalidAddress, ex.Message, ex);
        }
    }


    /// <summary>
    /// 地址的显示形式：默认端口时只显示 IP，方便对方照抄。
    /// </summary>
    public static string FormatEndPoint(IPAddress address, int port, LanTransferChannel channel)
    {
        return port == channel.ServicePort ? address.ToString() : $"{address}:{port}";
    }


    /// <summary>
    /// 连接发送端并验证验证码。
    /// </summary>
    /// <param name="route">发送端地址和使用的网络。</param>
    /// <param name="code">对方显示的验证码，用户还没有输入时为 <see langword="null"/>。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="LanTransferException">连接失败、需要输入验证码、验证码错误或版本不兼容。</exception>
    public static async Task<LanTransferSession> ConnectAsync(LanTransferRoute route, string? code, CancellationToken cancellationToken)
    {
        string clientId = Guid.NewGuid().ToString("N");
        using LanTransferConnection connection = await LanTransferConnection.ConnectAsync(route, cancellationToken).ConfigureAwait(false);
        byte[] clientNonce = RandomNumberGenerator.GetBytes(LanTransferProtocol.NonceLength);
        LanTransferResponse hello = await SayHelloAsync(connection, clientId, clientNonce).ConfigureAwait(false);
        // 对方直接给出时以它为准，用户输入的可能是之前的
        code = hello.Code ?? code ?? throw new LanTransferException(LanTransferErrorKind.CodeRequired);
        byte[] key = LanTransferCrypto.DeriveKey(code, hello.Salt!, connection.CertificateHash);
        LanTransferResponse auth = await AuthenticateAsync(connection, key, hello.Nonce!, clientNonce).ConfigureAwait(false);
        string deviceName = string.IsNullOrWhiteSpace(hello.DeviceName) ? route.EndPoint.Address.ToString() : hello.DeviceName;
        return new LanTransferSession(route, hello.Protocol, deviceName, clientId, key, connection.CertificateHash, auth.IsRotational, connection.LocalAddress);
    }


    /// <summary>
    /// 建立一条新连接并完成验证。
    /// </summary>
    /// <param name="cancellationToken">取消令牌，在连接的整个生命周期内有效。</param>
    /// <exception cref="LanTransferException">连接失败，或对方已换成另一次共享。</exception>
    public async Task<LanTransferConnection> OpenAsync(CancellationToken cancellationToken)
    {
        LanTransferConnection connection = await LanTransferConnection.ConnectAsync(Route, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(connection.CertificateHash, _certificateHash))
            {
                // 每次共享都换新的证书
                throw new LanTransferException(LanTransferErrorKind.Restarted);
            }
            byte[] clientNonce = RandomNumberGenerator.GetBytes(LanTransferProtocol.NonceLength);
            LanTransferResponse hello = await SayHelloAsync(connection, _clientId, clientNonce).ConfigureAwait(false);
            await AuthenticateAsync(connection, _key, hello.Nonce!, clientNonce).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }


    /// <summary>
    /// 取对方正在共享的内容。
    /// </summary>
    /// <exception cref="LanTransferException">连接失败。</exception>
    public async Task<List<LanTransferItemInfo>> GetItemsAsync(CancellationToken cancellationToken)
    {
        using LanTransferConnection connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        LanTransferResponse response = await connection.ExchangeAsync(new LanTransferRequest { Operation = LanTransferProtocol.OperationItems }, ResponseTimeout).ConfigureAwait(false);
        return response.Items ?? [];
    }


    private static async Task<LanTransferResponse> SayHelloAsync(LanTransferConnection connection, string clientId, byte[] clientNonce)
    {
        LanTransferResponse response = await connection.ExchangeAsync(new LanTransferRequest
        {
            Operation = LanTransferProtocol.OperationHello,
            Protocol = LanTransferProtocol.Version,
            MinProtocol = LanTransferProtocol.MinVersion,
            DeviceName = Environment.MachineName,
            ClientId = clientId,
            Nonce = clientNonce,
        }, ResponseTimeout).ConfigureAwait(false);
        if (response.Protocol is < LanTransferProtocol.MinVersion or > LanTransferProtocol.Version)
        {
            throw new LanTransferException(LanTransferErrorKind.ProtocolMismatch);
        }
        if (response.Salt?.Length != LanTransferProtocol.NonceLength || response.Nonce?.Length != LanTransferProtocol.NonceLength)
        {
            throw new LanTransferException(LanTransferErrorKind.Failed, "Invalid handshake.");
        }
        return response;
    }


    private static async Task<LanTransferResponse> AuthenticateAsync(LanTransferConnection connection, byte[] key, byte[] serverNonce, byte[] clientNonce)
    {
        LanTransferResponse response = await connection.ExchangeAsync(new LanTransferRequest
        {
            Operation = LanTransferProtocol.OperationAuth,
            Proof = LanTransferCrypto.CreateProof(key, false, serverNonce, clientNonce),
        }, ResponseTimeout).ConfigureAwait(false);
        if (!LanTransferCrypto.IsProofValid(response.Proof, LanTransferCrypto.CreateProof(key, true, serverNonce, clientNonce)))
        {
            // 对方说验证通过，却证明不了自己也知道验证码：不是用户要连的那台设备
            throw new LanTransferException(LanTransferErrorKind.InvalidCode, "The other device failed to prove its identity.");
        }
        return response;
    }

}

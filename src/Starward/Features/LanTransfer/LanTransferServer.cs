using Microsoft.Extensions.Logging;
using Starward.Features.LanSync;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
/// 发送端：监听期间，其他设备可以列出并取走 <see cref="Items"/> 里的内容，<see cref="RequiresCode"/> 时要先输入验证码。只读，不接受对方写入。
/// </summary>
internal sealed class LanTransferServer : IDisposable
{

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);

    /// <summary>连接空闲多久后关闭，对方需要时会重新连接。</summary>
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);

    /// <summary>对方多久没有收下数据就断开。对方写磁盘时也收不了，要比接收端的时限长。</summary>
    private static readonly TimeSpan SendStallTimeout = TimeSpan.FromSeconds(90);

    /// <summary>对方续传时要先读一遍已有的部分，按这个速度估算最多要多久才开始收数据。</summary>
    private const long MinimumReadBytesPerSecond = 10 << 20;

    /// <summary>监听出错后隔一会儿再试：网卡断开时可能一直出错，不要占满处理器。</summary>
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>同时处理的连接数上限，超过的直接断开。</summary>
    private const int MaxConnections = 128;

    private const int MaxDeviceNameLength = 64;


    private readonly ILogger _logger;

    private readonly string? _appVersion;

    private readonly LanTransferChannel _channel;

    private readonly string _shareId = Guid.NewGuid().ToString("N");

    private TcpListener _tcpListener;

    private UdpClient? _discoveryClient;

    private readonly CancellationTokenSource _cts = new();

    private readonly X509Certificate2 _certificate;

    private readonly SslStreamCertificateContext _certificateContext;

    private readonly LanTransferSpeedLimiter? _speedLimiter;

    private readonly LanTransferHashCache _hashCache = LanTransferHashCache.Shared;

    /// <summary>新设备使用的验证码，单独断开一台设备后会更换。</summary>
    private volatile Credential _credential;

    /// <summary>通过验证的设备，以对方每次会话的标识区分。</summary>
    private readonly ConcurrentDictionary<string, Client> _clients = new();

    private readonly ConcurrentDictionary<IPAddress, int> _failedAttempts = new();

    private int _totalFailedAttempts;

    /// <summary>被单独断开的地址。不要求验证码时，它们也要输入新的验证码才能再连接，否则断开没有意义。</summary>
    private readonly ConcurrentDictionary<IPAddress, bool> _removedAddresses = new();

    private volatile bool _requiresCode;

    /// <summary>已经连接过的设备数，用来分辨先后。</summary>
    private int _clientCount;

    private int _connections;

    private int _disposed;

    private volatile IReadOnlyList<LanTransferShareItem> _items = [];


    /// <summary>
    /// 验证码和由它得出的密钥。
    /// </summary>
    private sealed record Credential(string Code, byte[] Salt, byte[] Key);


    /// <summary>
    /// 一台通过验证的设备。断线重连时仍用当初的验证码，之后更换验证码不影响它。
    /// </summary>
    /// <param name="Status">对方的状态。</param>
    /// <param name="Credential">通过验证时使用的验证码。</param>
    /// <param name="Order">第几个通过验证的。</param>
    private sealed record Client(LanTransferPeerStatus Status, Credential Credential, int Order)
    {
        /// <summary>单独断开这台设备时取消，中断它的全部连接。</summary>
        public CancellationTokenSource Removal { get; } = new();

        public bool IsRemoved => Removal.IsCancellationRequested;
    }


    /// <summary>读磁盘算校验值时，每隔这么久告诉对方一次还在进行。</summary>
    public TimeSpan PendingInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>现在的验证码。不要求输入时也有效：旧版本和被单独断开的设备仍要输入。</summary>
    public string Code => _credential.Code;

    /// <summary>
    /// 新设备要由用户输入验证码。为 <see langword="false"/> 时连接时自动交给对方。
    /// 共享期间可以修改，改为需要时还要调用 <see cref="RenewCode"/>：原来的可能已经交出去了。
    /// </summary>
    public bool RequiresCode
    {
        get => _requiresCode;
        set => _requiresCode = value;
    }

    /// <summary>实际监听的 TCP 端口。</summary>
    public int Port => ((IPEndPoint)_tcpListener.LocalEndpoint).Port;

    public string DeviceName { get; } = Environment.MachineName;

    /// <summary>UDP 发现端口是否监听成功；失败时对方只能手动输入地址。</summary>
    public bool IsDiscoveryAvailable => _discoveryClient is not null;

    /// <summary>验证码错误次数过多，不再接受新的设备。</summary>
    public bool IsLocked => Volatile.Read(ref _totalFailedAttempts) >= LanTransferProtocol.MaxFailedAttempts;

    /// <summary>正在共享的内容，可以在共享期间替换。<see cref="LanTransferShareItem.IsBusy"/> 的不会列给对方，也取不到。</summary>
    public IReadOnlyList<LanTransferShareItem> Items
    {
        get => _items;
        set => _items = value;
    }

    /// <summary>
    /// 连接过本机的设备，按连接的先后排列，不含被单独断开的。
    /// 同一台设备断开后重新连接会换一个标识，没有收完的旧记录不再列出。
    /// </summary>
    public IReadOnlyCollection<LanTransferPeerStatus> Peers
    {
        get
        {
            List<Client> clients = _clients.Values.Where(x => !x.IsRemoved).OrderBy(x => x.Order).ToList();
            return [.. clients.Where(x => x.Status.IsConnected || x.Status.IsCompleted || !clients.Any(y => IsReconnection(x, y))).Select(x => x.Status)];
        }
    }


    /// <summary>
    /// <paramref name="newer"/> 是同一台设备之后重新建立的会话。
    /// </summary>
    private static bool IsReconnection(Client older, Client newer)
    {
        return newer.Order > older.Order && newer.Status.Address == older.Status.Address && newer.Status.DeviceName == older.Status.DeviceName;
    }



    private LanTransferServer(ILogger logger, string? appVersion, LanTransferChannel channel, TcpListener tcpListener, UdpClient? discoveryClient, X509Certificate2 certificate, LanTransferSpeedLimiter? speedLimiter, bool requiresCode)
    {
        _logger = logger;
        _appVersion = appVersion;
        _channel = channel;
        _tcpListener = tcpListener;
        _discoveryClient = discoveryClient;
        _certificate = certificate;
        // offline：不去联网补全证书链
        _certificateContext = SslStreamCertificateContext.Create(certificate, null, offline: true);
        _speedLimiter = speedLimiter;
        _requiresCode = requiresCode;
        _credential = CreateCredential();
    }


    private Credential CreateCredential()
    {
        string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        byte[] salt = RandomNumberGenerator.GetBytes(LanTransferProtocol.NonceLength);
        return new Credential(code, salt, LanTransferCrypto.DeriveKey(code, salt, _certificate.GetCertHash(HashAlgorithmName.SHA256)));
    }



    /// <summary>
    /// 开始共享。要生成证书和密钥，不要在界面线程调用。
    /// </summary>
    /// <param name="logger">日志。</param>
    /// <param name="appVersion">告诉对方的软件版本。</param>
    /// <param name="channel">传输的用途。</param>
    /// <param name="address">只在本机的这个地址上共享，<see langword="null"/> 时在全部网络上共享。</param>
    /// <param name="speedLimiter">限制发送速度，可以由几个发送端共用；<see langword="null"/> 时不限速。</param>
    /// <param name="requiresCode">新设备要由用户输入验证码，见 <see cref="RequiresCode"/>。</param>
    /// <returns>运行中的发送端，停止共享时 Dispose。</returns>
    /// <exception cref="SocketException">TCP 监听失败。</exception>
    /// <exception cref="CryptographicException">生成证书失败。</exception>
    public static LanTransferServer Start(ILogger logger, string? appVersion, LanTransferChannel channel, IPAddress? address, LanTransferSpeedLimiter? speedLimiter = null, bool requiresCode = true)
    {
        X509Certificate2 certificate = LanTransferCrypto.CreateCertificate();
        TcpListener? tcpListener = null;
        UdpClient? discoveryClient = null;
        try
        {
            tcpListener = StartTcpListener(address ?? IPAddress.Any, channel.ServicePort);
            discoveryClient = TryStartDiscoveryListener(address ?? IPAddress.Any, channel.DiscoveryPort, logger);
            var server = new LanTransferServer(logger, appVersion, channel, tcpListener, discoveryClient, certificate, speedLimiter, requiresCode);
            server.StartLoops();
            return server;
        }
        catch
        {
            tcpListener?.Dispose();
            discoveryClient?.Dispose();
            LanTransferCrypto.DeleteCertificate(certificate);
            throw;
        }
    }


    /// <summary>
    /// 改在另一个地址上共享，验证码不变，已经建立的连接不受影响。指定的网卡重新连接后要调用：
    /// 地址可能已经变了，监听旧地址的套接字收不到新连接。
    /// </summary>
    /// <param name="address">本机地址。</param>
    /// <exception cref="SocketException">监听失败，此时不再接受新的连接。</exception>
    public void Rebind(IPAddress address)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        int port = Port;
        _tcpListener.Dispose();
        _discoveryClient?.Dispose();
        // 接收端还记着原来的端口，尽量不变
        _tcpListener = StartTcpListener(address, port);
        _discoveryClient = TryStartDiscoveryListener(address, _channel.DiscoveryPort, _logger);
        StartLoops();
    }


    /// <summary>
    /// 更换验证码，已经连接的设备不受影响。要计算密钥，不要在界面线程调用。
    /// </summary>
    public void RenewCode() => _credential = CreateCredential();


    /// <summary>
    /// 断开一台设备，并更换验证码：否则对方用原来的验证码马上就能连回来。不要求验证码时，这台设备再连接也要输入。其他设备不受影响。
    /// 要计算密钥，不要在界面线程调用。
    /// </summary>
    /// <param name="peer"><see cref="Peers"/> 里的一台设备。</param>
    public void Disconnect(LanTransferPeerStatus peer)
    {
        if (_clients.TryGetValue(peer.ClientId, out Client? client))
        {
            // 先换验证码，断开后对方会立即重新连接
            _removedAddresses[IPAddress.Parse(peer.Address)] = true;
            RenewCode();
            client.Removal.Cancel();
            _logger.LogInformation("LAN transfer to {device} ({address}) was disconnected by the user.", peer.DeviceName, peer.Address);
        }
    }


    private void StartLoops()
    {
        _ = AcceptLoopAsync(_tcpListener, _cts.Token);
        if (_discoveryClient is not null)
        {
            _ = DiscoveryLoopAsync(_discoveryClient, _cts.Token);
        }
        _logger.LogInformation("LAN transfer is sharing on {endpoint}, discovery available: {discovery}.", _tcpListener.LocalEndpoint, IsDiscoveryAvailable);
    }


    private static TcpListener StartTcpListener(IPAddress address, int port)
    {
        try
        {
            var listener = new TcpListener(address, port);
            listener.Start();
            return listener;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
        {
            // 固定端口被占用或落在系统保留范围里：改用系统分配的端口，接收端从发现回复里拿到实际端口
            var listener = new TcpListener(address, 0);
            listener.Start();
            return listener;
        }
    }


    private static UdpClient? TryStartDiscoveryListener(IPAddress address, int port, ILogger logger)
    {
        try
        {
            var udp = new UdpClient(new IPEndPoint(address, port));
            LanSyncNetwork.DisableUdpConnectionReset(udp);
            return udp;
        }
        catch (SocketException ex)
        {
            logger.LogWarning(ex, "LAN transfer discovery port {port} is unavailable.", port);
            return null;
        }
    }


    /// <summary>
    /// 停止共享，正在进行的传输随之中断。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        _cts.Cancel();
        _tcpListener.Dispose();
        _discoveryClient?.Dispose();
        foreach (Credential credential in _clients.Values.Select(x => x.Credential).Append(_credential))
        {
            CryptographicOperations.ZeroMemory(credential.Key);
        }
        LanTransferCrypto.DeleteCertificate(_certificate);
        _logger.LogInformation("LAN transfer sharing stopped.");
    }



    #region 发现


    private async Task DiscoveryLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        var message = new LanTransferDiscoveryMessage
        {
            Magic = LanTransferProtocol.Magic,
            ShareId = _shareId,
            DeviceName = DeviceName,
            Port = Port,
            AppVersion = _appVersion,
        };
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                if (LanTransferDiscovery.Parse(result.Buffer) is not null)
                {
                    message.IsOpen = IsOpenTo(result.RemoteEndPoint.Address);
                    byte[] reply = JsonSerializer.SerializeToUtf8Bytes(message, LanTransferJsonContext.Default.LanTransferDiscoveryMessage);
                    await udp.SendAsync(reply, result.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                // 个别来源回不过去，不影响其他设备
                await Task.Delay(RetryInterval, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }


    #endregion



    #region 连接


    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            // 停止共享或改用另一个地址，监听已经关闭
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or SocketException { SocketErrorCode: SocketError.OperationAborted or SocketError.Interrupted })
            {
                return;
            }
            catch (SocketException ex)
            {
                _logger.LogWarning(ex, "LAN transfer accept failed.");
                await Task.Delay(RetryInterval, CancellationToken.None).ConfigureAwait(false);
                continue;
            }
            if (Interlocked.Increment(ref _connections) > MaxConnections)
            {
                Interlocked.Decrement(ref _connections);
                client.Dispose();
                continue;
            }
            // 不占用接受连接的循环
            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
        }
    }


    private async Task HandleClientAsync(TcpClient tcp, CancellationToken cancellationToken)
    {
        IPAddress address = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
        Client? client = null;
        try
        {
            using (tcp)
            {
                tcp.NoDelay = true;
                tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                await using var stream = new SslStream(tcp.GetStream(), false);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(HandshakeTimeout);
                    await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = _certificateContext }, timeout.Token).ConfigureAwait(false);
                    client = await AuthenticateAsync(stream, address, timeout.Token).ConfigureAwait(false);
                }
                if (client is null)
                {
                    return;
                }
                client.Status.AddConnection();
                using var removal = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, client.Removal.Token);
                await ProcessRequestsAsync(stream, client.Status, removal.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException or JsonException or AuthenticationException)
        {
            // 对端断开、超时或发来非法数据，只影响这一条连接。接收端用完连接就直接断开，正常情况也会走到这里
            _logger.LogDebug("LAN transfer connection from {address} ended: {message}", address, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "LAN transfer connection from {address} failed.", address);
        }
        finally
        {
            client?.Status.RemoveConnection();
            Interlocked.Decrement(ref _connections);
        }
    }


    /// <summary>
    /// 这个地址的新设备不用输入验证码。
    /// </summary>
    private bool IsOpenTo(IPAddress address) => !_requiresCode && !_removedAddresses.ContainsKey(address);


    /// <summary>
    /// 验证对方知道验证码。
    /// </summary>
    /// <returns>对应的设备；验证失败时已经回复原因，返回 <see langword="null"/>。</returns>
    private async Task<Client?> AuthenticateAsync(SslStream stream, IPAddress address, CancellationToken cancellationToken)
    {
        LanTransferRequest? hello = await ReadRequestAsync(stream, cancellationToken).ConfigureAwait(false);
        if (hello is null)
        {
            return null;
        }
        if (LanTransferProtocol.Negotiate(LanTransferProtocol.Version, LanTransferProtocol.MinVersion, hello.Protocol, hello.MinProtocol) is not int protocol)
        {
            _logger.LogInformation("LAN transfer rejected {address}: protocol {min}-{max} is not supported.", address, hello.MinProtocol, hello.Protocol);
            await WriteErrorAsync(stream, LanTransferErrorCodes.ProtocolMismatch, cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (hello.Operation != LanTransferProtocol.OperationHello || hello.Nonce?.Length != LanTransferProtocol.NonceLength || !Guid.TryParseExact(hello.ClientId, "N", out _))
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.BadRequest, cancellationToken).ConfigureAwait(false);
            return null;
        }
        // 验证过的设备断线重连时，不受更换验证码和其他人输错次数的影响；标识是随机的，只在加密连接里发送，别人冒用不了
        Client? known = _clients.GetValueOrDefault(hello.ClientId!);
        Credential credential = known?.Credential ?? _credential;
        byte[] nonce = RandomNumberGenerator.GetBytes(LanTransferProtocol.NonceLength);
        LanTransferResponse response = CreateResponse();
        response.Protocol = protocol;
        response.DeviceName = DeviceName;
        response.AppVersion = _appVersion;
        response.Salt = credential.Salt;
        response.Code = known is null && IsOpenTo(address) ? credential.Code : null;
        response.Nonce = nonce;
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);

        LanTransferRequest? auth = await ReadRequestAsync(stream, cancellationToken).ConfigureAwait(false);
        if (auth?.Operation != LanTransferProtocol.OperationAuth)
        {
            return null;
        }
        // 已经把验证码交给对方时，限制错误次数没有意义
        if (known is null && response.Code is null && (IsLocked || _failedAttempts.GetValueOrDefault(address) >= LanTransferProtocol.MaxFailedAttemptsPerAddress))
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.Locked, cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (!LanTransferCrypto.IsProofValid(auth.Proof, LanTransferCrypto.CreateProof(credential.Key, false, nonce, hello.Nonce)))
        {
            int failed = _failedAttempts.AddOrUpdate(address, 1, (_, count) => count + 1);
            Interlocked.Increment(ref _totalFailedAttempts);
            _logger.LogWarning("LAN transfer rejected a wrong code from {address} ({failed}/{max}).", address, failed, LanTransferProtocol.MaxFailedAttemptsPerAddress);
            bool locked = failed >= LanTransferProtocol.MaxFailedAttemptsPerAddress || IsLocked;
            await WriteErrorAsync(stream, locked ? LanTransferErrorCodes.Locked : LanTransferErrorCodes.InvalidCode, cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (known is { IsRemoved: true })
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.Removed, cancellationToken).ConfigureAwait(false);
            return null;
        }
        _failedAttempts.TryRemove(address, out _);
        if (known is null && response.Code is null)
        {
            // 输入了新的验证码，说明用户又允许这台设备连接
            _removedAddresses.TryRemove(address, out _);
        }
        response = CreateResponse();
        response.Proof = LanTransferCrypto.CreateProof(credential.Key, true, nonce, hello.Nonce);
        response.IsRotational = Items.Any(x => x.DiskId is not null);
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
        return _clients.GetOrAdd(hello.ClientId!, id => new Client(new LanTransferPeerStatus(id, CleanDeviceName(hello.DeviceName, address), address.ToString()), credential, Interlocked.Increment(ref _clientCount)));
    }


    /// <summary>对方的设备名会显示在界面上，去掉控制字符并限制长度。</summary>
    private static string CleanDeviceName(string? name, IPAddress address)
    {
        string text = new string((name ?? "").Where(x => !char.IsControl(x)).Take(MaxDeviceNameLength).ToArray()).Trim();
        return text.Length == 0 ? address.ToString() : text;
    }


    private async Task ProcessRequestsAsync(SslStream stream, LanTransferPeerStatus peer, CancellationToken cancellationToken)
    {
        while (true)
        {
            LanTransferRequest? request;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(IdleTimeout);
                request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
            }
            if (request is null)
            {
                return;
            }
            switch (request.Operation)
            {
                case LanTransferProtocol.OperationItems:
                    await SendItemsAsync(stream, cancellationToken).ConfigureAwait(false);
                    break;
                case LanTransferProtocol.OperationFiles or LanTransferProtocol.OperationHash or LanTransferProtocol.OperationGet:
                    await ProcessItemRequestAsync(stream, request, peer, cancellationToken).ConfigureAwait(false);
                    break;
                case LanTransferProtocol.OperationBegin:
                    peer.Begin(Math.Max(0, request.TotalBytes), request.ItemIds ?? []);
                    _logger.LogInformation("LAN transfer to {device} ({address}) started, {length} bytes.", peer.DeviceName, peer.Address, request.TotalBytes);
                    await WriteResponseAsync(stream, CreateResponse(), cancellationToken).ConfigureAwait(false);
                    break;
                case LanTransferProtocol.OperationEnd:
                    peer.End();
                    _logger.LogInformation("LAN transfer to {device} ({address}) completed, {length} bytes sent.", peer.DeviceName, peer.Address, peer.SentBytes);
                    await WriteResponseAsync(stream, CreateResponse(), cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await WriteErrorAsync(stream, LanTransferErrorCodes.BadRequest, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }


    #endregion



    #region 请求


    private async Task SendItemsAsync(SslStream stream, CancellationToken cancellationToken)
    {
        LanTransferResponse response = CreateResponse();
        response.Items = Items.Where(x => !x.IsBusy).Select(x => new LanTransferItemInfo
        {
            Id = x.Id,
            Name = x.Name,
            Kind = x.Kind,
            GameBiz = x.GameBiz,
            GameVersion = x.GameVersion,
            GameId = x.GameId,
            TotalBytes = x.TotalBytes,
        }).ToList();
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 处理针对一项内容的请求。这项内容开始被本机改动时，正在处理的请求随连接一起中断，对方重新连接后会得知原因。
    /// </summary>
    private async Task ProcessItemRequestAsync(SslStream stream, LanTransferRequest request, LanTransferPeerStatus peer, CancellationToken cancellationToken)
    {
        if (Items.FirstOrDefault(x => x.Id == request.ItemId) is not LanTransferShareItem item)
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.NotFound, cancellationToken).ConfigureAwait(false);
            return;
        }
        CancellationToken busyToken = item.BusyToken;
        int revision = item.Revision;
        if (item.IsBusy || (request.Operation != LanTransferProtocol.OperationFiles && request.Revision != revision))
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.ItemBusy, cancellationToken).ConfigureAwait(false);
            return;
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, busyToken);
        switch (request.Operation)
        {
            case LanTransferProtocol.OperationFiles:
                peer.Prepare(item.Id);
                await SendFileListAsync(stream, item, revision, cts.Token).ConfigureAwait(false);
                break;
            case LanTransferProtocol.OperationHash:
                await SendHashAsync(stream, item, request, busyToken, cts.Token).ConfigureAwait(false);
                break;
            case LanTransferProtocol.OperationGet:
                peer.Advance(item.Id);
                await SendFileAsync(stream, item, request, peer, cts.Token).ConfigureAwait(false);
                break;
        }
    }


    private async Task SendFileListAsync(SslStream stream, LanTransferShareItem item, int revision, CancellationToken cancellationToken)
    {
        LanTransferFileList list;
        try
        {
            // 每次都重新列出：两次接收之间游戏可能更新过
            list = LanTransferScanner.Scan(item.Kind, item.Path, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "List files of {path} failed.", item.Path);
            await WriteErrorAsync(stream, LanTransferErrorCodes.Unreadable, cancellationToken).ConfigureAwait(false);
            return;
        }
        item.Files = list.Files.ToDictionary(x => x.Path, StringComparer.Ordinal);
        LanTransferResponse response = CreateResponse();
        response.Revision = revision;
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
        await LanSyncFrame.WriteAsync(stream, list, LanTransferJsonContext.Default.LanTransferFileList, cancellationToken).ConfigureAwait(false);
    }


    private async Task SendHashAsync(SslStream stream, LanTransferShareItem item, LanTransferRequest request, CancellationToken busyToken, CancellationToken cancellationToken)
    {
        string path;
        using (FileStream? file = await OpenRequestedFileAsync(stream, item, request, cancellationToken).ConfigureAwait(false))
        {
            if (file is null)
            {
                return;
            }
            path = file.Name;
        }
        LanTransferResponse response = CreateResponse();
        // 其他设备可能也在等这次计算，这台断开时不能取消它，只有停止共享或文件要被改动时才取消
        var computing = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, busyToken);
        Task<byte[]> hash = _hashCache.GetOrComputeAsync(path, request.Size, request.ModifiedTime, item.DiskId, computing.Token);
        _ = hash.ContinueWith(_ => computing.Dispose(), TaskScheduler.Default);
        response.Hash = await RunWithPendingAsync(stream, token => hash.WaitAsync(token), cancellationToken).ConfigureAwait(false);
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
    }


    private async Task SendFileAsync(SslStream stream, LanTransferShareItem item, LanTransferRequest request, LanTransferPeerStatus peer, CancellationToken cancellationToken)
    {
        if (request.Offset < 0 || request.Offset > request.Size)
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.BadRequest, cancellationToken).ConfigureAwait(false);
            return;
        }
        using FileStream? file = await OpenRequestedFileAsync(stream, item, request, cancellationToken).ConfigureAwait(false);
        if (file is null)
        {
            return;
        }
        LanTransferResponse response = CreateResponse();
        response.Length = request.Size - request.Offset;
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);

        // 最后给出的是整个文件的校验值，续传时对方已有的部分也能一并验证
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[]? cachedHash = null;
        var stopwatch = Stopwatch.StartNew();
        TimeSpan localReadTime = TimeSpan.FromSeconds(request.Offset / (double)MinimumReadBytesPerSecond);
        if (request.Offset > 0)
        {
            cachedHash = _hashCache.Get(file.Name, request.Size, request.ModifiedTime);
            if (cachedHash is null)
            {
                await RunWithPendingAsync(stream, async token =>
                {
                    await LanTransferFileReader.AppendToHashAsync(file, hash, request.Offset, item.DiskId, token).ConfigureAwait(false);
                    return true;
                }, cancellationToken).ConfigureAwait(false);
            }
            file.Position = request.Offset;
            await WriteResponseAsync(stream, CreateResponse(), cancellationToken).ConfigureAwait(false);
        }

        using var stall = new LanTransferStallTimer(cancellationToken);
        // 长度已经告诉对方，读取失败时只能断开连接，对方重连后会发现文件变了
        await using var reader = new LanTransferFileReader(file, request.Size - request.Offset, item.DiskId, cancellationToken);
        while (await reader.ReadAsync().ConfigureAwait(false) is { Length: > 0 } block)
        {
            if (cachedHash is null)
            {
                hash.AppendData(block.Span);
            }
            while (block.Length > 0)
            {
                int length = Math.Min(block.Length, LanTransferProtocol.BufferSize);
                if (_speedLimiter is not null)
                {
                    length = await _speedLimiter.WaitAsync(length, cancellationToken).ConfigureAwait(false);
                }
                // 对方可能还在读自己已有的部分，读完才开始收
                TimeSpan extraTime = localReadTime - stopwatch.Elapsed;
                stall.Restart(extraTime > TimeSpan.Zero ? SendStallTimeout + extraTime : SendStallTimeout);
                await stream.WriteAsync(block[..length], stall.Token).ConfigureAwait(false);
                stall.Pause();
                peer.AddSentBytes(length);
                block = block[length..];
            }
        }
        if (cachedHash is null)
        {
            cachedHash = hash.GetHashAndReset();
            _hashCache.Set(file.Name, request.Size, request.ModifiedTime, cachedHash);
        }
        stall.Restart(SendStallTimeout);
        await stream.WriteAsync(cachedHash, stall.Token).ConfigureAwait(false);
        await stream.FlushAsync(stall.Token).ConfigureAwait(false);
    }


    /// <summary>
    /// 执行一项可能很久的工作，期间定期告诉对方还在进行，免得对方以为连接中断。工作本身不能使用 <paramref name="stream"/>。
    /// </summary>
    private async Task<T> RunWithPendingAsync<T>(SslStream stream, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T> task = action(cts.Token);
        try
        {
            while (await Task.WhenAny(task, Task.Delay(PendingInterval, cts.Token)).ConfigureAwait(false) != task)
            {
                LanTransferResponse response = CreateResponse();
                response.IsPending = true;
                await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
            }
            return await task.ConfigureAwait(false);
        }
        finally
        {
            cts.Cancel();
            // 对方断开时工作可能还没结束，等它放开文件
            await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }


    /// <summary>
    /// 打开对方要的文件，并确认和对方看到的是同一个版本。
    /// </summary>
    /// <returns>打开的文件；不行时已经回复原因，返回 <see langword="null"/>。</returns>
    private async Task<FileStream?> OpenRequestedFileAsync(SslStream stream, LanTransferShareItem item, LanTransferRequest request, CancellationToken cancellationToken)
    {
        // 只认列给对方的路径，不会按对方给的字符串去找别的文件
        if (request.Path is null
            || item.Files is not { } files
            || !files.TryGetValue(request.Path, out LanTransferFile? entry)
            || entry.IsFolder)
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.NotFound, cancellationToken).ConfigureAwait(false);
            return null;
        }
        string path = item.Kind is LanTransferItemKind.File ? item.Path : Path.Join(item.Path, entry.Path.Replace('/', Path.DirectorySeparatorChar));
        FileStream file;
        try
        {
            file = LanTransferFileReader.Open(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            await WriteErrorAsync(stream, LanTransferErrorCodes.NotFound, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("LAN transfer cannot read {path}: {message}", path, ex.Message);
            await WriteErrorAsync(stream, LanTransferErrorCodes.Unreadable, cancellationToken).ConfigureAwait(false);
            return null;
        }
        long size = file.Length;
        long modifiedTime = File.GetLastWriteTimeUtc(file.SafeFileHandle).Ticks;
        if (size == request.Size && modifiedTime == request.ModifiedTime)
        {
            return file;
        }
        // 文件变了，或者是硬链接：经由另一个链接改过的文件，文件夹里列出的大小和时间可能还是旧的
        file.Dispose();
        LanTransferResponse response = CreateResponse();
        response.Ok = false;
        response.Error = LanTransferErrorCodes.Changed;
        response.Size = size;
        response.ModifiedTime = modifiedTime;
        await WriteResponseAsync(stream, response, cancellationToken).ConfigureAwait(false);
        return null;
    }


    private static LanTransferResponse CreateResponse() => new() { Ok = true };


    private static Task<LanTransferRequest?> ReadRequestAsync(SslStream stream, CancellationToken cancellationToken)
    {
        return LanSyncFrame.ReadAsync(stream, LanTransferJsonContext.Default.LanTransferRequest, LanTransferProtocol.MaxRequestLength, cancellationToken);
    }


    private static Task WriteResponseAsync(SslStream stream, LanTransferResponse response, CancellationToken cancellationToken)
    {
        return LanSyncFrame.WriteAsync(stream, response, LanTransferJsonContext.Default.LanTransferResponse, cancellationToken);
    }


    private static Task WriteErrorAsync(SslStream stream, string error, CancellationToken cancellationToken)
    {
        return WriteResponseAsync(stream, new LanTransferResponse { Ok = false, Error = error }, cancellationToken);
    }


    #endregion


}

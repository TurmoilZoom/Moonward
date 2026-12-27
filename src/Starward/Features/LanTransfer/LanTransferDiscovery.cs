using Starward.Features.LanSync;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 搜索局域网里正在共享的设备。用网线直接相连的两台电脑没有路由器分配地址，会各自使用 169.254 开头的地址，同样能搜到。
/// </summary>
/// <remarks>
/// 每个网络各用一个绑定在该网卡地址上的套接字：请求一定从这块网卡发出，收到回复也就知道对方在哪个网络里。
/// </remarks>
internal static class LanTransferDiscovery
{

    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan ResendInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>UDP 可能丢包，多发几次。</summary>
    private const int RequestCount = 3;


    /// <summary>
    /// 广播并等待回复。
    /// </summary>
    /// <param name="channel">传输的用途。</param>
    /// <param name="network">只在这个网络里搜索，<see langword="null"/> 时搜索全部网络。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>按设备名排序，不含本机；同一台设备只列出最快的那条路。</returns>
    public static async Task<List<LanTransferPeer>> DiscoverAsync(LanTransferChannel channel, LanTransferNetwork? network, CancellationToken cancellationToken = default)
    {
        List<LanTransferNetwork> all = await Task.Run(LanTransferNetwork.GetAll, cancellationToken).ConfigureAwait(false);
        List<LanTransferNetwork> networks = network is null ? all : network.FindIn(all) is LanTransferNetwork current ? [current] : [];
        List<LanTransferPeer>[] results = await Task.WhenAll(networks.Select(x => SearchAsync(channel, x, Duration, cancellationToken))).ConfigureAwait(false);
        // 本机自己在共享时也会回复，不列出
        HashSet<IPAddress> localAddresses = all.Select(x => x.Address).ToHashSet();
        return Merge(results.SelectMany(x => x).Where(x => !localAddresses.Contains(x.EndPoint.Address)));
    }


    /// <summary>
    /// 从多个网络搜到同一台设备时只留一条。
    /// </summary>
    /// <param name="peers">搜索结果，优先的网络在前。</param>
    public static List<LanTransferPeer> Merge(IEnumerable<LanTransferPeer> peers)
    {
        return peers.DistinctBy(x => x.ShareId ?? x.EndPoint.ToString())
                    .OrderBy(x => x.DeviceName, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
    }


    /// <summary>
    /// 在一个网络里搜索。
    /// </summary>
    /// <returns>收到的全部回复，包括本机自己的。</returns>
    public static async Task<List<LanTransferPeer>> SearchAsync(LanTransferChannel channel, LanTransferNetwork network, TimeSpan duration, CancellationToken cancellationToken)
    {
        List<LanTransferPeer> peers = [];
        UdpClient udp;
        try
        {
            udp = new UdpClient(new IPEndPoint(network.Address, 0)) { EnableBroadcast = true };
        }
        catch (SocketException)
        {
            // 刚刚断开的网卡
            return peers;
        }
        using (udp)
        {
            LanSyncNetwork.DisableUdpConnectionReset(udp);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(duration);
            Task receiving = ReceiveRepliesAsync(udp, network, peers, cts.Token);
            await SendRequestsAsync(udp, channel, network, cts.Token).ConfigureAwait(false);
            await receiving.ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return peers;
    }


    private static async Task SendRequestsAsync(UdpClient udp, LanTransferChannel channel, LanTransferNetwork network, CancellationToken cancellationToken)
    {
        byte[] request = JsonSerializer.SerializeToUtf8Bytes(new LanTransferDiscoveryMessage { Magic = LanTransferProtocol.Magic }, LanTransferJsonContext.Default.LanTransferDiscoveryMessage);
        // 个别路由器会丢弃其中一种广播，两种都发
        HashSet<IPAddress> targets = [IPAddress.Broadcast, network.GetBroadcastAddress()];
        try
        {
            for (int i = 0; i < RequestCount; i++)
            {
                foreach (IPAddress target in targets)
                {
                    try
                    {
                        await udp.SendAsync(request, new IPEndPoint(target, channel.DiscoveryPort), cancellationToken).ConfigureAwait(false);
                    }
                    // 个别网卡不允许发广播，跳过即可
                    catch (SocketException) { }
                }
                await Task.Delay(ResendInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }


    private static async Task ReceiveRepliesAsync(UdpClient udp, LanTransferNetwork network, List<LanTransferPeer> peers, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                if (Parse(result.Buffer) is { Port: > 0 and <= ushort.MaxValue } reply)
                {
                    var endPoint = new IPEndPoint(result.RemoteEndPoint.Address, reply.Port);
                    if (!peers.Any(x => x.EndPoint.Equals(endPoint)))
                    {
                        string deviceName = string.IsNullOrWhiteSpace(reply.DeviceName) ? endPoint.Address.ToString() : reply.DeviceName;
                        peers.Add(new LanTransferPeer(reply.ShareId, deviceName, endPoint, reply.AppVersion, reply.IsOpen, network));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException ex) when (ex.SocketErrorCode is not SocketError.OperationAborted)
            {
                // 搜索途中网卡断开时会一直出错，不要占满处理器
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }


    /// <summary>
    /// 解析发现报文。
    /// </summary>
    /// <returns>不是局域网传输的报文时为 <see langword="null"/>。</returns>
    public static LanTransferDiscoveryMessage? Parse(byte[] buffer)
    {
        if (buffer.Length is 0 or > LanTransferProtocol.MaxDiscoveryLength)
        {
            return null;
        }
        try
        {
            LanTransferDiscoveryMessage? message = JsonSerializer.Deserialize(buffer, LanTransferJsonContext.Default.LanTransferDiscoveryMessage);
            return message?.Magic == LanTransferProtocol.Magic ? message : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

}

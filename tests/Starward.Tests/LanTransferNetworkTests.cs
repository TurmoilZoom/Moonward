using Microsoft.Extensions.Logging.Abstractions;
using Starward.Features.LanTransfer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 局域网传输：同时连接多个网络时走哪一个。共享时用游戏的端口，不与同时运行的 <see cref="LanTransferTests"/> 相互影响。
/// </summary>
[Collection("LanTransferGames")]
public class LanTransferNetworkTests
{

    private static LanTransferNetwork CreateNetwork(string name, string address, LanTransferNetworkKind kind = LanTransferNetworkKind.Wired, long speed = 1_000_000_000, string mask = "255.255.255.0", string? id = null)
    {
        return new LanTransferNetwork { Id = id ?? name, Name = name, Kind = kind, Address = IPAddress.Parse(address), Mask = IPAddress.Parse(mask), Speed = speed };
    }


    private static LanTransferPeer CreatePeer(string? shareId, string name, string address, LanTransferNetwork network)
    {
        return new LanTransferPeer(shareId, name, new IPEndPoint(IPAddress.Parse(address), 47653), null, true, network);
    }


    private static LanTransferNetwork Loopback => CreateNetwork("loopback", "127.0.0.1", mask: "255.0.0.0");


    /// <summary>本机没有任何网络时，依赖真实网卡的测试没有可测的内容。</summary>
    private static LanTransferNetwork? GetRealNetwork() => LanTransferNetwork.GetAll().FirstOrDefault(x => x.Kind is not LanTransferNetworkKind.Virtual);



    #region 选择网络


    [Fact]
    public void Sort_PrefersWiredThenFaster()
    {
        LanTransferNetwork[] networks =
        [
            CreateNetwork("vm", "192.168.56.1", LanTransferNetworkKind.Virtual, 0),
            CreateNetwork("wlan", "192.168.0.2", LanTransferNetworkKind.Wireless, 2_400_000_000),
            CreateNetwork("lan1", "192.168.0.3", speed: 1_000_000_000),
            CreateNetwork("lan2", "169.254.3.4", speed: 2_500_000_000),
        ];
        Assert.Equal(["lan2", "lan1", "wlan", "vm"], LanTransferNetwork.Sort(networks).Select(x => x.Name));
    }


    [Theory]
    [InlineData(NetworkInterfaceType.Ethernet, true, false, LanTransferNetworkKind.Wired)]
    [InlineData(NetworkInterfaceType.Ethernet, false, true, LanTransferNetworkKind.Wired)]
    [InlineData(NetworkInterfaceType.Ethernet, false, false, LanTransferNetworkKind.Virtual)]
    [InlineData(NetworkInterfaceType.Wireless80211, true, true, LanTransferNetworkKind.Wireless)]
    [InlineData((NetworkInterfaceType)53, false, true, LanTransferNetworkKind.Virtual)]
    public void GetKind_RecognizesVirtualAdapters(NetworkInterfaceType type, bool isHardware, bool hasGateway, object expected)
    {
        Assert.Equal(expected, LanTransferNetwork.GetKind(type, isHardware, hasGateway));
    }


    [Theory]
    [InlineData("192.168.1.5", "255.255.255.0", "192.168.1.255", "192.168.1.200", "192.168.2.200")]
    [InlineData("10.1.2.3", "255.255.0.0", "10.1.255.255", "10.1.200.1", "10.2.0.1")]
    [InlineData("169.254.7.8", "255.255.0.0", "169.254.255.255", "169.254.1.1", "169.253.1.1")]
    [InlineData("172.16.5.130", "255.255.255.128", "172.16.5.255", "172.16.5.200", "172.16.5.1")]
    public void Network_ComputesBroadcastAndRange(string address, string mask, string broadcast, string inside, string outside)
    {
        LanTransferNetwork network = CreateNetwork("lan", address, mask: mask);
        Assert.Equal(broadcast, network.GetBroadcastAddress().ToString());
        Assert.True(network.Contains(IPAddress.Parse(inside)));
        Assert.False(network.Contains(IPAddress.Parse(outside)));
    }


    [Theory]
    [InlineData("198.18.0.1", true)]
    [InlineData("198.19.255.1", true)]
    [InlineData("198.20.0.1", false)]
    [InlineData("192.168.0.1", false)]
    public void ProxyAddress_IsRecognized(string address, bool expected)
    {
        Assert.Equal(expected, LanTransferNetwork.IsProxyAddress(IPAddress.Parse(address)));
    }


    [Fact]
    public void FindIn_FollowsTheAdapterWhenAddressChanges()
    {
        LanTransferNetwork selected = CreateNetwork("lan", "192.168.1.5");
        LanTransferNetwork wlan = CreateNetwork("wlan", "192.168.1.6", LanTransferNetworkKind.Wireless);
        LanTransferNetwork changed = CreateNetwork("lan", "192.168.1.9"), same = CreateNetwork("lan", "192.168.1.5");
        Assert.Same(changed, selected.FindIn([wlan, changed]));
        // 一块网卡有多个地址时，优先仍是原来那个
        Assert.Same(same, selected.FindIn([wlan, changed, same]));
        Assert.Null(selected.FindIn([wlan]));
    }


    [Fact]
    public void SelectAddress_UsesTheFirstReachableNetwork()
    {
        IPAddress viaWlan = IPAddress.Parse("192.168.0.20"), viaLan = IPAddress.Parse("10.0.0.20"), viaVpn = IPAddress.Parse("172.20.0.20");
        LanTransferNetwork lan = CreateNetwork("lan", "10.0.0.5"), wlan = CreateNetwork("wlan", "192.168.0.5", LanTransferNetworkKind.Wireless);
        Assert.Equal(viaLan, LanTransferRoute.SelectAddress([viaVpn, viaWlan, viaLan], [lan, wlan]));
        Assert.Equal(viaWlan, LanTransferRoute.SelectAddress([viaVpn, viaWlan, viaLan], [wlan]));
        Assert.Null(LanTransferRoute.SelectAddress([viaVpn], [lan, wlan]));
    }


    [Fact]
    public void Merge_KeepsTheBestRouteOfEachDevice()
    {
        LanTransferNetwork lan = CreateNetwork("lan", "10.0.0.5"), wlan = CreateNetwork("wlan", "192.168.0.5", LanTransferNetworkKind.Wireless);
        List<LanTransferPeer> peers = LanTransferDiscovery.Merge(
        [
            CreatePeer("b", "PC-B", "10.0.0.20", lan),
            CreatePeer("b", "PC-B", "192.168.0.20", wlan),
            CreatePeer("a", "PC-A", "192.168.0.30", wlan),
            // 同名的两台不能合并
            CreatePeer("c", "PC-B", "192.168.0.40", wlan),
        ]);
        Assert.Equal([("PC-A", "192.168.0.30"), ("PC-B", "10.0.0.20"), ("PC-B", "192.168.0.40")], peers.Select(x => (x.DeviceName, x.EndPoint.Address.ToString())));
        Assert.Same(lan, peers[1].Network);
        Assert.Contains("lan", peers[1].Description);
    }


    [Fact]
    public void Channel_SeparatesGamesFromFiles()
    {
        Assert.True(LanTransferChannel.Games.Accepts(LanTransferItemKind.Game));
        Assert.False(LanTransferChannel.Games.Accepts(LanTransferItemKind.Folder));
        Assert.True(LanTransferChannel.Files.Accepts(LanTransferItemKind.Folder));
        Assert.True(LanTransferChannel.Files.Accepts(LanTransferItemKind.File));
        Assert.False(LanTransferChannel.Files.Accepts(LanTransferItemKind.Game));
        int[] ports = [LanTransferChannel.Files.ServicePort, LanTransferChannel.Files.DiscoveryPort, LanTransferChannel.Games.ServicePort, LanTransferChannel.Games.DiscoveryPort, Starward.Features.LanSync.LanSyncProtocol.DefaultServicePort, Starward.Features.LanSync.LanSyncProtocol.DiscoveryPort];
        Assert.Equal(ports.Length, ports.Distinct().Count());
    }


    #endregion



    #region 连接


    [Fact]
    public async Task Route_BindsTheSelectedNetwork()
    {
        if (GetRealNetwork() is not LanTransferNetwork network)
        {
            return;
        }
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, null, LanTransferChannel.Games, network.Address);
        var endPoint = new IPEndPoint(network.Address, server.Port);
        LanTransferSession session = await LanTransferSession.ConnectAsync(new LanTransferRoute(endPoint, network, true), server.Code, CancellationToken.None);
        Assert.Equal(network.Address, session.LocalAddress);
        // 只在指定的网络上共享，从别的地址连不上
        var other = new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, server.Port), null, false);
        LanTransferException ex = await Assert.ThrowsAsync<LanTransferException>(() => LanTransferSession.ConnectAsync(other, server.Code, CancellationToken.None));
        Assert.Equal(LanTransferErrorKind.ConnectFailed, ex.Kind);
    }


    [Fact]
    public async Task Route_DoesNotSwitchNetworkWhenTheSelectedOneIsLost()
    {
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, null, LanTransferChannel.Games, null);
        LanTransferNetwork lost = CreateNetwork("lost", "192.0.2.1", id: "{lost}");
        var endPoint = new IPEndPoint(IPAddress.Loopback, server.Port);
        LanTransferException ex = await Assert.ThrowsAsync<LanTransferException>(() => LanTransferSession.ConnectAsync(new LanTransferRoute(endPoint, lost, true), server.Code, CancellationToken.None));
        Assert.Equal(LanTransferErrorKind.ConnectFailed, ex.Kind);
        // 自动时可以改走别的网络
        LanTransferSession session = await LanTransferSession.ConnectAsync(new LanTransferRoute(endPoint, lost, false), server.Code, CancellationToken.None);
        Assert.Equal(IPAddress.Loopback, session.LocalAddress);
    }


    [Fact]
    public async Task Rebind_KeepsCodeAndAcceptsKnownDevices()
    {
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, null, LanTransferChannel.Games, IPAddress.Loopback);
        string code = server.Code;
        int port = server.Port;
        var route = new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, port), null, false);
        LanTransferSession session = await LanTransferSession.ConnectAsync(route, code, CancellationToken.None);
        LanTransferPeerStatus known = server.Peers.Single();
        for (int i = 0; i < 3; i++)
        {
            server.Rebind(IPAddress.Loopback);
        }
        Assert.Equal(port, server.Port);
        Assert.Equal(code, server.Code);
        Assert.Empty(await session.GetItemsAsync(CancellationToken.None));
        await LanTransferSession.ConnectAsync(route, code, CancellationToken.None);
        Assert.Contains(server.Peers, x => x != known);
    }


    [Fact]
    public async Task Resolve_UsesThePortOfTheChannel()
    {
        LanTransferRoute files = await LanTransferSession.ResolveAsync("192.168.1.10", LanTransferChannel.Files, null, CancellationToken.None);
        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.168.1.10"), LanTransferChannel.Files.ServicePort), files.EndPoint);
        Assert.False(files.IsNetworkRequired);
        LanTransferRoute games = await LanTransferSession.ResolveAsync(" 192.168.1.10 ", LanTransferChannel.Games, Loopback, CancellationToken.None);
        Assert.Equal(LanTransferChannel.Games.ServicePort, games.EndPoint.Port);
        Assert.True(games.IsNetworkRequired);
        Assert.Equal(50000, (await LanTransferSession.ResolveAsync("192.168.1.10:50000", LanTransferChannel.Games, null, CancellationToken.None)).EndPoint.Port);
        Assert.Equal("192.168.1.10", LanTransferSession.FormatEndPoint(games.EndPoint.Address, games.EndPoint.Port, LanTransferChannel.Games));
        Assert.Equal("192.168.1.10:47655", LanTransferSession.FormatEndPoint(games.EndPoint.Address, games.EndPoint.Port, LanTransferChannel.Files));
    }


    [Fact]
    public async Task Resolve_PicksTheComputerAddressInTheSelectedNetwork()
    {
        if (GetRealNetwork() is not LanTransferNetwork network)
        {
            return;
        }
        LanTransferRoute route = await LanTransferSession.ResolveAsync(Environment.MachineName, LanTransferChannel.Files, network, CancellationToken.None);
        Assert.Equal(network.Address, route.EndPoint.Address);
        Assert.Equal(LanTransferErrorKind.InvalidAddress, (await Assert.ThrowsAsync<LanTransferException>(() => LanTransferSession.ResolveAsync("192.168.1.10:0", LanTransferChannel.Files, null, CancellationToken.None))).Kind);
    }


    #endregion



    #region 发现


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Search_FindsTheShareOnThisNetworkOnly(bool shareOnSelectedNetworkOnly)
    {
        if (GetRealNetwork() is not LanTransferNetwork network)
        {
            return;
        }
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, "1.2.3", LanTransferChannel.Games, shareOnSelectedNetworkOnly ? network.Address : null);
        if (!server.IsDiscoveryAvailable)
        {
            return;
        }
        TimeSpan duration = TimeSpan.FromSeconds(1);
        Task<List<LanTransferPeer>> games = LanTransferDiscovery.SearchAsync(LanTransferChannel.Games, network, duration, CancellationToken.None);
        Task<List<LanTransferPeer>> files = LanTransferDiscovery.SearchAsync(LanTransferChannel.Files, network, duration, CancellationToken.None);
        LanTransferPeer peer = Assert.Single(await games, x => x.EndPoint.Address.Equals(network.Address));
        Assert.Equal(server.Port, peer.EndPoint.Port);
        Assert.Equal("1.2.3", peer.AppVersion);
        Assert.False(peer.IsOpen);
        Assert.Same(network, peer.Network);
        Assert.DoesNotContain(await files, x => x.ShareId == peer.ShareId);
    }


    [Fact]
    public async Task Search_TellsWhetherACodeIsNeeded()
    {
        if (GetRealNetwork() is not LanTransferNetwork network)
        {
            return;
        }
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, null, LanTransferChannel.Games, network.Address, requiresCode: false);
        if (!server.IsDiscoveryAvailable)
        {
            return;
        }
        async Task<bool> IsOpenAsync()
        {
            List<LanTransferPeer> peers = await LanTransferDiscovery.SearchAsync(LanTransferChannel.Games, network, TimeSpan.FromSeconds(1), CancellationToken.None);
            return Assert.Single(peers, x => x.EndPoint.Address.Equals(network.Address)).IsOpen;
        }
        Assert.True(await IsOpenAsync());

        // 单独断开后，只有这台设备要输入
        LanTransferRoute route = new(new IPEndPoint(network.Address, server.Port), network, true);
        await LanTransferSession.ConnectAsync(route, null, CancellationToken.None);
        server.Disconnect(server.Peers.Single());
        Assert.False(await IsOpenAsync());
        await LanTransferSession.ConnectAsync(route, server.Code, CancellationToken.None);
        Assert.True(await IsOpenAsync());

        server.RequiresCode = true;
        Assert.False(await IsOpenAsync());
    }


    [Fact]
    public async Task Search_ReturnsNothingWhenTheNetworkIsLost()
    {
        Assert.Empty(await LanTransferDiscovery.SearchAsync(LanTransferChannel.Files, CreateNetwork("lost", "192.0.2.1"), TimeSpan.FromSeconds(1), CancellationToken.None));
        Assert.Empty(await LanTransferDiscovery.DiscoverAsync(LanTransferChannel.Files, CreateNetwork("lost", "192.0.2.1", id: "{lost}"), CancellationToken.None));
    }


    [Fact]
    public async Task Search_CanBeCanceled()
    {
        using var cancellation = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LanTransferDiscovery.SearchAsync(LanTransferChannel.Files, Loopback, TimeSpan.FromSeconds(30), cancellation.Token));
    }


    #endregion


}

using Starward.Features.LanTransfer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Xunit;
using static Starward.Features.LanTransfer.FirewallInterop;

namespace Starward.Tests;

/// <summary>
/// 判断 Windows 防火墙会不会拦截，以及放行时怎么改规则。规则用的是系统真正的规则对象，但从不加入防火墙，不会改动系统设置。
/// </summary>
public class LanTransferFirewallTests
{

    private const string Program = @"D:\Games\Moonward\current\Moonward.exe";

    private const int TcpPort = 47655, UdpPort = 47656;


    private static LanTransferFirewallProfile CreateProfile(int type, bool enabled = true, bool blocksAll = false, bool allowsByDefault = false) => new(type, enabled, blocksAll, allowsByDefault);


    private static LanTransferNetwork CreateNetwork(string name, LanTransferNetworkKind kind = LanTransferNetworkKind.Wired)
    {
        return new LanTransferNetwork { Id = name, Name = name, Kind = kind, Address = IPAddress.Parse("192.168.1.2"), Mask = IPAddress.Parse("255.255.255.0") };
    }


    private static INetFwRule CreateRule(string name, string? program, bool allow, int protocol, int profiles, string? ports = null, string? remote = null, int direction = NET_FW_RULE_DIR_IN, bool enabled = true)
    {
        INetFwRule rule = FirewallInterop.CreateRule();
        rule.PutName(name);
        rule.PutApplicationName(program);
        rule.PutProtocol(protocol);
        if (ports is not null)
        {
            rule.PutLocalPorts(ports);
        }
        if (remote is not null)
        {
            rule.PutRemoteAddresses(remote);
        }
        rule.PutDirection(direction);
        rule.PutProfiles(profiles);
        rule.PutAction(allow ? NET_FW_ACTION_ALLOW : NET_FW_ACTION_BLOCK);
        rule.PutEnabled(enabled);
        return rule;
    }


    private static LanTransferFirewallState GetState(int type, params IEnumerable<INetFwRule> rules)
    {
        List<LanTransferFirewallRule> items = rules.Where(x => x.GetEnabled() && x.GetDirection() == NET_FW_RULE_DIR_IN).Select(x => LanTransferFirewall.ReadRule(x, Program)).OfType<LanTransferFirewallRule>().ToList();
        return LanTransferFirewall.GetState(CreateProfile(type), items, TcpPort, UdpPort);
    }


    [Fact]
    public void Profile_DecidesWithoutRules()
    {
        Assert.Equal(LanTransferFirewallState.Allowed, LanTransferFirewall.GetState(CreateProfile(NET_FW_PROFILE2_PUBLIC, enabled: false, blocksAll: true), [], TcpPort, UdpPort));
        Assert.Equal(LanTransferFirewallState.Blocked, LanTransferFirewall.GetState(CreateProfile(NET_FW_PROFILE2_PUBLIC), [], TcpPort, UdpPort));
        Assert.Equal(LanTransferFirewallState.Allowed, LanTransferFirewall.GetState(CreateProfile(NET_FW_PROFILE2_PUBLIC, allowsByDefault: true), [], TcpPort, UdpPort));
        // 阻止所有传入连接时，允许的规则也不起作用
        LanTransferFirewallRule allow = new(true, NET_FW_IP_PROTOCOL_ANY, NET_FW_PROFILE2_ALL, null, "*");
        Assert.Equal(LanTransferFirewallState.AllBlocked, LanTransferFirewall.GetState(CreateProfile(NET_FW_PROFILE2_PUBLIC, blocksAll: true), [allow], TcpPort, UdpPort));
    }


    [Fact]
    public void WindowsPrompt_AllowedOnlyOnPrivateNetworks()
    {
        // Windows 的提示会给 TCP 和 UDP 各建一条，路径是小写
        INetFwRule[] rules =
        [
            CreateRule("moonward.exe", Program.ToLowerInvariant(), true, NET_FW_IP_PROTOCOL_TCP, NET_FW_PROFILE2_PRIVATE),
            CreateRule("moonward.exe", Program.ToLowerInvariant(), true, NET_FW_IP_PROTOCOL_UDP, NET_FW_PROFILE2_PRIVATE),
        ];
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(NET_FW_PROFILE2_PRIVATE, rules));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(NET_FW_PROFILE2_PUBLIC, rules));
        // 只允许 TCP 时搜索不到
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(NET_FW_PROFILE2_PRIVATE, rules[0]));
    }


    [Fact]
    public void Rules_OfOtherProgramsAreIgnored()
    {
        const int all = NET_FW_PROFILE2_ALL, any = NET_FW_IP_PROTOCOL_ANY, type = NET_FW_PROFILE2_PUBLIC;
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("other", @"D:\Other\Moonward.exe", true, any, all)));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("app package", null, true, any, all)));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("outbound", Program, true, any, all, direction: 2)));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("disabled", Program, true, any, all, enabled: false)));
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(type, CreateRule("program", Program, true, any, all)));
        // 其他程序的阻止规则不影响本程序
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(type, CreateRule("program", Program, true, any, all), CreateRule("other", @"D:\Other\Moonward.exe", false, any, all)));
        // 阻止个别地址不影响其他电脑，阻止整个网段才算
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(type, CreateRule("program", Program, true, any, all), CreateRule("one", Program, false, any, all, remote: "8.8.8.8")));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("program", Program, true, any, all), CreateRule("subnet", Program, false, any, all, remote: "LocalSubnet")));
    }


    [Fact]
    public void Rules_ForPortsOfAnyProgramCount()
    {
        const int all = NET_FW_PROFILE2_ALL, type = NET_FW_PROFILE2_PUBLIC;
        INetFwRule udp = CreateRule("udp", null, true, NET_FW_IP_PROTOCOL_UDP, all, "5353,47650-47660");
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(type, CreateRule("tcp", null, true, NET_FW_IP_PROTOCOL_TCP, all, "47655"), udp));
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(type, CreateRule("tcp", null, true, NET_FW_IP_PROTOCOL_TCP, all, "80"), udp));
    }


    [Theory]
    [InlineData(null, true)]
    [InlineData("*", true)]
    [InlineData("47655", true)]
    [InlineData("80, 47655", true)]
    [InlineData("47000-48000", true)]
    [InlineData("80,443,8000-9000", false)]
    [InlineData("RPC", false)]
    [InlineData("4765", false)]
    public void ContainsPort_ReadsListsAndRanges(string? ports, bool expected)
    {
        Assert.Equal(expected, LanTransferFirewall.ContainsPort(ports, TcpPort));
    }


    [Fact]
    public void Evaluate_NamesTheBlockedNetworks()
    {
        LanTransferNetwork lan = CreateNetwork("以太网"), wlan = CreateNetwork("WLAN", LanTransferNetworkKind.Wireless), vm = CreateNetwork("VMware", LanTransferNetworkKind.Virtual);
        LanTransferFirewallProfile open = CreateProfile(NET_FW_PROFILE2_PRIVATE, enabled: false), closed = CreateProfile(NET_FW_PROFILE2_PUBLIC), strict = CreateProfile(NET_FW_PROFILE2_DOMAIN, blocksAll: true);

        LanTransferFirewallResult result = LanTransferFirewall.Evaluate([lan, wlan], x => x == lan ? closed : open, [], TcpPort, UdpPort);
        Assert.Equal(LanTransferFirewallState.Blocked, result.State);
        Assert.Equal([lan], result.Networks);

        // 虚拟网卡通常是公用网络，不能因为它提示
        Assert.Equal(LanTransferFirewallState.Allowed, LanTransferFirewall.Evaluate([wlan, vm], x => x == vm ? closed : open, [], TcpPort, UdpPort).State);
        Assert.Equal(LanTransferFirewallState.Blocked, LanTransferFirewall.Evaluate([vm], _ => closed, [], TcpPort, UdpPort).State);

        result = LanTransferFirewall.Evaluate([lan, wlan], x => x == lan ? closed : strict, [], TcpPort, UdpPort);
        Assert.Equal(LanTransferFirewallState.AllBlocked, result.State);
        Assert.Equal([wlan], result.Networks);
        Assert.Equal(LanTransferFirewallState.Allowed, LanTransferFirewall.Evaluate([], _ => closed, [], TcpPort, UdpPort).State);
    }


    [Fact]
    public void Allow_AddsRuleForLanOnly()
    {
        List<INetFwRule> added = [];
        LanTransferFirewall.Allow([], Program, added.Add);
        INetFwRule rule = Assert.Single(added);
        Assert.Equal(Program, rule.GetApplicationName());
        Assert.Equal(NET_FW_RULE_DIR_IN, rule.GetDirection());
        Assert.Equal(NET_FW_ACTION_ALLOW, rule.GetAction());
        Assert.True(rule.GetEnabled());
        // 系统会把网段改写成带掩码的形式，但不会变成任意地址
        string[] addresses = rule.GetRemoteAddresses()!.Split(',');
        Assert.Equal(5, addresses.Length);
        Assert.Contains("LocalSubnet", addresses);
        Assert.Contains(addresses, x => x.StartsWith("192.168.0.0/"));
        foreach (int type in new[] { NET_FW_PROFILE2_DOMAIN, NET_FW_PROFILE2_PRIVATE, NET_FW_PROFILE2_PUBLIC })
        {
            Assert.Equal(LanTransferFirewallState.Allowed, GetState(type, rule));
        }
    }


    [Fact]
    public void Allow_DisablesBlockRulesOfThisProgramOnly()
    {
        const int all = NET_FW_PROFILE2_ALL;
        INetFwRule tcp = CreateRule("Moonward", Program.ToLowerInvariant(), false, NET_FW_IP_PROTOCOL_TCP, NET_FW_PROFILE2_PUBLIC);
        INetFwRule udp = CreateRule("Moonward", Program, false, NET_FW_IP_PROTOCOL_UDP, NET_FW_PROFILE2_PUBLIC);
        INetFwRule other = CreateRule("Other", @"D:\Other\Moonward.exe", false, NET_FW_IP_PROTOCOL_TCP, all);
        INetFwRule outbound = CreateRule("Moonward", Program, false, NET_FW_IP_PROTOCOL_TCP, all, direction: 2);
        List<INetFwRule> rules = [tcp, udp, other, outbound];
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(NET_FW_PROFILE2_PUBLIC, rules));

        LanTransferFirewall.Allow([.. rules], Program, rules.Add);
        Assert.Equal(5, rules.Count);
        Assert.False(tcp.GetEnabled());
        Assert.False(udp.GetEnabled());
        Assert.True(other.GetEnabled());
        Assert.True(outbound.GetEnabled());
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(NET_FW_PROFILE2_PUBLIC, rules));
    }


    [Fact]
    public void Allow_ReusesItsOwnRule()
    {
        List<INetFwRule> rules = [];
        LanTransferFirewall.Allow([], Program, rules.Add);
        // 另一个安装位置的规则同名，不能改它
        LanTransferFirewall.Allow([.. rules], @"D:\Other\Moonward.exe", rules.Add);
        Assert.Equal(2, rules.Count);
        rules[0].PutEnabled(false);
        rules[0].PutProfiles(NET_FW_PROFILE2_PRIVATE);
        Assert.Equal(LanTransferFirewallState.Blocked, GetState(NET_FW_PROFILE2_PUBLIC, rules));

        LanTransferFirewall.Allow([.. rules], Program, rules.Add);
        Assert.Equal(2, rules.Count);
        Assert.Equal(LanTransferFirewallState.Allowed, GetState(NET_FW_PROFILE2_PUBLIC, rules));
    }


    [Fact]
    public async Task Check_ReadsThisComputer()
    {
        // 只确认真正的防火墙和网络类别读得出来，结果随电脑的设置而不同
        List<LanTransferNetwork> networks = LanTransferNetwork.GetAll();
        LanTransferFirewallResult result = await LanTransferFirewall.CheckAsync(networks, TcpPort, UdpPort);
        Assert.Equal(result.State is LanTransferFirewallState.Allowed, result.Networks.Count == 0);
        INetFwRules rules = CreatePolicy().GetRules();
        Assert.Equal(rules.GetCount(), Enumerate(rules).Count());
        Dictionary<string, int> types = LanTransferFirewall.GetNetworkTypes();
        foreach (LanTransferNetwork network in networks.Where(x => x.Kind is LanTransferNetworkKind.Wireless))
        {
            Assert.Contains(network.Id, types);
        }
    }

}

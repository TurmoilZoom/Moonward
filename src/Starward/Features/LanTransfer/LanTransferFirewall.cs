using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>Windows 防火墙对其他电脑的连接会怎么处理。</summary>
internal enum LanTransferFirewallState
{

    /// <summary>不会拦截。</summary>
    Allowed,

    /// <summary>会拦截，添加规则后可以放行。</summary>
    Blocked,

    /// <summary>设为阻止所有传入连接，规则不起作用，只能由用户关掉这个选项。</summary>
    AllBlocked,

}


/// <summary>
/// 防火墙在一类网络上的设置。
/// </summary>
/// <param name="Type">网络类别：域、专用或公用。</param>
/// <param name="IsEnabled">防火墙已开启。</param>
/// <param name="BlocksAll">阻止所有传入连接。</param>
/// <param name="AllowsByDefault">没有规则时允许传入连接，默认不允许。</param>
internal sealed record LanTransferFirewallProfile(int Type, bool IsEnabled, bool BlocksAll, bool AllowsByDefault);


/// <summary>
/// 一条已启用的、与本程序有关的传入规则。
/// </summary>
/// <param name="IsAllow">允许，否则为阻止。阻止的规则优先。</param>
/// <param name="Protocol">协议编号，256 为任意。</param>
/// <param name="Profiles">适用的网络类别。</param>
/// <param name="LocalPorts">适用的本机端口，空或星号为任意。</param>
/// <param name="RemoteAddresses">适用的对方地址，空或星号为任意。</param>
internal sealed record LanTransferFirewallRule(bool IsAllow, int Protocol, int Profiles, string? LocalPorts, string? RemoteAddresses);


/// <param name="State">最严重的一种情况。</param>
/// <param name="Networks">处于这种情况的网络。</param>
internal sealed record LanTransferFirewallResult(LanTransferFirewallState State, IReadOnlyList<LanTransferNetwork> Networks);


/// <summary>
/// 检查 Windows 防火墙是否会拦截其他电脑连接本机，并在用户同意后放行。检查不需要管理员权限，放行需要。
/// </summary>
/// <remarks>
/// 只能查到 Windows 自带的防火墙，查不到其他安全软件。
/// </remarks>
internal static partial class LanTransferFirewall
{

    /// <summary>显示在 Windows 防火墙规则列表里的名称，也用来找到自己添加的规则。</summary>
    internal const string RuleName = "Moonward (LAN)";

    /// <summary>只允许局域网：本机所在的网段，以及只在局域网内使用的地址。</summary>
    internal const string LanAddresses = "LocalSubnet,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,169.254.0.0/16";


    #region 检查


    /// <summary>
    /// 检查其他电脑能否通过这些网络连接本机。
    /// </summary>
    /// <param name="networks">正在共享的网络。</param>
    /// <param name="tcpPort">传输使用的端口。</param>
    /// <param name="udpPort">搜索使用的端口。</param>
    /// <exception cref="System.Runtime.InteropServices.COMException">防火墙服务没有运行。</exception>
    public static async Task<LanTransferFirewallResult> CheckAsync(IReadOnlyList<LanTransferNetwork> networks, int tcpPort, int udpPort)
    {
        return await Task.Run(() =>
        {
            string path = Environment.ProcessPath!;
            Dictionary<string, int> types = GetNetworkTypes();
            INetFwPolicy2 policy = FirewallInterop.CreatePolicy();
            try
            {
                List<LanTransferFirewallProfile> profiles = [GetProfile(policy, FirewallInterop.NET_FW_PROFILE2_DOMAIN), GetProfile(policy, FirewallInterop.NET_FW_PROFILE2_PRIVATE), GetProfile(policy, FirewallInterop.NET_FW_PROFILE2_PUBLIC)];
                List<LanTransferFirewallRule> rules = profiles.Any(x => x.IsEnabled) ? GetRules(policy, path) : [];
                // 还没有识别的网络（例如刚接上的网线）按公用网络处理，和 Windows 一致
                return Evaluate(networks, x => profiles.First(p => p.Type == types.GetValueOrDefault(x.Id, FirewallInterop.NET_FW_PROFILE2_PUBLIC)), rules, tcpPort, udpPort);
            }
            finally
            {
                FirewallInterop.Release(policy);
            }
        }).ConfigureAwait(false);
    }


    /// <summary>
    /// 综合各个网络的情况。
    /// </summary>
    /// <param name="networks">正在共享的网络。</param>
    /// <param name="getProfile">网络对应的防火墙设置。</param>
    /// <param name="rules">与本程序有关的规则。</param>
    /// <param name="tcpPort">传输使用的端口。</param>
    /// <param name="udpPort">搜索使用的端口。</param>
    public static LanTransferFirewallResult Evaluate(IReadOnlyList<LanTransferNetwork> networks, Func<LanTransferNetwork, LanTransferFirewallProfile> getProfile, IReadOnlyCollection<LanTransferFirewallRule> rules, int tcpPort, int udpPort)
    {
        // 虚拟机、VPN 的网卡通常不用来传输，有真实的网络时不管它们
        List<LanTransferNetwork> physical = networks.Where(x => x.Kind is not LanTransferNetworkKind.Virtual).ToList();
        ILookup<LanTransferFirewallState, LanTransferNetwork> states = (physical.Count > 0 ? physical : networks).ToLookup(x => GetState(getProfile(x), rules, tcpPort, udpPort));
        foreach (LanTransferFirewallState state in (ReadOnlySpan<LanTransferFirewallState>)[LanTransferFirewallState.AllBlocked, LanTransferFirewallState.Blocked])
        {
            if (states.Contains(state))
            {
                return new LanTransferFirewallResult(state, states[state].ToList());
            }
        }
        return new LanTransferFirewallResult(LanTransferFirewallState.Allowed, []);
    }


    /// <summary>
    /// 在一类网络上，其他电脑能否搜到并连接本机。
    /// </summary>
    public static LanTransferFirewallState GetState(LanTransferFirewallProfile profile, IReadOnlyCollection<LanTransferFirewallRule> rules, int tcpPort, int udpPort)
    {
        if (!profile.IsEnabled)
        {
            return LanTransferFirewallState.Allowed;
        }
        if (profile.BlocksAll)
        {
            return LanTransferFirewallState.AllBlocked;
        }
        return IsAllowed(FirewallInterop.NET_FW_IP_PROTOCOL_TCP, tcpPort) && IsAllowed(FirewallInterop.NET_FW_IP_PROTOCOL_UDP, udpPort) ? LanTransferFirewallState.Allowed : LanTransferFirewallState.Blocked;

        bool IsAllowed(int protocol, int port)
        {
            List<LanTransferFirewallRule> matched = rules.Where(x => (x.Profiles & profile.Type) != 0
                                                                     && (x.Protocol == protocol || x.Protocol == FirewallInterop.NET_FW_IP_PROTOCOL_ANY)
                                                                     && ContainsPort(x.LocalPorts, port)).ToList();
            // 只针对个别地址的阻止规则不影响其他电脑
            return !matched.Any(x => !x.IsAllow && CoversLan(x.RemoteAddresses)) && (profile.AllowsByDefault || matched.Any(x => x.IsAllow));
        }
    }


    private static bool IsAny(string? value) => string.IsNullOrWhiteSpace(value) || value == "*";

    private static bool CoversLan(string? addresses) => IsAny(addresses) || addresses!.Contains("LocalSubnet", StringComparison.OrdinalIgnoreCase);


    /// <summary>
    /// 端口是否在规则的范围里，规则写作 <c>80,1000-2000</c> 的形式。
    /// </summary>
    internal static bool ContainsPort(string? ports, int port)
    {
        if (IsAny(ports))
        {
            return true;
        }
        foreach (string part in ports!.Split(',', StringSplitOptions.TrimEntries))
        {
            string[] range = part.Split('-');
            // 还可能是 RPC 这样的名称
            if (int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first) && int.TryParse(range[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last) && first <= port && port <= last)
            {
                return true;
            }
        }
        return false;
    }


    private static LanTransferFirewallProfile GetProfile(INetFwPolicy2 policy, int type)
    {
        return new LanTransferFirewallProfile(type, policy.GetFirewallEnabled(type), policy.GetBlockAllInboundTraffic(type), policy.GetDefaultInboundAction(type) == FirewallInterop.NET_FW_ACTION_ALLOW);
    }


    private static List<LanTransferFirewallRule> GetRules(INetFwPolicy2 policy, string path)
    {
        List<LanTransferFirewallRule> result = [];
        INetFwRules rules = policy.GetRules();
        try
        {
            foreach (INetFwRule rule in FirewallInterop.Enumerate(rules))
            {
                try
                {
                    if (rule.GetEnabled() && rule.GetDirection() == FirewallInterop.NET_FW_RULE_DIR_IN && ReadRule(rule, path) is LanTransferFirewallRule item)
                    {
                        result.Add(item);
                    }
                }
                finally
                {
                    FirewallInterop.Release(rule);
                }
            }
        }
        finally
        {
            FirewallInterop.Release(rules);
        }
        return result;
    }


    /// <returns>与本程序无关时为 <see langword="null"/>。</returns>
    internal static LanTransferFirewallRule? ReadRule(INetFwRule rule, string path)
    {
        bool isAllow = rule.GetAction() == FirewallInterop.NET_FW_ACTION_ALLOW;
        string? program = rule.GetApplicationName(), ports = null;
        int protocol = rule.GetProtocol();
        // 其他协议没有端口，读取会出错
        if (protocol is FirewallInterop.NET_FW_IP_PROTOCOL_TCP or FirewallInterop.NET_FW_IP_PROTOCOL_UDP)
        {
            ports = rule.GetLocalPorts();
        }
        if (string.IsNullOrEmpty(program))
        {
            // 不限程序、按端口放行的规则也有效；没写端口的多半是商店应用的规则，与本程序无关
            if (!isAllow || IsAny(ports) || !string.IsNullOrEmpty(rule.GetServiceName()))
            {
                return null;
            }
        }
        else if (!IsSameProgram(program, path))
        {
            return null;
        }
        int profiles = 0;
        rule.GetProfiles(ref profiles);
        return new LanTransferFirewallRule(isAllow, protocol, profiles, ports, rule.GetRemoteAddresses());
    }


    private static bool IsSameProgram(string? program, string path) => program is not null && string.Equals(Environment.ExpandEnvironmentVariables(program), path, StringComparison.OrdinalIgnoreCase);


    /// <summary>
    /// 每块网卡所在网络的类别。
    /// </summary>
    /// <returns>以网卡标识为键，与 <see cref="LanTransferNetwork.Id"/> 相同。</returns>
    internal static Dictionary<string, int> GetNetworkTypes()
    {
        Dictionary<string, int> types = new(StringComparer.OrdinalIgnoreCase);
        INetworkListManager manager = FirewallInterop.CreateNetworkListManager();
        IEnumNetworkConnections connections = manager.GetNetworkConnections();
        try
        {
            while (connections.Next(1, out INetworkConnection? connection, out uint count) >= 0 && count > 0 && connection is not null)
            {
                INetwork network = connection.GetNetwork();
                types[connection.GetAdapterId().ToString("B")] = network.GetCategory() switch
                {
                    FirewallInterop.NLM_NETWORK_CATEGORY_PRIVATE => FirewallInterop.NET_FW_PROFILE2_PRIVATE,
                    FirewallInterop.NLM_NETWORK_CATEGORY_DOMAIN_AUTHENTICATED => FirewallInterop.NET_FW_PROFILE2_DOMAIN,
                    _ => FirewallInterop.NET_FW_PROFILE2_PUBLIC,
                };
                FirewallInterop.Release(network);
                FirewallInterop.Release(connection);
            }
        }
        finally
        {
            FirewallInterop.Release(connections);
            FirewallInterop.Release(manager);
        }
        return types;
    }


    #endregion



    #region 放行


    /// <summary>
    /// 允许局域网里的电脑连接本程序，在提权的进程里调用。
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">没有管理员权限。</exception>
    public static void Allow()
    {
        INetFwRules rules = FirewallInterop.CreatePolicy().GetRules();
        Allow(FirewallInterop.Enumerate(rules).ToList(), Environment.ProcessPath!, rules.Add);
    }


    /// <param name="rules">已有的全部规则。</param>
    /// <param name="path">本程序的完整路径。</param>
    /// <param name="add">把新规则加入防火墙。</param>
    internal static void Allow(IReadOnlyCollection<INetFwRule> rules, string path, Action<INetFwRule> add)
    {
        INetFwRule? own = null;
        foreach (INetFwRule rule in rules.Where(x => x.GetDirection() == FirewallInterop.NET_FW_RULE_DIR_IN && IsSameProgram(x.GetApplicationName(), path)))
        {
            if (rule.GetName() == RuleName)
            {
                own ??= rule;
            }
            else if (rule.GetEnabled() && rule.GetAction() == FirewallInterop.NET_FW_ACTION_BLOCK)
            {
                // 在 Windows 的提示里点过「取消」就会留下阻止的规则，它比允许的优先；只停用不删除，用户还能改回来
                rule.PutEnabled(false);
            }
        }
        INetFwRule target = own ?? FirewallInterop.CreateRule();
        if (own is null)
        {
            target.PutName(RuleName);
            target.PutApplicationName(path);
            target.PutProtocol(FirewallInterop.NET_FW_IP_PROTOCOL_ANY);
            target.PutDirection(FirewallInterop.NET_FW_RULE_DIR_IN);
        }
        // 用网线直连时 Windows 当作公用网络，所以各类网络都要允许
        target.PutProfiles(FirewallInterop.NET_FW_PROFILE2_ALL);
        target.PutRemoteAddresses(LanAddresses);
        target.PutAction(FirewallInterop.NET_FW_ACTION_ALLOW);
        target.PutEnabled(true);
        if (own is null)
        {
            add(target);
        }
    }


    #endregion


}

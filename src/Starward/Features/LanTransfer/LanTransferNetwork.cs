using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 网卡的类别，数值越小越优先。
/// </summary>
internal enum LanTransferNetworkKind
{
    /// <summary>有线网卡。虚拟交换机带默认网关时说明它接管了物理网卡，也算有线。</summary>
    Wired,

    Wireless,

    /// <summary>虚拟机、VPN 等虚拟网卡。</summary>
    Virtual,
}



/// <summary>
/// 本机的一个网络：一块网卡上的一个 IPv4 地址。
/// </summary>
internal sealed class LanTransferNetwork
{

    /// <summary>网卡的唯一标识，拔插网线、更换地址后不变。</summary>
    public required string Id { get; init; }

    /// <summary>系统里显示的网卡名，如「以太网」「WLAN」。</summary>
    public required string Name { get; init; }

    public required LanTransferNetworkKind Kind { get; init; }

    public required IPAddress Address { get; init; }

    /// <summary>子网掩码。</summary>
    public required IPAddress Mask { get; init; }

    /// <summary>链路速度（bit/s），未知时为 0。</summary>
    public long Speed { get; init; }



    /// <summary>
    /// 本机当前可用的网络，已启用、非回环，优先使用的排在前面。要查询每块网卡，不要在界面线程调用。
    /// </summary>
    public static List<LanTransferNetwork> GetAll()
    {
        List<LanTransferNetwork> networks = [];
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }
            try
            {
                IPInterfaceProperties properties = nic.GetIPProperties();
                bool hasGateway = properties.GatewayAddresses.Any(x => x.Address.AddressFamily == AddressFamily.InterNetwork && !x.Address.Equals(IPAddress.Any));
                LanTransferNetworkKind? kind = null;
                foreach (UnicastIPAddressInformation info in properties.UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(info.Address) || IsProxyAddress(info.Address))
                    {
                        continue;
                    }
                    kind ??= GetKind(nic.NetworkInterfaceType, IsHardware(properties.GetIPv4Properties().Index), hasGateway);
                    networks.Add(new LanTransferNetwork
                    {
                        Id = nic.Id,
                        Name = nic.Name,
                        Kind = kind.Value,
                        Address = info.Address,
                        Mask = info.IPv4Mask,
                        // 虚拟网卡报告的速度没有意义
                        Speed = kind is LanTransferNetworkKind.Virtual ? 0 : Math.Max(0, nic.Speed),
                    });
                }
            }
            // 枚举期间网卡被停用或拔出
            catch (NetworkInformationException) { }
        }
        return Sort(networks);
    }


    /// <summary>
    /// 按优先顺序排列：有线、无线、虚拟，同类里快的在前。
    /// </summary>
    public static List<LanTransferNetwork> Sort(IEnumerable<LanTransferNetwork> networks)
    {
        return networks.OrderBy(x => x.Kind)
                       .ThenByDescending(x => x.Speed)
                       .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                       .ToList();
    }


    /// <summary>
    /// 判断网卡的类别。
    /// </summary>
    /// <param name="type">系统报告的类型，虚拟机的网卡也会报告成以太网。</param>
    /// <param name="isHardware">是否为物理网卡。</param>
    /// <param name="hasGateway">是否有默认网关。</param>
    public static LanTransferNetworkKind GetKind(NetworkInterfaceType type, bool isHardware, bool hasGateway)
    {
        return type switch
        {
            NetworkInterfaceType.Wireless80211 => LanTransferNetworkKind.Wireless,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx when isHardware || hasGateway => LanTransferNetworkKind.Wired,
            _ => LanTransferNetworkKind.Virtual,
        };
    }


    /// <summary>
    /// 198.18.0.0/15 是保留的测试网段，代理软件的虚拟网卡常用它，其他设备连不上。
    /// </summary>
    public static bool IsProxyAddress(IPAddress address)
    {
        return address.GetAddressBytes() is [198, 18 or 19, _, _];
    }


    /// <summary>
    /// 在列表里找到同一个网络。地址可能重新分配过，同一块网卡就算同一个网络。
    /// </summary>
    /// <returns>没有连接时为 <see langword="null"/>。</returns>
    public LanTransferNetwork? FindIn(IReadOnlyCollection<LanTransferNetwork> networks)
    {
        return networks.FirstOrDefault(x => x.Id == Id && x.Address.Equals(Address)) ?? networks.FirstOrDefault(x => x.Id == Id);
    }


    /// <summary>
    /// 这个地址是否在同一网段，不经过路由器就能到达。
    /// </summary>
    public bool Contains(IPAddress address)
    {
        byte[] local = Address.GetAddressBytes(), mask = Mask.GetAddressBytes(), remote = address.GetAddressBytes();
        if (remote.Length != local.Length)
        {
            return false;
        }
        for (int i = 0; i < local.Length; i++)
        {
            if ((local[i] & mask[i]) != (remote[i] & mask[i]))
            {
                return false;
            }
        }
        return true;
    }


    /// <summary>
    /// 本网段的广播地址。
    /// </summary>
    public IPAddress GetBroadcastAddress()
    {
        byte[] address = Address.GetAddressBytes(), mask = Mask.GetAddressBytes();
        for (int i = 0; i < address.Length; i++)
        {
            address[i] = (byte)(address[i] | ~mask[i]);
        }
        return new IPAddress(address);
    }



    #region 物理网卡


    /// <summary>
    /// 是否为物理网卡。.NET 没有提供，查不到时按虚拟网卡处理，只影响排序。
    /// </summary>
    private static bool IsHardware(int index)
    {
        var row = new MIB_IF_ROW2 { InterfaceIndex = (uint)index };
        return GetIfEntry2(ref row) == 0 && (row.InterfaceAndOperStatusFlags & 1) != 0;
    }


    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint GetIfEntry2(ref MIB_IF_ROW2 row);


    /// <summary>只声明用到的字段。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 1352)]
    private struct MIB_IF_ROW2
    {

        [FieldOffset(8)]
        public uint InterfaceIndex;

        /// <summary>最低位是 HardwareInterface。</summary>
        [FieldOffset(1152)]
        public byte InterfaceAndOperStatusFlags;

    }


    #endregion

}

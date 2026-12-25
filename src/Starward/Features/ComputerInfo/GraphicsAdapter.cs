using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Starward.Features.ComputerInfo;

/// <summary>
/// 系统里登记的一个显示适配器。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <param name="Name">名称</param>
/// <param name="DriverVersion">Windows 驱动版本</param>
/// <param name="InstanceId">设备实例 ID，如 <c>PCI\VEN_10DE&amp;DEV_2D04&amp;…</c></param>
internal partial record GraphicsAdapter(string Name, string DriverVersion, string InstanceId)
{

    /// <summary>PCI 位置，用来在驱动的库里找到同一块显卡；系统没有提供时为 null。</summary>
    public (uint Bus, uint Device, uint Function)? PciAddress { get; init; }


    /// <summary>驱动的发布日期，由厂商填写；没有时为 null。</summary>
    public DateTime? DriverDate { get; init; }


    public bool IsNvidia => PciId is { Vendor: 0x10DE };


    /// <summary>
    /// 挑出真正的显卡，按专用显存从大到小排列：双显卡笔记本的独立显卡排在核显前面。
    /// </summary>
    /// <param name="adapters">系统里登记的全部显示适配器</param>
    /// <param name="videoMemory">各显卡的专用显存，以厂商、设备编号为键</param>
    /// <returns>显卡及其专用显存字节数，查不到显存时为 0</returns>
    public static List<(GraphicsAdapter Adapter, ulong Memory)> SelectPhysical(IReadOnlyCollection<GraphicsAdapter> adapters, IReadOnlyDictionary<(uint Vendor, uint Device), ulong> videoMemory)
    {
        // 远程控制、串流软件装的虚拟显示适配器挂在 ROOT / SWD 下，不是显卡；只有虚拟适配器时（虚拟机）照常列出
        var physical = adapters.Where(x => !x.IsVirtual).ToList();
        return (physical.Count > 0 ? physical : adapters)
            .Select(x => (Adapter: x, Memory: x.PciId is { } id ? videoMemory.GetValueOrDefault(id) : 0))
            .OrderByDescending(x => x.Memory)
            .ToList();
    }


    private bool IsVirtual => InstanceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || InstanceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);


    /// <summary>厂商与设备编号；不是 PCI 设备（如 ARM 处理器自带的显卡）时为 null。</summary>
    private (uint Vendor, uint Device)? PciId
    {
        get
        {
            Match match = PciIdRegex().Match(InstanceId);
            return match.Success ? (Convert.ToUInt32(match.Groups[1].Value, 16), Convert.ToUInt32(match.Groups[2].Value, 16)) : null;
        }
    }


    [GeneratedRegex(@"^PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex PciIdRegex();

}

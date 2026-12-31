using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 面板上各项目的先后顺序。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>存成逗号分隔的名称，始终包含全部项目，勾选哪些另外保存。</remarks>
internal static class PerformanceOverlayOrder
{

    /// <summary>默认顺序，同一硬件的放在一组。新增项目要同时加在这里，已保存的顺序会按这里的位置插入它。</summary>
    private static readonly PerformanceOverlayItems[][] Groups =
    [
        [PerformanceOverlayItems.FrameRate, PerformanceOverlayItems.FrameRateLow],
        [PerformanceOverlayItems.GpuUsage, PerformanceOverlayItems.GpuTemperature, PerformanceOverlayItems.GpuFan, PerformanceOverlayItems.GpuClock, PerformanceOverlayItems.GpuPower],
        [PerformanceOverlayItems.GpuMemory],
        [PerformanceOverlayItems.CpuUsage, PerformanceOverlayItems.CpuCoreUsage, PerformanceOverlayItems.CpuClock, PerformanceOverlayItems.CpuPower],
        [PerformanceOverlayItems.Memory],
    ];

    /// <summary>默认顺序。</summary>
    public static readonly PerformanceOverlayItems[] Default = [.. Groups.SelectMany(x => x)];

    private static readonly Dictionary<string, PerformanceOverlayItems> ItemsByName = Default.ToDictionary(x => x.ToString(), StringComparer.Ordinal);


    /// <summary>
    /// 解析设置里存的顺序。
    /// </summary>
    /// <param name="value">设置值，为空时得到默认顺序。不认识的和重复的名称跳过。</param>
    /// <returns>全部项目的顺序。</returns>
    public static PerformanceOverlayItems[] Parse(string? value)
    {
        string[] names = value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        return Complete(names.Where(ItemsByName.ContainsKey).Select(x => ItemsByName[x]));
    }


    /// <summary>
    /// 转成设置值。
    /// </summary>
    /// <param name="order">全部项目的顺序。</param>
    /// <returns>与默认顺序相同时为 null，以后默认顺序变了也能跟上。</returns>
    public static string? Serialize(PerformanceOverlayItems[] order) => order.SequenceEqual(Default) ? null : string.Join(',', order);


    /// <summary>
    /// 把一部分项目的顺序补成全部项目的顺序。
    /// 缺的跟在同一硬件的项目旁边，以后勾选它时，不会把同一硬件的数值拆成几处。
    /// </summary>
    /// <param name="order">一部分项目的顺序，例如只有勾选的。</param>
    /// <returns>全部项目的顺序，给出的项目先后不变。</returns>
    public static PerformanceOverlayItems[] Complete(IEnumerable<PerformanceOverlayItems> order)
    {
        List<PerformanceOverlayItems> result = [.. order.Distinct()];
        // 前一组的最后一项，按默认顺序逐个补，轮到这一组时它一定已经在里面
        PerformanceOverlayItems? previous = null;
        foreach (PerformanceOverlayItems[] group in Groups)
        {
            for (int i = 0; i < group.Length; i++)
            {
                if (result.Contains(group[i]))
                {
                    continue;
                }
                int index;
                if (i > 0)
                {
                    index = result.IndexOf(group[i - 1]) + 1;
                }
                else if (group.FirstOrDefault(result.Contains) is var next and not PerformanceOverlayItems.None)
                {
                    index = result.IndexOf(next);
                }
                else
                {
                    index = previous is PerformanceOverlayItems item ? result.IndexOf(item) + 1 : 0;
                }
                result.Insert(index, group[i]);
            }
            previous = group[^1];
        }
        return [.. result];
    }

}

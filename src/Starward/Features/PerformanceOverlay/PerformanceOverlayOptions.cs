using System;

namespace Starward.Features.PerformanceOverlay;

/// <summary>面板上可以显示的项目，默认的显示顺序见 <see cref="PerformanceOverlayOrder"/>。以名称存入设置，不要改名。</summary>
[Flags]
public enum PerformanceOverlayItems
{
    None = 0,
    FrameRate = 1 << 0,
    FrameRateLow = 1 << 1,
    GpuUsage = 1 << 2,
    GpuTemperature = 1 << 3,
    GpuFan = 1 << 4,
    GpuClock = 1 << 5,
    GpuPower = 1 << 6,
    GpuMemory = 1 << 7,
    CpuUsage = 1 << 8,
    CpuCoreUsage = 1 << 9,
    CpuClock = 1 << 10,
    CpuPower = 1 << 11,
    Memory = 1 << 12,
    All = FrameRate | FrameRateLow | GpuUsage | GpuTemperature | GpuFan | GpuClock | GpuPower | GpuMemory | CpuUsage | CpuCoreUsage | CpuClock | CpuPower | Memory,
}


/// <summary>
/// 几组预先选好的显示项目。不写成 <see cref="PerformanceOverlayItems"/> 的成员：
/// 设置里存的是名称，用户自己勾选的组合会被写成「标准 + 某项」，以后调整预设时跟着变。
/// </summary>
internal static class PerformanceOverlayPresets
{

    /// <summary>与帧率有关的项目，要授权后才读得到，见 <see cref="FrameRateAccess"/>。</summary>
    public const PerformanceOverlayItems FrameRates = PerformanceOverlayItems.FrameRate | PerformanceOverlayItems.FrameRateLow;

    /// <summary>精简：只看显卡和处理器忙不忙、显卡热不热。</summary>
    public const PerformanceOverlayItems Compact = PerformanceOverlayItems.GpuUsage | PerformanceOverlayItems.GpuTemperature | PerformanceOverlayItems.CpuUsage;

    /// <summary>标准：再加上最忙的核心、显存和内存，足以看出瓶颈在哪。</summary>
    public const PerformanceOverlayItems Standard = Compact | PerformanceOverlayItems.GpuMemory | PerformanceOverlayItems.CpuCoreUsage | PerformanceOverlayItems.Memory;

    /// <summary>各组预设，顺序与设置页的选项一致。</summary>
    public static readonly PerformanceOverlayItems[] All = [Compact, Standard, PerformanceOverlayItems.All];

    /// <summary>当前勾选的项目是哪一组预设。</summary>
    /// <param name="items">勾选的项目。</param>
    /// <returns>在 <see cref="All"/> 里的序号，都不是时为 -1。</returns>
    public static int IndexOf(PerformanceOverlayItems items) => Array.IndexOf(All, items);

}


/// <summary>面板贴着游戏画面的哪个位置，顺序与设置页的选项一致。</summary>
public enum PerformanceOverlayPosition
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    BottomLeft = 3,
    BottomCenter = 4,
    BottomRight = 5,
}

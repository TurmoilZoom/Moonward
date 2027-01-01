using System;
using System.Collections.Generic;

namespace Starward.Features.PerformanceOverlay;

/// <summary>设置页预览样式用的数值，固定不变，不同样式之间才好比较。把面板预览在窗口上时，读不到的帧率也用它。</summary>
internal static class PerformanceOverlaySample
{

    /// <summary>一份像在玩游戏的数值。温度偏高，看得到偏高时的颜色。</summary>
    public static PerformanceSnapshot Snapshot { get; } = new()
    {
        FrameRate = 117,
        FrameRateLow = 84,
        GpuUsage = 86,
        GpuTemperature = 81,
        GpuTemperatureLevel = PerformanceOverlayLevel.Warning,
        GpuFanSpeed = 1840,
        GpuFanSpeedMax = 3600,
        GpuClock = 2610,
        GpuPower = 74,
        GpuPowerWatts = 133,
        GpuPowerLimitWatts = 180,
        GpuMemoryUsed = 7_945_689_497,
        GpuMemoryTotal = 17_179_869_184,
        CpuUsage = 34,
        CpuCoreUsage = 72,
        CpuClock = 4680,
        CpuPower = 65,
        MemoryUsed = 19_542_101_197,
        MemoryTotal = 34_359_738_368,
    };


    /// <summary>某一项最近一分钟的数值，最后一个与 <see cref="Snapshot"/> 相同。</summary>
    /// <param name="entry">要显示的项目。</param>
    public static List<double> GetHistory(PerformanceOverlayEntry entry)
    {
        var values = new List<double>(PerformanceOverlayPanel.HistoryLength);
        double phase = (int)entry.Item % 7;
        for (int i = PerformanceOverlayPanel.HistoryLength - 1; i >= 0; i--)
        {
            double wave = Math.Sin(i * 0.33 + phase) - Math.Sin(phase) + 0.6 * (Math.Sin(i * 0.9 + phase) - Math.Sin(phase));
            values.Add(Math.Max(0, entry.Number * (1 + wave * 0.12)));
        }
        return values;
    }

}

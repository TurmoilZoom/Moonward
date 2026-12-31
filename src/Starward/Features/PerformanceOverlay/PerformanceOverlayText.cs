using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Starward.Features.PerformanceOverlay;

/// <summary>面板上的一项。</summary>
/// <param name="Item">项目。</param>
/// <param name="Value">要显示的数值，带单位。</param>
/// <param name="Template">该项最宽时的样子，用来预留宽度，免得数值位数变化时整个面板跟着抖动。</param>
/// <param name="Number">数值本身，画进度条和曲线用。</param>
/// <param name="Maximum">数值的上限，频率、CPU 功耗这些说不出上限的为 null。</param>
/// <param name="Level">数值是否需要引起注意，决定文字颜色。</param>
/// <param name="Throttle">写在数值后面的降频原因，只有显卡频率有。</param>
internal readonly record struct PerformanceOverlayEntry(PerformanceOverlayItems Item, string Value, string Template, double Number, double? Maximum, PerformanceOverlayLevel Level = PerformanceOverlayLevel.Normal, GpuThrottle Throttle = GpuThrottle.None);


/// <summary>一个逻辑处理器从开机起累计的时间（100 纳秒）。</summary>
/// <param name="Idle">空闲的时间。</param>
/// <param name="Total">总时间，包含空闲。</param>
internal readonly record struct CoreTimes(long Idle, long Total);


/// <summary>数值需要引起注意的程度。</summary>
internal enum PerformanceOverlayLevel
{
    Normal,
    /// <summary>偏高，显示为黄色。</summary>
    Warning,
    /// <summary>已到上限附近，显示为红色。</summary>
    Critical,
}


/// <summary>
/// 把采样结果换算并整理成面板上的文字。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class PerformanceOverlayText
{

    private const double GB = 1L << 30;

    /// <summary>专用显存小于这个值时不显示：核显只划走一小块内存，这个数没有参考意义。</summary>
    private const ulong MinVideoMemory = 512UL << 20;

    /// <summary>距离温度上限还有多少度时变红（°C）。</summary>
    private const double CriticalTemperatureMargin = 2;

    /// <summary>显卡没有给出降频温度时，距离温度上限还有多少度时变黄（°C）。</summary>
    private const double WarningTemperatureMargin = 7;


    /// <summary>
    /// 按显示顺序列出要显示的项目；没有勾选的、本机读不到的都不列出。
    /// </summary>
    /// <param name="snapshot">采样结果。</param>
    /// <param name="items">用户勾选的项目。</param>
    /// <param name="order">全部项目的顺序，为 null 时按默认顺序。</param>
    /// <returns>可能为空。</returns>
    public static List<PerformanceOverlayEntry> GetEntries(PerformanceSnapshot snapshot, PerformanceOverlayItems items, PerformanceOverlayItems[]? order = null)
    {
        var entries = new List<PerformanceOverlayEntry>();
        GpuThrottle throttle = snapshot.GpuThrottle ?? GpuThrottle.None;
        // 功耗限制在满载时很常见，不用颜色提醒
        PerformanceOverlayLevel throttleLevel = throttle is GpuThrottle.Temperature ? PerformanceOverlayLevel.Warning : PerformanceOverlayLevel.Normal;
        // 帧率没有上限可言，不画进度条
        AddNumber(PerformanceOverlayItems.FrameRate, snapshot.FrameRate, "0", "", GetFrameRateTemplate(snapshot.FrameRate), null);
        AddNumber(PerformanceOverlayItems.FrameRateLow, snapshot.FrameRateLow, "0", "", GetFrameRateTemplate(snapshot.FrameRateLow), null);
        AddNumber(PerformanceOverlayItems.GpuUsage, snapshot.GpuUsage, "0", "%", "100", 100);
        // 有的显卡不给温度上限，已经在降频时照样提醒
        AddNumber(PerformanceOverlayItems.GpuTemperature, snapshot.GpuTemperature, "0", " °C", "100", 100, snapshot.GpuTemperatureLevel > throttleLevel ? snapshot.GpuTemperatureLevel : throttleLevel);
        AddNumber(PerformanceOverlayItems.GpuFan, snapshot.GpuFanSpeed, "0", " RPM", "0000", snapshot.GpuFanSpeedMax);
        AddNumber(PerformanceOverlayItems.GpuClock, snapshot.GpuClock, "0", " MHz", "0000", null, throttleLevel, throttle);
        if (snapshot.GpuPowerWatts is not null)
        {
            AddNumber(PerformanceOverlayItems.GpuPower, snapshot.GpuPowerWatts, "0", " W", "000", snapshot.GpuPowerLimitWatts);
        }
        else
        {
            AddNumber(PerformanceOverlayItems.GpuPower, snapshot.GpuPower, "0", "%", "100", 100);
        }
        if (snapshot.GpuMemoryTotal >= MinVideoMemory)
        {
            AddMemory(PerformanceOverlayItems.GpuMemory, snapshot.GpuMemoryUsed, snapshot.GpuMemoryTotal);
        }
        AddNumber(PerformanceOverlayItems.CpuUsage, snapshot.CpuUsage, "0", "%", "100", 100);
        AddNumber(PerformanceOverlayItems.CpuCoreUsage, snapshot.CpuCoreUsage, "0", "%", "100", 100);
        AddNumber(PerformanceOverlayItems.CpuClock, snapshot.CpuClock / 1000, "0.00", " GHz", "0.00", null);
        AddNumber(PerformanceOverlayItems.CpuPower, snapshot.CpuPower, "0", " W", "000", null);
        AddMemory(PerformanceOverlayItems.Memory, snapshot.MemoryUsed, snapshot.MemoryTotal);
        return order is null ? entries : [.. entries.OrderBy(x => Array.IndexOf(order, x.Item))];

        void AddNumber(PerformanceOverlayItems item, double? value, string format, string unit, string template, double? maximum, PerformanceOverlayLevel level = PerformanceOverlayLevel.Normal, GpuThrottle throttle = GpuThrottle.None)
        {
            if (items.HasFlag(item) && value is double number && double.IsFinite(number))
            {
                entries.Add(new PerformanceOverlayEntry(item, number.ToString(format, CultureInfo.InvariantCulture) + unit, template + unit, number, maximum, level, throttle));
            }
        }

        void AddMemory(PerformanceOverlayItems item, ulong? used, ulong? total)
        {
            if (items.HasFlag(item) && used is ulong usedBytes && total is ulong totalBytes and > 0)
            {
                string totalText = (totalBytes / GB).ToString("0.0", CultureInfo.InvariantCulture);
                string usedText = (usedBytes / GB).ToString("0.0", CultureInfo.InvariantCulture);
                entries.Add(new PerformanceOverlayEntry(item, $"{usedText} / {totalText} GB", $"{totalText} / {totalText} GB", usedBytes, totalBytes));
            }
        }
    }


    /// <summary>帧率一般不到四位数，只有不限帧的菜单和加载画面例外，平时不多留一位的空。</summary>
    private static string GetFrameRateTemplate(double? value) => value >= 999.5 ? "0000" : "000";


    /// <summary>
    /// 把一段历史数值换算成曲线的高度。
    /// </summary>
    /// <param name="values">从旧到新的数值。</param>
    /// <param name="maximum">数值的上限；没有上限的按这段时间里的最大值算，留出一成空隙，免得一直顶着上边。</param>
    /// <returns>各点的高度，0～1。</returns>
    public static double[] GetGraphHeights(IReadOnlyCollection<double> values, double? maximum)
    {
        double top = maximum ?? values.DefaultIfEmpty().Max() * 1.1;
        return [.. values.Select(x => top > 0 ? Math.Clamp(x / top, 0, 1) : 0)];
    }


    /// <summary>
    /// 由累计忙碌时间算占用率。
    /// </summary>
    /// <param name="previous">上一次的累计忙碌时间（100 纳秒）。</param>
    /// <param name="current">这一次的累计忙碌时间（100 纳秒）。</param>
    /// <param name="elapsed">两次之间经过的时间。</param>
    /// <returns>0～100；计数器被重置（驱动重启）时为 0。</returns>
    public static double GetUsage(long previous, long current, TimeSpan elapsed)
    {
        return elapsed.Ticks <= 0 || current <= previous ? 0 : Math.Min(100, (current - previous) * 100.0 / elapsed.Ticks);
    }


    /// <summary>
    /// 显卡温度是否接近上限。
    /// </summary>
    /// <param name="temperature">当前温度（°C）。</param>
    /// <param name="warning">显卡开始因温度降频的温度（°C），多数显卡不提供。</param>
    /// <param name="max">显卡的温度上限（°C）。</param>
    /// <returns>各显卡的上限差别很大，读不到时不猜，一律为 <see cref="PerformanceOverlayLevel.Normal"/>。</returns>
    public static PerformanceOverlayLevel GetTemperatureLevel(double? temperature, double? warning, double? max)
    {
        if (temperature is not double value || max is not double limit)
        {
            return PerformanceOverlayLevel.Normal;
        }
        if (value >= limit - CriticalTemperatureMargin)
        {
            return PerformanceOverlayLevel.Critical;
        }
        return value >= (warning ?? limit - WarningTemperatureMargin) ? PerformanceOverlayLevel.Warning : PerformanceOverlayLevel.Normal;
    }


    /// <summary>
    /// 处理器的总占用，和最忙的那个逻辑处理器的占用。
    /// </summary>
    /// <param name="previous">上一次各逻辑处理器的累计时间。</param>
    /// <param name="current">这一次的。</param>
    /// <returns>0～100；没有上一次的数据，或处理器数量变了时都为 null。</returns>
    public static (double? Total, double? Busiest) GetCpuUsage(ReadOnlySpan<CoreTimes> previous, ReadOnlySpan<CoreTimes> current)
    {
        if (previous.Length != current.Length)
        {
            return default;
        }
        long allBusy = 0;
        long allTotal = 0;
        double busiest = 0;
        for (int i = 0; i < current.Length; i++)
        {
            long total = current[i].Total - previous[i].Total;
            if (total > 0)
            {
                long busy = total - Math.Clamp(current[i].Idle - previous[i].Idle, 0, total);
                allBusy += busy;
                allTotal += total;
                busiest = Math.Max(busiest, busy * 100.0 / total);
            }
        }
        // 不能写成一个条件表达式：那样 default 是 (0, 0)，不是两个 null
        if (allTotal == 0)
        {
            return default;
        }
        return (allBusy * 100.0 / allTotal, busiest);
    }


    /// <summary>
    /// 最快的核心的实际频率：基准频率乘以当前性能百分比，睿频时超过 100%。
    /// 不取平均值：大小核处理器的小核，系统固定报基准频率，会把平均值拉低（全部核心满载时大核 4.50 GHz，平均却是 4.29）。
    /// </summary>
    /// <param name="baseMegahertz">各逻辑处理器与基准频率（MHz），可以混有 <c>_Total</c> 汇总项。</param>
    /// <param name="performance">各逻辑处理器与性能百分比。</param>
    /// <returns>MHz，读不到时为 null。</returns>
    public static double? GetCpuClock(IEnumerable<(string Name, double Value)> baseMegahertz, IEnumerable<(string Name, double Value)> performance)
    {
        var clocks = new Dictionary<string, double>();
        foreach ((string name, double value) in baseMegahertz)
        {
            if (!IsTotal(name))
            {
                clocks[name] = value;
            }
        }
        double max = 0;
        foreach ((string name, double value) in performance)
        {
            if (clocks.TryGetValue(name, out double clock))
            {
                max = Math.Max(max, clock * value / 100);
            }
        }
        return max > 0 ? max : null;
    }


    /// <summary>是不是汇总项：<c>_Total</c> 或每个处理器组的 <c>0,_Total</c>。</summary>
    private static bool IsTotal(string name) => name.EndsWith("_Total", StringComparison.OrdinalIgnoreCase);


    /// <summary>
    /// 从 <c>Energy Meter</c> 的各计量通道里取处理器封装功耗，多路处理器相加。
    /// 只取 PKG：PP0（核心）、PP1（核显）已经包含在里面，_Total 不可靠。
    /// </summary>
    /// <param name="channels">通道名（如 <c>RAPL_Package0_PKG</c>）与功耗（毫瓦）。</param>
    /// <returns>瓦；没有封装通道或读数为 0 时为 null。</returns>
    public static double? GetPackagePower(IEnumerable<(string Name, double Milliwatts)> channels)
    {
        double sum = 0;
        foreach ((string name, double milliwatts) in channels)
        {
            if (name.StartsWith("RAPL_Package", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase))
            {
                sum += milliwatts;
            }
        }
        return sum > 0 ? sum / 1000 : null;
    }


    /// <summary>
    /// 性能计数器里一块显卡的实例名前缀。
    /// </summary>
    /// <param name="luid">显卡的 LUID。</param>
    /// <returns>例如 <c>luid_0x00000000_0x0000BA8B_</c>，比较时不区分大小写。</returns>
    public static string GetAdapterInstancePrefix(long luid)
    {
        return $"luid_0x{(uint)(luid >> 32):X8}_0x{(uint)luid:X8}_";
    }

}

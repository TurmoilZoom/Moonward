using Starward.Features.PerformanceOverlay;
using System;

namespace Starward.Features.PlayTime;

/// <summary>
/// 一次游戏期间的硬件数据，边采样边累计，随时可以存下来、以后再接着累计。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>以 JSON 存进 PlayTimeHardware 表，属性改名后旧记录会读不出来。</remarks>
internal sealed class PlayTimeHardware
{

    private const double JoulesPerKilowattHour = 3_600_000;


    /// <summary>显卡温度（°C）。</summary>
    public HardwareMetric GpuTemperature { get; set; } = new();

    /// <summary>显卡因温度过高而降频的时间占比（%），看平均值；早期的记录没有这一项。</summary>
    public HardwareMetric GpuThermalThrottling { get; set; } = new();

    /// <summary>显卡占用（%）。</summary>
    public HardwareMetric GpuUsage { get; set; } = new();

    /// <summary>显卡功耗（W）。</summary>
    public HardwareMetric GpuPower { get; set; } = new();

    /// <summary>处理器占用（%）。</summary>
    public HardwareMetric CpuUsage { get; set; } = new();

    /// <summary>处理器功耗（W）。</summary>
    public HardwareMetric CpuPower { get; set; } = new();

    /// <summary>显卡与处理器的功耗之和（W），只累计两者都读得到的时候。</summary>
    public HardwareMetric TotalPower { get; set; } = new();


    /// <summary>
    /// 计入一次采样。
    /// </summary>
    /// <param name="snapshot">采样结果，按它的 <see cref="PerformanceSnapshot.Seconds"/> 加权。</param>
    public void Add(PerformanceSnapshot snapshot)
    {
        GpuTemperature.Add(snapshot.GpuTemperature, snapshot.Seconds);
        GpuThermalThrottling.Add(snapshot.GpuThrottle is GpuThrottle throttle ? (throttle is GpuThrottle.Temperature ? 100 : 0) : null, snapshot.Seconds);
        GpuUsage.Add(snapshot.GpuUsage, snapshot.Seconds);
        GpuPower.Add(snapshot.GpuPowerWatts, snapshot.Seconds);
        CpuUsage.Add(snapshot.CpuUsage, snapshot.Seconds);
        CpuPower.Add(snapshot.CpuPower, snapshot.Seconds);
        // 核显的功耗已经算在处理器里，再加一遍就重复了
        TotalPower.Add(snapshot.IsGpuPowerInCpuPower ? snapshot.CpuPower : snapshot.CpuPower + snapshot.GpuPowerWatts, snapshot.Seconds);
    }


    /// <summary>有没有记到任何数据，虚拟机等环境里可能一项都读不到。</summary>
    public bool HasData()
    {
        return GpuTemperature.HasValue() || GpuUsage.HasValue() || GpuPower.HasValue() || CpuUsage.HasValue() || CpuPower.HasValue();
    }


    /// <summary>显卡和处理器大约耗了多少电。</summary>
    /// <returns>千瓦时；读不到其中任何一个的功耗时为 null。</returns>
    public double? GetEnergy()
    {
        return TotalPower.HasValue() ? TotalPower.Average * TotalPower.Seconds / JoulesPerKilowattHour : null;
    }

}


/// <summary>一项数据在一段时间内的平均值和最高值。</summary>
internal sealed class HardwareMetric
{

    /// <summary>按时间加权的平均值。</summary>
    public double Average { get; set; }

    /// <summary>采到的最高值。</summary>
    public double Maximum { get; set; }

    /// <summary>有读数的时间（秒），为 0 表示一直读不到。</summary>
    public double Seconds { get; set; }


    /// <summary>
    /// 计入一个读数。
    /// </summary>
    /// <param name="value">读数，读不到时为 null，此时不影响平均值。</param>
    /// <param name="seconds">这个读数代表多长时间。</param>
    public void Add(double? value, double seconds)
    {
        if (value is not double number || !double.IsFinite(number) || !(seconds > 0))
        {
            return;
        }
        Maximum = HasValue() ? Math.Max(Maximum, number) : number;
        Seconds += seconds;
        Average += (number - Average) * seconds / Seconds;
    }


    /// <summary>有没有读到过。</summary>
    public bool HasValue()
    {
        return Seconds > 0;
    }

}

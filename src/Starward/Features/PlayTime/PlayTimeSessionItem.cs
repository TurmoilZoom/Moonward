using System;
using System.Globalization;

namespace Starward.Features.PlayTime;

/// <summary>
/// 「每次游戏」列表里的一行，都是排好的文字。只做纯计算，单元测试直接链接本文件。
/// </summary>
public sealed class PlayTimeSessionItem
{

    /// <summary>读不到的项目显示的文字。</summary>
    private const string Missing = "-";


    /// <param name="startTime">开始时间。</param>
    /// <param name="duration">时长。</param>
    /// <param name="hardware">硬件数据；这次游戏没有记录时为 null，各项留空。</param>
    internal PlayTimeSessionItem(string startTime, string duration, PlayTimeHardware? hardware)
    {
        StartTime = startTime;
        Duration = duration;
        if (hardware is not null)
        {
            GpuTemperature = GetText(hardware.GpuTemperature, " °C");
            GpuThermalThrottling = hardware.GpuThermalThrottling.HasValue() ? GetShareText(hardware.GpuThermalThrottling.Average) : Missing;
            GpuUsage = GetText(hardware.GpuUsage, "%");
            GpuPower = GetText(hardware.GpuPower, " W");
            CpuUsage = GetText(hardware.CpuUsage, "%");
            CpuPower = GetText(hardware.CpuPower, " W");
            Energy = hardware.GetEnergy() is double energy ? GetEnergyText(energy) : Missing;
        }
    }


    public string StartTime { get; }

    public string Duration { get; }

    public string GpuTemperature { get; } = "";

    public string GpuThermalThrottling { get; } = "";

    public string GpuUsage { get; } = "";

    public string GpuPower { get; } = "";

    public string CpuUsage { get; } = "";

    public string CpuPower { get; } = "";

    public string Energy { get; } = "";


    /// <summary>耗电的文字，不足 0.01 千瓦时也不写成 0。</summary>
    /// <param name="energy">千瓦时。</param>
    public static string GetEnergyText(double energy)
    {
        return energy < 0.01 ? "< 0.01 kWh" : energy.ToString("0.00", CultureInfo.InvariantCulture) + " kWh";
    }


    /// <summary>时间占比的文字，发生过但不足 1% 时不写成 0。</summary>
    /// <param name="percentage">0～100。</param>
    public static string GetShareText(double percentage)
    {
        return percentage is > 0 and < 1 ? "< 1%" : percentage.ToString("0", CultureInfo.InvariantCulture) + "%";
    }


    /// <summary>平均值和最高值。</summary>
    private static string GetText(HardwareMetric metric, string unit)
    {
        return metric.HasValue() ? string.Create(CultureInfo.InvariantCulture, $"{metric.Average:0} / {metric.Maximum:0}{unit}") : Missing;
    }

}

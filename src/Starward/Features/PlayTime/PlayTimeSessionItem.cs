using System.ComponentModel;
using System.Globalization;

namespace Starward.Features.PlayTime;

/// <summary>
/// 「每次游戏」列表里的一行，都是排好的文字。只做纯计算，单元测试直接链接本文件。
/// </summary>
public sealed class PlayTimeSessionItem : INotifyPropertyChanged
{

    /// <summary>读不到的项目显示的文字。</summary>
    private const string Missing = "-";


    /// <param name="launchTime">这次启动的开始时间，Unix 毫秒时间戳，用来辨认是不是同一次。</param>
    /// <param name="startTime">开始时间的文字。</param>
    internal PlayTimeSessionItem(long launchTime, string startTime)
    {
        LaunchTime = launchTime;
        StartTime = startTime;
    }


    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;


    /// <summary>这次启动的开始时间，Unix 毫秒时间戳。</summary>
    public long LaunchTime { get; }

    public string StartTime { get; }

    public string Duration { get; private set; } = "";

    public string GpuTemperature { get; private set; } = "";

    public string GpuThermalThrottling { get; private set; } = "";

    public string GpuUsage { get; private set; } = "";

    public string GpuPower { get; private set; } = "";

    public string CpuUsage { get; private set; } = "";

    public string CpuPower { get; private set; } = "";

    public string Energy { get; private set; } = "";

    /// <summary>正在记录时显示在这一行下面的文字，已经结束的为空。</summary>
    public string Status { get; private set; } = "";

    /// <summary>是否正在记录。</summary>
    public bool HasStatus => Status.Length > 0;


    /// <summary>
    /// 更新这一行。正在记录的那次隔一会儿更新一次，直接改内容，列表的滚动位置不变。
    /// </summary>
    /// <param name="duration">时长。</param>
    /// <param name="hardware">硬件数据；这次游戏没有记录时为 null，各项留空。</param>
    /// <param name="status">正在记录时的说明，已经结束的传空字符串。</param>
    internal void Update(string duration, PlayTimeHardware? hardware, string status)
    {
        Duration = duration;
        Status = status;
        GpuTemperature = hardware is null ? "" : GetText(hardware.GpuTemperature, " °C");
        GpuThermalThrottling = hardware is null ? "" : hardware.GpuThermalThrottling.HasValue() ? GetShareText(hardware.GpuThermalThrottling.Average) : Missing;
        GpuUsage = hardware is null ? "" : GetText(hardware.GpuUsage, "%");
        GpuPower = hardware is null ? "" : GetText(hardware.GpuPower, " W");
        CpuUsage = hardware is null ? "" : GetText(hardware.CpuUsage, "%");
        CpuPower = hardware is null ? "" : GetText(hardware.CpuPower, " W");
        Energy = hardware is null ? "" : hardware.GetEnergy() is double energy ? GetEnergyText(energy) : Missing;
        // 名称留空表示全部属性都变了
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }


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

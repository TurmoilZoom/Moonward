namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 一次采样的结果，读不到的项目为 null。
/// </summary>
internal sealed record PerformanceSnapshot
{

    /// <summary>与上一次采样隔了多久（秒），占用、功耗等是这段时间的平均值。</summary>
    public double Seconds { get; init; }

    /// <summary>游戏的帧率，画面停住时为 0；没有游戏、没有授权时为 null。</summary>
    public double? FrameRate { get; init; }

    /// <summary>1% Low：最近一段时间里最慢的 1% 的帧的平均帧率。</summary>
    public double? FrameRateLow { get; init; }

    /// <summary>显卡占用（%），取最忙的引擎，与任务管理器一致。</summary>
    public double? GpuUsage { get; init; }

    /// <summary>显卡温度（°C）。</summary>
    public double? GpuTemperature { get; init; }

    /// <summary>温度是否接近显卡的上限；读不到上限时为 <see cref="PerformanceOverlayLevel.Normal"/>。</summary>
    public PerformanceOverlayLevel GpuTemperatureLevel { get; init; }

    /// <summary>显卡风扇的转速（转每分），停转时为 0；笔记本的风扇一般不归显卡管，为 null。</summary>
    public double? GpuFanSpeed { get; init; }

    /// <summary>显卡风扇的最高转速（转每分），画进度条和曲线用。</summary>
    public double? GpuFanSpeedMax { get; init; }

    /// <summary>显卡核心频率（MHz）。</summary>
    public double? GpuClock { get; init; }

    /// <summary>采样那一瞬间的降频原因，显示前要用 <see cref="GpuThrottleFilter"/> 稳定下来。</summary>
    public GpuThrottle? GpuThrottle { get; init; }

    /// <summary>显卡功耗占功耗上限的百分比，系统接口只提供这个。</summary>
    public double? GpuPower { get; init; }

    /// <summary>显卡功耗（W），取自驱动自带的库，读不到时为 null；有它时不显示百分比。</summary>
    public double? GpuPowerWatts { get; init; }

    /// <summary>显卡的功耗上限（W），画进度条和曲线用，目前只有 NVIDIA 显卡有。</summary>
    public double? GpuPowerLimitWatts { get; init; }

    /// <summary>是不是核显；核显的功耗已经算在 <see cref="CpuPower"/> 里，两者不能相加。</summary>
    public bool IsGpuPowerInCpuPower { get; init; }

    /// <summary>已用专用显存（字节）。</summary>
    public ulong? GpuMemoryUsed { get; init; }

    /// <summary>专用显存总量（字节）。</summary>
    public ulong? GpuMemoryTotal { get; init; }

    /// <summary>处理器占用（%）。</summary>
    public double? CpuUsage { get; init; }

    /// <summary>最忙的那个逻辑处理器的占用（%）。游戏的主线程占满一个核心时，总占用仍然很低。</summary>
    public double? CpuCoreUsage { get; init; }

    /// <summary>最快的核心的实际频率（MHz）。</summary>
    public double? CpuClock { get; init; }

    /// <summary>处理器封装功耗（W）。</summary>
    public double? CpuPower { get; init; }

    /// <summary>已用内存（字节）。</summary>
    public ulong? MemoryUsed { get; init; }

    /// <summary>内存总量（字节）。</summary>
    public ulong? MemoryTotal { get; init; }

}

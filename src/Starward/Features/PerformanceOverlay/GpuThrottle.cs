using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.PerformanceOverlay;

/// <summary>显卡为什么降低了核心频率，后面的比前面的更需要注意。</summary>
internal enum GpuThrottle
{
    /// <summary>没有受到限制，或只是负载低、不需要跑高频。</summary>
    None,
    /// <summary>到了功耗或供电电流的上限，满载时很常见，不代表有问题。</summary>
    Power,
    /// <summary>温度过高。</summary>
    Temperature,
}


/// <summary>
/// 从各家驱动给出的数据里得出降频原因。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class GpuThrottleCalculator
{

    // nvml.h 的 nvmlClocksEventReasons*。
    // 不看笼统的 HwSlowdown（0x8）：切换频率时也会出现，真的过热或供电不足时另有下面两项
    private const ulong NvidiaSwPowerCap = 0x4;

    private const ulong NvidiaSwThermalSlowdown = 0x20;

    private const ulong NvidiaHwThermalSlowdown = 0x40;

    private const ulong NvidiaHwPowerBrakeSlowdown = 0x80;

    /// <summary>AMD 传感器序号：降频原因，各位的含义见 adl_defines.h 的 ADL_THROTTLE_NOTIFICATION。</summary>
    private const int AmdThrottlerStatus = 35;

    private const int AmdThrottlePower = 1 << 0;

    private const int AmdThrottleThermal = 1 << 1;

    private const int AmdThrottleCurrent = 1 << 2;


    /// <summary>NVIDIA 驱动的降频原因。</summary>
    /// <param name="reasons">各原因按位组合。</param>
    public static GpuThrottle FromNvidia(ulong reasons)
    {
        return Get((reasons & (NvidiaSwThermalSlowdown | NvidiaHwThermalSlowdown)) != 0, (reasons & (NvidiaSwPowerCap | NvidiaHwPowerBrakeSlowdown)) != 0);
    }


    /// <summary>从 AMD 驱动的传感器里取降频原因。</summary>
    /// <param name="sensors">各传感器依次是「是否支持」和数值。</param>
    /// <returns>这块显卡不提供时为 null。</returns>
    public static GpuThrottle? FromAmd(ReadOnlySpan<(int Supported, int Value)> sensors)
    {
        return AmdThrottlerStatus < sensors.Length && sensors[AmdThrottlerStatus] is { Supported: not 0, Value: int status }
            ? Get((status & AmdThrottleThermal) != 0, (status & (AmdThrottlePower | AmdThrottleCurrent)) != 0)
            : null;
    }


    /// <summary>由是否受到各种限制得出降频原因，同时受到几种限制时取更需要注意的。</summary>
    /// <param name="isTemperatureLimited">温度过高。</param>
    /// <param name="isPowerLimited">到了功耗或供电电流的上限。</param>
    public static GpuThrottle Get(bool isTemperatureLimited, bool isPowerLimited)
    {
        return isTemperatureLimited ? GpuThrottle.Temperature : isPowerLimited ? GpuThrottle.Power : GpuThrottle.None;
    }

}


/// <summary>
/// 让面板上的降频原因稳定下来。驱动给的是一瞬间的状态，没有满载时也会偶尔闪过一次功耗限制，直接显示会一闪一闪。
/// </summary>
internal sealed class GpuThrottleFilter
{

    /// <summary>看最近多少次采样。</summary>
    private const int Length = 5;

    /// <summary>其中至少有这么多次受到限制时才显示。</summary>
    private const int ShowCount = 3;

    /// <summary>显示之后，减少到这么多次才取消。</summary>
    private const int HideCount = 1;

    private readonly Queue<GpuThrottle> _recent = [];

    private bool _isThrottled;

    private bool _isHot;


    /// <summary>计入一次采样。</summary>
    /// <param name="throttle">这一瞬间的降频原因；读不到时为 null，之后重新开始计。</param>
    /// <returns>要显示的降频原因，读不到时为 null。</returns>
    public GpuThrottle? Add(GpuThrottle? throttle)
    {
        if (throttle is not GpuThrottle value)
        {
            Reset();
            return null;
        }
        _recent.Enqueue(value);
        if (_recent.Count > Length)
        {
            _recent.Dequeue();
        }
        _isThrottled = Update(_isThrottled, _recent.Count(x => x is not GpuThrottle.None));
        _isHot = Update(_isHot, _recent.Count(x => x is GpuThrottle.Temperature));
        return GpuThrottleCalculator.Get(_isHot, _isThrottled);

        static bool Update(bool isShown, int count) => count >= ShowCount || isShown && count > HideCount;
    }


    /// <summary>中断过采样后重新开始计。</summary>
    public void Reset()
    {
        _recent.Clear();
        _isThrottled = false;
        _isHot = false;
    }

}

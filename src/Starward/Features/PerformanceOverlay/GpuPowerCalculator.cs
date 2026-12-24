using System;
using System.Collections.Generic;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 从各家驱动给出的数据里得出显卡功耗。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class GpuPowerCalculator
{

    /// <summary>没有哪块显卡能到这个功耗（瓦），超过说明计数器被重置或读数有误。</summary>
    private const double MaxWatts = 2000;

    /// <summary>AMD 传感器序号：芯片功耗，核显上包含处理器。</summary>
    private const int AmdAsicPower = 23;

    /// <summary>AMD 传感器序号：图形核心功耗。</summary>
    private const int AmdGraphicsPower = 30;

    /// <summary>AMD 传感器序号：整张显卡的功耗，较新的显卡才有。</summary>
    private const int AmdBoardPower = 73;


    /// <summary>
    /// 从 AMD 驱动的传感器里选出显卡功耗。
    /// </summary>
    /// <param name="sensors">各传感器依次是「是否支持」和数值（瓦）。</param>
    /// <param name="isIntegrated">是否核显。</param>
    /// <returns>没有合适的传感器时为 null。</returns>
    public static double? GetAmdPower(ReadOnlySpan<(int Supported, int Value)> sensors, bool isIntegrated)
    {
        // 核显的芯片功耗是整个处理器的，当成显卡功耗会高出许多
        return isIntegrated ? GetSensor(sensors, AmdGraphicsPower) : GetSensor(sensors, AmdBoardPower) ?? GetSensor(sensors, AmdAsicPower);

        static double? GetSensor(ReadOnlySpan<(int Supported, int Value)> sensors, int index)
        {
            return index < sensors.Length && sensors[index] is { Supported: not 0, Value: >= 0 and < (int)MaxWatts } sensor ? sensor.Value : null;
        }
    }


    /// <summary>
    /// 由累计能量算平均功耗。
    /// </summary>
    /// <param name="previous">上一次的累计能量（焦耳）。</param>
    /// <param name="current">这一次的累计能量（焦耳）。</param>
    /// <param name="seconds">两次之间经过的时间（秒）。</param>
    /// <returns>瓦；没有能量数据、没有变化或计数器被重置时为 null。</returns>
    public static double? GetAveragePower(double? previous, double? current, double seconds)
    {
        return seconds > 0 && (current - previous) / seconds is double watts and > 0 and < MaxWatts ? watts : null;
    }


    /// <summary>
    /// 从 <c>Energy Meter</c> 的各计量通道里取 Intel 核显的功耗。
    /// </summary>
    /// <param name="channels">通道名（如 <c>RAPL_Package0_PP1</c>）与功耗（毫瓦）。</param>
    /// <returns>瓦；没有核显通道时为 null。没有核显的处理器也可能有这个通道，读数一直是 0。</returns>
    public static double? GetIntelIntegratedPower(IEnumerable<(string Name, double Milliwatts)> channels)
    {
        double? sum = null;
        foreach ((string name, double milliwatts) in channels)
        {
            if (name.StartsWith("RAPL_Package", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_PP1", StringComparison.OrdinalIgnoreCase))
            {
                sum = (sum ?? 0) + milliwatts / 1000;
            }
        }
        return sum;
    }


    /// <summary>
    /// 电脑上的几块 Intel 显卡，驱动的控制库是否新旧混用。
    /// Intel 的 PresentMon 遇到这种组合时不初始化控制库，这里采用相同的界线。
    /// </summary>
    /// <param name="versions">各显卡的控制库的文件版本。</param>
    public static bool IsIntelControlLibraryMixed(IEnumerable<Version> versions)
    {
        bool hasOld = false, hasNew = false;
        foreach (Version version in versions)
        {
            hasOld |= version < new Version(1, 2, 269, 269);
            hasNew |= version >= new Version(1, 3);
        }
        return hasOld && hasNew;
    }

}

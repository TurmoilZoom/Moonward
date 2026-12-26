using System;
using System.Diagnostics;
using System.Threading;
using Vanara.PInvoke;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 采集一次全部硬件指标。首次调用要加载性能计数器，会等一会儿，须在后台线程调用。
/// </summary>
/// <param name="maxInterval">与上一次采样隔得比这更久时不给结果（毫秒）：算出来的是整段空档的平均值，不能当作当前值。</param>
internal sealed class PerformanceSampler(int maxInterval = 2500) : IDisposable
{

    private readonly Lock _lock = new();

    private GpuPerformanceReader? _gpu;

    private SystemPerformanceReader? _system;

    private FrameRateReader? _frameRate;

    private long _lastSampleTime;

    private bool _disposed;


    /// <summary>
    /// 采样。占用、频率等按与上一次采样之间的平均值计算。
    /// </summary>
    /// <param name="gamePid">要读取帧率的游戏的进程号，为 0 时不读取帧率。</param>
    /// <returns>刚开始采样或中断过，还没有可用的值时为 null，过一会儿再调用即可。</returns>
    public PerformanceSnapshot? Sample(int gamePid = 0)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return null;
            }
            _gpu ??= new GpuPerformanceReader();
            _system ??= new SystemPerformanceReader();
            GpuReading gpu = _gpu.Read();
            _system.Collect();
            (double? Average, double? Low) frameRate = default;
            if (gamePid != 0 || _frameRate is not null)
            {
                frameRate = (_frameRate ??= new FrameRateReader()).Read(gamePid);
            }
            // 不能用 Environment.TickCount64：.NET 11 起它不计入电脑睡眠的时间，睡眠前后两次采样会被当成连续的
            long now = Stopwatch.GetTimestamp();
            double interval = Stopwatch.GetElapsedTime(_lastSampleTime, now).TotalMilliseconds;
            bool isBaseline = _lastSampleTime == 0 || interval > maxInterval;
            _lastSampleTime = now;
            if (isBaseline)
            {
                _frameRate?.Reset();
                return null;
            }
            var memory = Kernel32.MEMORYSTATUSEX.Default;
            bool hasMemory = Kernel32.GlobalMemoryStatusEx(ref memory);
            return new PerformanceSnapshot
            {
                Seconds = interval / 1000.0,
                FrameRate = frameRate.Average,
                FrameRateLow = frameRate.Low,
                GpuUsage = gpu.Usage,
                GpuTemperature = gpu.Temperature,
                GpuTemperatureLevel = PerformanceOverlayText.GetTemperatureLevel(gpu.Temperature, gpu.TemperatureWarning, gpu.TemperatureMax),
                GpuFanSpeed = gpu.FanSpeed,
                GpuFanSpeedMax = gpu.FanSpeedMax,
                GpuClock = gpu.Clock,
                GpuThrottle = gpu.Throttle,
                GpuPower = gpu.Power,
                GpuPowerWatts = gpu.IsIntelIntegrated ? _system.IntelIntegratedGpuPower : gpu.PowerWatts,
                GpuPowerLimitWatts = gpu.PowerLimitWatts,
                IsGpuPowerInCpuPower = gpu.IsPowerInCpuPower,
                GpuMemoryUsed = gpu.Luid is long luid ? _system.GetGpuMemoryUsed(luid) : null,
                GpuMemoryTotal = gpu.DedicatedMemory,
                CpuUsage = _system.CpuUsage,
                CpuCoreUsage = _system.CpuCoreUsage,
                CpuClock = _system.CpuClock,
                CpuPower = _system.CpuPower,
                MemoryUsed = hasMemory ? memory.ullTotalPhys - memory.ullAvailPhys : null,
                MemoryTotal = hasMemory ? memory.ullTotalPhys : null,
            };
        }
    }


    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _gpu?.Dispose();
            _system?.Dispose();
            _frameRate?.Dispose();
            _gpu = null;
            _system = null;
            _frameRate = null;
        }
    }

}

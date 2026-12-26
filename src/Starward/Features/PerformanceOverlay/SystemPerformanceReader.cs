using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 读取处理器占用、频率、功耗和各显卡的显存用量，不需要管理员权限。
/// 占用按系统统计的各核心时间计算，其余来自性能计数器。
/// </summary>
/// <remarks>
/// 不是线程安全的，由 <see cref="PerformanceSampler"/> 加锁调用。
/// 占用、频率、功耗都是两次 <see cref="Collect"/> 之间的平均值，第一次之后还读不到。
/// </remarks>
internal sealed partial class SystemPerformanceReader : IDisposable
{

    private readonly ILogger<SystemPerformanceReader> _logger = AppConfig.GetLogger<SystemPerformanceReader>();

    private nint _query;

    private CoreTimes[] _coreTimes = [];

    private readonly nint _coreBaseClock;

    private readonly nint _corePerformance;

    private readonly nint _energyMeter;

    private readonly nint _gpuMemory;

    private bool _hasIntegratedGpuPower;

    /// <summary>采集失败已经写过日志，不再每次都写。</summary>
    private bool _isCollectFailureLogged;


    public SystemPerformanceReader()
    {
        int error = PdhOpenQuery(null, 0, out _query);
        if (error != 0)
        {
            _logger.LogWarning("Open performance counter query failed: 0x{error:X8}", error);
            _query = 0;
            return;
        }
        _coreBaseClock = AddCounter(@"\Processor Information(*)\Processor Frequency");
        _corePerformance = AddCounter(@"\Processor Information(*)\% Processor Performance");
        // 处理器和系统不支持时没有这个计数器，或者只有计数器、没有通道
        _energyMeter = AddCounter(@"\Energy Meter(*)\Power");
        _gpuMemory = AddCounter(@"\GPU Adapter Memory(*)\Dedicated Usage");
    }


    /// <summary>添加计数器。用英文名，系统显示语言不同时也能找到。</summary>
    /// <returns>计数器句柄，本机没有时为 0。</returns>
    private nint AddCounter(string path)
    {
        int error = PdhAddEnglishCounter(_query, path, 0, out nint counter);
        if (error == 0)
        {
            return counter;
        }
        // 可能是本机不支持，也可能是系统的性能计数器损坏了，看错误码区分
        _logger.LogInformation("Performance counter not available: {path} (0x{error:X8})", path, error);
        return 0;
    }


    /// <summary>采集一次，之后各属性返回到这次为止的平均值。</summary>
    public void Collect()
    {
        CoreTimes[] coreTimes = ReadCoreTimes();
        (CpuUsage, CpuCoreUsage) = PerformanceOverlayText.GetCpuUsage(_coreTimes, coreTimes);
        _coreTimes = coreTimes;
        if (_query != 0)
        {
            int error = PdhCollectQueryData(_query);
            if (error != 0 && !_isCollectFailureLogged)
            {
                _isCollectFailureLogged = true;
                _logger.LogWarning("Collect performance counters failed: 0x{error:X8}", error);
            }
        }
    }


    /// <summary>处理器占用（%）。</summary>
    public double? CpuUsage { get; private set; }


    /// <summary>最忙的那个逻辑处理器的占用（%）。</summary>
    public double? CpuCoreUsage { get; private set; }


    /// <summary>最快的核心的实际频率（MHz）。</summary>
    public double? CpuClock => PerformanceOverlayText.GetCpuClock(GetValues(_coreBaseClock), GetValues(_corePerformance));


    /// <summary>处理器封装功耗（W）。</summary>
    public double? CpuPower => PerformanceOverlayText.GetPackagePower(GetValues(_energyMeter));


    /// <summary>Intel 核显的功耗（W），已经包含在 <see cref="CpuPower"/> 里。</summary>
    public double? IntelIntegratedGpuPower
    {
        get
        {
            double? power = GpuPowerCalculator.GetIntelIntegratedPower(GetValues(_energyMeter));
            // 处理器不支持时一直是 0，读到过别的数值才相信 0 是真的空闲
            _hasIntegratedGpuPower |= power > 0;
            return _hasIntegratedGpuPower ? power : null;
        }
    }


    /// <summary>一块显卡已用的专用显存（字节）。</summary>
    /// <param name="luid">显卡的 LUID。</param>
    public ulong? GetGpuMemoryUsed(long luid)
    {
        string prefix = PerformanceOverlayText.GetAdapterInstancePrefix(luid);
        ulong? sum = null;
        foreach ((string name, double value) in GetValues(_gpuMemory))
        {
            // 多芯片显卡每个芯片一个实例（…_phys_0、…_phys_1）
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                sum = (sum ?? 0) + (ulong)Math.Max(0, value);
            }
        }
        return sum;
    }


    public void Dispose()
    {
        if (_query != 0)
        {
            _ = PdhCloseQuery(_query);
            _query = 0;
        }
    }



    #region 核心时间


    /// <summary>
    /// 读取各逻辑处理器累计的空闲时间和总时间。
    /// 不用性能计数器的 % Processor Time：处理器空闲时它的误差有好几个百分点，会出现一个核心满载、总占用却不到一个核心的情况，个别核心还会缺值。
    /// </summary>
    private static unsafe CoreTimes[] ReadCoreTimes()
    {
        var result = new List<CoreTimes>();
        ushort groupCount = GetActiveProcessorGroupCount();
        // 每组最多 64 个逻辑处理器
        var buffer = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[64];
        for (ushort group = 0; group < groupCount; group++)
        {
            fixed (SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION* p = buffer)
            {
                int size = sizeof(SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION);
                if (NtQuerySystemInformationEx(SystemProcessorPerformanceInformation, in group, sizeof(ushort), p, buffer.Length * size, out int length) == 0)
                {
                    foreach (ref readonly SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION core in buffer.AsSpan(0, length / size))
                    {
                        // 内核时间里包含空闲时间
                        result.Add(new CoreTimes(core.IdleTime, core.KernelTime + core.UserTime));
                    }
                }
            }
        }
        return [.. result];
    }


    private const int SystemProcessorPerformanceInformation = 8;


    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION
    {
        public long IdleTime;
        public long KernelTime;
        public long UserTime;
        public long DpcTime;
        public long InterruptTime;
        public uint InterruptCount;
    }


    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQuerySystemInformationEx(int infoClass, in ushort group, int groupSize, void* buffer, int bufferSize, out int length);


    [LibraryImport("kernel32.dll")]
    private static partial ushort GetActiveProcessorGroupCount();


    #endregion



    #region PDH


    // 不加 NOCAP100 时超过 100 的值会被截断，睿频时的性能百分比就是错的
    private const uint PDH_FMT_DOUBLE_NOCAP100 = 0x00000200 | 0x00008000;

    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);


    /// <summary>通配符计数器的各个实例。</summary>
    private static unsafe List<(string Name, double Value)> GetValues(nint counter)
    {
        var result = new List<(string, double)>();
        uint size = 0;
        if (counter == 0 || PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE_NOCAP100, ref size, out _, null) != PDH_MORE_DATA)
        {
            return result;
        }
        // 开头是结构数组，后面跟着各实例名的文本
        byte* buffer = (byte*)NativeMemory.Alloc(size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE_NOCAP100, ref size, out uint count, buffer) == 0)
            {
                foreach (PDH_FMT_COUNTERVALUE_ITEM item in new ReadOnlySpan<PDH_FMT_COUNTERVALUE_ITEM>(buffer, (int)count))
                {
                    if (item.Value.IsValid && Marshal.PtrToStringUni(item.Name) is string name)
                    {
                        result.Add((name, item.Value.Value));
                    }
                }
            }
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
        return result;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE
    {
        public uint Status;
        public double Value;

        // PDH_CSTATUS_VALID_DATA、PDH_CSTATUS_NEW_DATA
        public readonly bool IsValid => Status is 0 or 1;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public nint Name;
        public PDH_FMT_COUNTERVALUE Value;
    }


    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhOpenQuery(string? dataSource, nint userData, out nint query);


    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int PdhAddEnglishCounter(nint query, string path, nint userData, out nint counter);


    [LibraryImport("pdh.dll")]
    private static partial int PdhCollectQueryData(nint query);


    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static unsafe partial int PdhGetFormattedCounterArray(nint counter, uint format, ref uint bufferSize, out uint itemCount, byte* buffer);


    [LibraryImport("pdh.dll")]
    private static partial int PdhCloseQuery(nint query);


    #endregion

}

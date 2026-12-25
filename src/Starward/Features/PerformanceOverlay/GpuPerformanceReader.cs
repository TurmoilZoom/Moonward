using Starward.Features.ComputerInfo;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 读取显卡的占用、温度、风扇转速、频率、功耗和降频原因。
/// 走系统的显卡内核接口（任务管理器用的也是它），不需要管理员权限；
/// 只有功耗的瓦数和降频原因取自各家驱动自带的库，见 <see cref="IGpuPowerReader"/>。
/// </summary>
/// <remarks>不是线程安全的，由 <see cref="PerformanceSampler"/> 加锁调用。</remarks>
internal sealed partial class GpuPerformanceReader : IDisposable
{

    /// <summary>没有可用的显卡（驱动更新、重启）时隔多久再找一次。</summary>
    private const int ReopenDelay = 10_000;

    /// <summary>切换到另一块显卡需要高出的占用（%），避免两块占用接近时来回跳。</summary>
    private const double SwitchThreshold = 5;

    private const uint NvidiaVendorId = 0x10DE;

    private const uint AmdVendorId = 0x1002;

    private const uint IntelVendorId = 0x8086;

    private List<Adapter> _adapters = [];

    private Adapter? _current;

    /// <summary>各厂商的功耗和降频原因读取，用到时才打开；驱动不支持时为 null。</summary>
    private readonly Dictionary<uint, IGpuPowerReader?> _powerReaders = [];

    private long _reopenTime;


    /// <summary>一块打开的显卡。</summary>
    private sealed class Adapter
    {

        public required long Luid { get; init; }

        public required uint Handle { get; init; }

        public required ulong DedicatedMemory { get; init; }

        public required uint VendorId { get; init; }

        /// <summary>第一个 3D 引擎的序号，核心频率取它的。</summary>
        public required uint Node3D { get; init; }

        /// <summary>温度上限（°C），驱动不提供时为 null。</summary>
        public required double? TemperatureMax { get; init; }

        /// <summary>开始因温度降频的温度（°C），驱动不提供时为 null。</summary>
        public required double? TemperatureWarning { get; init; }

        /// <summary>风扇的最高转速，没有风扇或驱动不提供时为 null。</summary>
        public required double? FanSpeedMax { get; init; }

        /// <summary>各引擎上一次的累计忙碌时间。</summary>
        public required long[] RunningTime { get; init; }

        /// <summary>上一次读取的时间戳。</summary>
        public long Timestamp { get; set; }

        /// <summary>最忙的引擎的占用（%）。</summary>
        public double Usage { get; set; }

        /// <summary>3D 引擎近 10 秒的平均占用，用来判断游戏跑在哪块显卡上；还没有读数时为 null。</summary>
        public double? Activity { get; set; }

        /// <summary>是否已经找过 <see cref="PowerSource"/>。</summary>
        public bool IsPowerSourceResolved { get; set; }

        /// <summary>用来读取功耗的瓦数和降频原因，确定都读不到时为 null。</summary>
        public IGpuPowerSource? PowerSource { get; set; }

        /// <summary>读到过瓦数，之后不再显示百分比。</summary>
        public bool UsesWatts { get; set; }

        /// <summary>是不是 Intel 核显，它的功耗由处理器统计。</summary>
        public bool IsIntelIntegrated { get; set; }

    }


    /// <summary>读取一次。占用按两次读取之间的平均值计算，第一次调用的占用没有意义。</summary>
    /// <returns>没有可用的显卡时各项都为 null。</returns>
    public GpuReading Read()
    {
        if (_adapters.Count == 0 && Environment.TickCount64 >= _reopenTime)
        {
            _reopenTime = Environment.TickCount64 + ReopenDelay;
            _adapters = OpenAdapters();
        }
        for (int i = _adapters.Count - 1; i >= 0; i--)
        {
            if (!UpdateUsage(_adapters[i]))
            {
                // 驱动重启或显卡被移除后句柄失效，全部失效时重新打开
                ClosePowerReader(_adapters[i].VendorId);
                Close(_adapters[i]);
                _adapters.RemoveAt(i);
            }
        }
        if (_current is null || !_adapters.Contains(_current))
        {
            _current = null;
        }
        Adapter? busiest = _adapters.MaxBy(x => x.Activity ?? 0);
        if (_current is null || busiest?.Activity > (_current.Activity ?? 0) + SwitchThreshold)
        {
            _current = busiest;
        }
        if (_current is null)
        {
            return default;
        }

        var reading = new GpuReading
        {
            Luid = _current.Luid,
            DedicatedMemory = _current.DedicatedMemory,
            Usage = _current.Usage,
            TemperatureMax = _current.TemperatureMax,
            TemperatureWarning = _current.TemperatureWarning,
            FanSpeedMax = _current.FanSpeedMax,
        };
        var node = new D3DKMT_NODE_PERFDATA { NodeOrdinal = _current.Node3D };
        if (QueryAdapterInfo(_current.Handle, KMTQAITYPE_NODEPERFDATA, ref node) && node.Frequency > 0)
        {
            reading.Clock = node.Frequency / 1e6;
        }
        var adapter = new D3DKMT_ADAPTER_PERFDATA();
        if (QueryAdapterInfo(_current.Handle, KMTQAITYPE_ADAPTERPERFDATA, ref adapter))
        {
            // 不支持的项目驱动填 0
            reading.Temperature = adapter.Temperature > 0 ? adapter.Temperature / 10.0 : null;
            reading.Power = adapter.Power > 0 ? adapter.Power / 10.0 : null;
            // 显卡不热时风扇会停转，读数也是 0，靠有没有最高转速区分；有几个风扇时是第一个的转速
            reading.FanSpeed = adapter.FanRPM > 0 || _current.FanSpeedMax is not null ? adapter.FanRPM : null;
        }
        ReadPowerWatts(_current, ref reading);
        return reading;
    }


    /// <summary>
    /// 读取功耗的瓦数、上限和降频原因。
    /// </summary>
    /// <param name="adapter">当前的显卡；只在轮到它时才去找，不提前唤醒笔记本上休眠的独立显卡。</param>
    /// <param name="reading">写入结果的读数，读不到时保持为 null。</param>
    private void ReadPowerWatts(Adapter adapter, ref GpuReading reading)
    {
        if (!adapter.IsPowerSourceResolved)
        {
            adapter.IsPowerSourceResolved = true;
            FindPowerSource(adapter);
        }
        reading.IsIntelIntegrated = adapter.IsIntelIntegrated;
        reading.IsPowerInCpuPower = adapter.IsIntelIntegrated;
        if (adapter.PowerSource is null)
        {
            return;
        }
        GpuPowerReading? power = adapter.PowerSource.Read();
        reading.PowerWatts = power?.Watts;
        reading.PowerLimitWatts = power?.LimitWatts;
        reading.Throttle = power?.Throttle;
        reading.IsPowerInCpuPower = power?.IsIntegrated ?? false;
        adapter.UsesWatts |= reading.PowerWatts is not null;
        if (adapter.UsesWatts)
        {
            // 偶尔读不到时宁可不显示，不在两种单位之间来回跳
            reading.Power = null;
        }
        else if (power is null)
        {
            // 这块显卡都不支持，以后都用百分比
            adapter.PowerSource = null;
        }
    }


    /// <summary>找到读取这块显卡功耗瓦数和降频原因的办法，需要时先加载驱动自带的库。</summary>
    private void FindPowerSource(Adapter adapter)
    {
        var address = new D3DKMT_ADAPTERADDRESS();
        if (!QueryAdapterInfo(adapter.Handle, KMTQAITYPE_ADAPTERADDRESS, ref address))
        {
            return;
        }
        if (adapter.VendorId == IntelVendorId && address.BusNumber == 0)
        {
            // Intel 核显固定在 0 号总线，独显都接在后面的总线上
            adapter.IsIntelIntegrated = true;
            return;
        }
        if (!_powerReaders.TryGetValue(adapter.VendorId, out IGpuPowerReader? reader))
        {
            reader = adapter.VendorId switch
            {
                NvidiaVendorId => NvidiaPowerReader.TryOpen(),
                AmdVendorId => AmdPowerReader.TryOpen(),
                IntelVendorId => IntelPowerReader.TryOpen(),
                _ => null,
            };
            _powerReaders[adapter.VendorId] = reader;
        }
        adapter.PowerSource = reader?.Find(new GpuLocation(adapter.Luid, address.BusNumber, address.DeviceNumber, address.FunctionNumber));
    }


    /// <summary>释放一家驱动自带的库，用它的显卡下次读取时重新找。</summary>
    private void ClosePowerReader(uint vendorId)
    {
        if (_powerReaders.Remove(vendorId, out IGpuPowerReader? reader))
        {
            reader?.Dispose();
        }
        foreach (Adapter adapter in _adapters.Where(x => x.VendorId == vendorId))
        {
            adapter.PowerSource = null;
            adapter.IsPowerSourceResolved = false;
        }
    }


    /// <summary>更新各引擎的忙碌时间并算出占用。</summary>
    /// <returns>显卡已不可用时为 false。</returns>
    private static bool UpdateUsage(Adapter adapter)
    {
        long timestamp = Stopwatch.GetTimestamp();
        TimeSpan elapsed = Stopwatch.GetElapsedTime(adapter.Timestamp, timestamp);
        bool first = adapter.Timestamp == 0;
        double usage = 0, usage3D = 0;
        for (uint i = 0; i < adapter.RunningTime.Length; i++)
        {
            if (!TryGetRunningTime(adapter.Luid, i, out long runningTime))
            {
                return false;
            }
            double nodeUsage = first ? 0 : PerformanceOverlayText.GetUsage(adapter.RunningTime[i], runningTime, elapsed);
            adapter.RunningTime[i] = runningTime;
            usage = Math.Max(usage, nodeUsage);
            if (i == adapter.Node3D)
            {
                usage3D = nodeUsage;
            }
        }
        adapter.Timestamp = timestamp;
        adapter.Usage = usage;
        if (!first)
        {
            adapter.Activity = adapter.Activity is double activity ? activity * 0.9 + usage3D * 0.1 : usage3D;
        }
        return true;
    }


    /// <summary>
    /// 查询「硬件加速 GPU 调度」是否正在生效。不读注册表里的 <c>HwSchMode</c>：用户没有改过设置时没有这个值，改过但还没重启时又与实际不符。
    /// </summary>
    /// <param name="luid">显卡在本次开机期间的标识</param>
    /// <returns>显卡或驱动不支持，或系统低于 Windows 10 2004 时为 null</returns>
    internal static bool? IsHardwareSchedulingEnabled(long luid)
    {
        const uint HwSchSupported = 1, HwSchEnabled = 2;
        var open = new D3DKMT_OPENADAPTERFROMLUID { AdapterLuid = luid };
        if (D3DKMTOpenAdapterFromLuid(ref open) < 0)
        {
            return null;
        }
        uint caps = 0;
        bool success = QueryAdapterInfo(open.Handle, KMTQAITYPE_WDDM_2_7_CAPS, ref caps);
        var close = new D3DKMT_CLOSEADAPTER { Handle = open.Handle };
        _ = D3DKMTCloseAdapter(in close);
        return success && (caps & HwSchSupported) != 0 ? (caps & HwSchEnabled) != 0 : null;
    }


    private static List<Adapter> OpenAdapters()
    {
        var adapters = new List<Adapter>();
        foreach (DxgiAdapter item in ComputerInfoReader.GetDxgiAdapters())
        {
            var open = new D3DKMT_OPENADAPTERFROMLUID { AdapterLuid = item.Luid };
            if (item.IsSoftware || !TryGetNodeCount(item.Luid, out uint nodeCount) || D3DKMTOpenAdapterFromLuid(ref open) < 0)
            {
                continue;
            }
            var caps = new D3DKMT_ADAPTER_PERFDATACAPS();
            _ = QueryAdapterInfo(open.Handle, KMTQAITYPE_ADAPTERPERFDATA_CAPS, ref caps);
            double? temperatureMax = GetTemperatureLimit(caps.TemperatureMax);
            double? temperatureWarning = GetTemperatureLimit(caps.TemperatureWarning);
            adapters.Add(new Adapter
            {
                Luid = item.Luid,
                Handle = open.Handle,
                DedicatedMemory = item.DedicatedVideoMemory,
                VendorId = item.VendorId,
                Node3D = Get3DNode(open.Handle, nodeCount),
                TemperatureMax = temperatureMax,
                TemperatureWarning = temperatureWarning < temperatureMax ? temperatureWarning : null,
                FanSpeedMax = caps.MaxFanRPM > 0 ? caps.MaxFanRPM : null,
                RunningTime = new long[nodeCount],
            });
        }
        return adapters;
    }


    /// <summary>驱动给出的温度界限，不支持时填 0，明显不合理的也不用。</summary>
    /// <param name="value">0.1 °C。</param>
    private static double? GetTemperatureLimit(uint value)
    {
        return value is >= 600 and <= 1200 ? value / 10.0 : null;
    }


    /// <summary>找出第一个 3D 引擎，找不到时用 0 号。</summary>
    private static uint Get3DNode(uint handle, uint nodeCount)
    {
        for (uint i = 0; i < nodeCount; i++)
        {
            var node = new D3DKMT_NODEMETADATA { NodeOrdinalAndAdapterIndex = i };
            if (QueryAdapterInfo(handle, KMTQAITYPE_NODEMETADATA, ref node) && node.EngineType == DXGK_ENGINE_TYPE_3D)
            {
                return i;
            }
        }
        return 0;
    }


    private static void Close(Adapter adapter)
    {
        var close = new D3DKMT_CLOSEADAPTER { Handle = adapter.Handle };
        _ = D3DKMTCloseAdapter(in close);
    }


    public void Dispose()
    {
        foreach (IGpuPowerReader? reader in _powerReaders.Values)
        {
            reader?.Dispose();
        }
        _powerReaders.Clear();
        _adapters.ForEach(Close);
        _adapters.Clear();
        _current = null;
    }



    #region D3DKMT


    private const int KMTQAITYPE_ADAPTERADDRESS = 6;

    private const int KMTQAITYPE_NODEMETADATA = 25;

    private const int KMTQAITYPE_NODEPERFDATA = 61;

    private const int KMTQAITYPE_ADAPTERPERFDATA = 62;

    private const int KMTQAITYPE_ADAPTERPERFDATA_CAPS = 63;

    private const int KMTQAITYPE_WDDM_2_7_CAPS = 70;

    private const int DXGK_ENGINE_TYPE_3D = 1;

    private const int D3DKMT_QUERYSTATISTICS_ADAPTER = 0;

    private const int D3DKMT_QUERYSTATISTICS_NODE = 5;

    /// <summary>D3DKMT_QUERYSTATISTICS 里结果联合体的大小。</summary>
    private const int StatisticsResultSize = 776;


    // LUID 按 4 字节对齐，写成 long 时要压到 4，否则 32 位句柄的位置会错
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct D3DKMT_OPENADAPTERFROMLUID
    {
        public long AdapterLuid;
        public uint Handle;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_CLOSEADAPTER
    {
        public uint Handle;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_QUERYADAPTERINFO
    {
        public uint Handle;
        public int Type;
        public nint PrivateDriverData;
        public uint PrivateDriverDataSize;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTERADDRESS
    {
        public uint BusNumber;
        public uint DeviceNumber;
        public uint FunctionNumber;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_NODE_PERFDATA
    {
        public uint NodeOrdinal;
        public uint PhysicalAdapterIndex;
        public ulong Frequency;
        public ulong MaxFrequency;
        public ulong MaxFrequencyOC;
        public uint Voltage;
        public uint VoltageMax;
        public uint VoltageMaxOC;
        public ulong MaxTransitionLatency;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTER_PERFDATA
    {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency;
        public ulong MaxMemoryFrequency;
        public ulong MaxMemoryFrequencyOC;
        public ulong MemoryBandwidth;
        public ulong PCIEBandwidth;
        public uint FanRPM;
        /// <summary>占功耗上限的千分比。</summary>
        public uint Power;
        /// <summary>0.1 °C。</summary>
        public uint Temperature;
        public byte PowerStateOverride;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTER_PERFDATACAPS
    {
        public uint PhysicalAdapterIndex;
        public ulong MaxMemoryBandwidth;
        public ulong MaxPCIEBandwidth;
        public uint MaxFanRPM;
        /// <summary>0.1 °C。</summary>
        public uint TemperatureMax;
        /// <summary>0.1 °C。</summary>
        public uint TemperatureWarning;
    }


    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private unsafe struct D3DKMT_NODEMETADATA
    {
        public uint NodeOrdinalAndAdapterIndex;
        public int EngineType;
        public fixed char FriendlyName[32];
        public uint Flags;
        public byte GpuMmuSupported;
        public byte IoMmuSupported;
    }


    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID data);


    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTCloseAdapter(in D3DKMT_CLOSEADAPTER data);


    [LibraryImport("gdi32.dll")]
    private static partial int D3DKMTQueryAdapterInfo(in D3DKMT_QUERYADAPTERINFO data);


    [LibraryImport("gdi32.dll")]
    private static unsafe partial int D3DKMTQueryStatistics(byte* data);


    private static unsafe bool QueryAdapterInfo<T>(uint handle, int type, ref T data) where T : unmanaged
    {
        fixed (T* pointer = &data)
        {
            var query = new D3DKMT_QUERYADAPTERINFO
            {
                Handle = handle,
                Type = type,
                PrivateDriverData = (nint)pointer,
                PrivateDriverDataSize = (uint)sizeof(T),
            };
            return D3DKMTQueryAdapterInfo(in query) >= 0;
        }
    }


    /// <summary>引擎数量。</summary>
    private static bool TryGetNodeCount(long luid, out uint count)
    {
        // D3DKMT_QUERYSTATISTICS_ADAPTER_INFORMATION：NbSegments、NodeCount…
        bool success = TryQueryStatistics(luid, D3DKMT_QUERYSTATISTICS_ADAPTER, 0, sizeof(uint), out count);
        return success && count is > 0 and <= 256;
    }


    /// <summary>一个引擎自开机以来的累计忙碌时间（100 纳秒）。</summary>
    private static bool TryGetRunningTime(long luid, uint node, out long runningTime)
    {
        // D3DKMT_QUERYSTATISTICS_NODE_INFORMATION 的开头就是 GlobalInformation.RunningTime
        return TryQueryStatistics(luid, D3DKMT_QUERYSTATISTICS_NODE, node, 0, out runningTime);
    }


    /// <summary>
    /// 查询显卡统计信息，从结果里取一个数。
    /// </summary>
    /// <remarks>
    /// 结构是 Type、AdapterLuid、hProcess、结果、查询参数（引擎序号），后三项的位置随指针大小变化，
    /// 而且结果是个很大的联合体，用偏移量读比把它整个声明出来可靠。
    /// </remarks>
    private static unsafe bool TryQueryStatistics<T>(long luid, int type, uint node, int resultOffset, out T value) where T : unmanaged
    {
        const int BufferSize = 1024;
        byte* buffer = stackalloc byte[BufferSize];
        Unsafe.InitBlockUnaligned(buffer, 0, BufferSize);
        int result = sizeof(nint) == 8 ? 24 : 16;
        *(int*)buffer = type;
        Unsafe.WriteUnaligned(buffer + 4, luid);
        *(uint*)(buffer + result + StatisticsResultSize) = node;
        bool success = D3DKMTQueryStatistics(buffer) >= 0;
        value = success ? Unsafe.ReadUnaligned<T>(buffer + result + resultOffset) : default;
        return success;
    }


    #endregion

}


/// <summary>一次显卡读数，读不到的项目为 null。</summary>
internal record struct GpuReading
{

    /// <summary>显卡的 LUID，为 null 表示没有可用的显卡。</summary>
    public long? Luid { get; set; }

    /// <summary>专用显存总量（字节）。</summary>
    public ulong? DedicatedMemory { get; set; }

    /// <summary>最忙的引擎的占用（%）。</summary>
    public double? Usage { get; set; }

    /// <summary>温度（°C）。</summary>
    public double? Temperature { get; set; }

    /// <summary>温度上限（°C）。</summary>
    public double? TemperatureMax { get; set; }

    /// <summary>开始因温度降频的温度（°C）。</summary>
    public double? TemperatureWarning { get; set; }

    /// <summary>风扇转速（转每分），停转时为 0。</summary>
    public double? FanSpeed { get; set; }

    /// <summary>风扇的最高转速（转每分）。</summary>
    public double? FanSpeedMax { get; set; }

    /// <summary>核心频率（MHz）。</summary>
    public double? Clock { get; set; }

    /// <summary>这一瞬间的降频原因。</summary>
    public GpuThrottle? Throttle { get; set; }

    /// <summary>占功耗上限的百分比。</summary>
    public double? Power { get; set; }

    /// <summary>功耗（瓦），有它时 <see cref="Power"/> 为 null。</summary>
    public double? PowerWatts { get; set; }

    /// <summary>功耗上限（瓦），目前只有 NVIDIA 显卡有。</summary>
    public double? PowerLimitWatts { get; set; }

    /// <summary>是不是 Intel 核显；它的功耗瓦数不在这里，见 <see cref="SystemPerformanceReader.IntelIntegratedGpuPower"/>。</summary>
    public bool IsIntelIntegrated { get; set; }

    /// <summary>是不是核显，它的功耗已经算在处理器里。</summary>
    public bool IsPowerInCpuPower { get; set; }

}

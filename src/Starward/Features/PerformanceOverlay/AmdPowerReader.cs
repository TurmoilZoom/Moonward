using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用 AMD 驱动自带的库（ADL，atiadlxx.dll）读取显卡的功耗和降频原因。
/// 功耗在较新的显卡上是整张显卡的，其余是芯片的功耗，与 AMD 自己的软件一致；核显只取图形核心的部分。
/// </summary>
/// <remarks>接口见 https://github.com/GPUOpen-LibrariesAndSDKs/display-library </remarks>
internal sealed unsafe class AmdPowerReader : IGpuPowerReader
{

    private const int ADL_OK = 0;

    private const int ADL_ASIC_INTEGRATED = 1 << 1;

    private const int ADL_ASIC_FUSION = 1 << 5;

    private const int ADL_PMLOG_MAX_SENSORS = 256;


    private nint _library;

    private nint _context;

    private delegate* unmanaged[Cdecl]<nint, int> _destroy;

    private delegate* unmanaged[Cdecl]<nint, int*, int> _getAdapterCount;

    private delegate* unmanaged[Cdecl]<nint, AdapterInfo*, int, int> _getAdapterInfo;

    private delegate* unmanaged[Cdecl]<nint, int, int*, int*, int> _getFamilyType;

    /// <summary>RX 5000 系列起使用；很旧的驱动没有，为 null。</summary>
    private delegate* unmanaged[Cdecl]<nint, int, ADLPMLogDataOutput*, int> _querySensors;

    /// <summary>RX Vega 系列及更早的显卡使用；驱动没有时为 null。</summary>
    private delegate* unmanaged[Cdecl]<nint, int, int, int*, int> _getCurrentPower;


    private AmdPowerReader()
    {

    }


    /// <summary>
    /// 加载并初始化驱动自带的库。
    /// </summary>
    /// <returns>没有安装 AMD 驱动，或驱动没有正常工作时为 null；用完要释放。</returns>
    public static AmdPowerReader? TryOpen()
    {
        // 32 位程序用的是另一个文件名
        return IGpuPowerReader.TryLoadLibrary(nint.Size == 8 ? "atiadlxx.dll" : "atiadlxy.dll", out nint library) ? TryOpen(library) : null;
    }


    private static AmdPowerReader? TryOpen(nint library)
    {
        nint context = 0;
        if (NativeLibrary.TryGetExport(library, "ADL2_Main_Control_Create", out nint create)
            && NativeLibrary.TryGetExport(library, "ADL2_Main_Control_Destroy", out nint destroy)
            && NativeLibrary.TryGetExport(library, "ADL2_Adapter_NumberOfAdapters_Get", out nint getAdapterCount)
            && NativeLibrary.TryGetExport(library, "ADL2_Adapter_AdapterInfo_Get", out nint getAdapterInfo)
            && NativeLibrary.TryGetExport(library, "ADL2_Adapter_ASICFamilyType_Get", out nint getFamilyType)
            // 参数 1：只要实际存在并启用的显卡
            && ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Stdcall]<int, void*>, int, nint*, int>)create)(&Allocate, 1, &context) == ADL_OK)
        {
            _ = NativeLibrary.TryGetExport(library, "ADL2_New_QueryPMLogData_Get", out nint querySensors);
            _ = NativeLibrary.TryGetExport(library, "ADL2_Overdrive6_CurrentPower_Get", out nint getCurrentPower);
            return new AmdPowerReader
            {
                _library = library,
                _context = context,
                _destroy = (delegate* unmanaged[Cdecl]<nint, int>)destroy,
                _getAdapterCount = (delegate* unmanaged[Cdecl]<nint, int*, int>)getAdapterCount,
                _getAdapterInfo = (delegate* unmanaged[Cdecl]<nint, AdapterInfo*, int, int>)getAdapterInfo,
                _getFamilyType = (delegate* unmanaged[Cdecl]<nint, int, int*, int*, int>)getFamilyType,
                _querySensors = (delegate* unmanaged[Cdecl]<nint, int, ADLPMLogDataOutput*, int>)querySensors,
                _getCurrentPower = (delegate* unmanaged[Cdecl]<nint, int, int, int*, int>)getCurrentPower,
            };
        }
        NativeLibrary.Free(library);
        return null;
    }


    /// <summary>初始化时必须提供的分配函数，这里用到的接口都由调用方准备内存，不会用到它。</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void* Allocate(int size) => NativeMemory.Alloc((nuint)size);


    /// <inheritdoc/>
    public IGpuPowerSource? Find(in GpuLocation location)
    {
        int count = 0;
        if (_library == 0 || _getAdapterCount(_context, &count) != ADL_OK || count <= 0)
        {
            return null;
        }
        var infos = new AdapterInfo[count];
        fixed (AdapterInfo* p = infos)
        {
            p->Size = sizeof(AdapterInfo);
            if (_getAdapterInfo(_context, p, count * sizeof(AdapterInfo)) != ADL_OK)
            {
                return null;
            }
        }
        // 每个显示输出占一项，同一块显卡会有好几项，用哪一项读到的都一样
        foreach (ref readonly AdapterInfo info in infos.AsSpan())
        {
            if (info.BusNumber == location.Bus && info.DeviceNumber == location.Device)
            {
                int types = 0, valids = 0;
                // 分不清是不是核显时不读，免得把处理器的功耗也算进去
                return _getFamilyType(_context, info.AdapterIndex, &types, &valids) == ADL_OK
                    ? new Source(this, info.AdapterIndex, (types & (ADL_ASIC_INTEGRATED | ADL_ASIC_FUSION)) != 0)
                    : null;
            }
        }
        return null;
    }


    public void Dispose()
    {
        if (_library != 0)
        {
            _ = _destroy(_context);
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }


    private sealed class Source(AmdPowerReader reader, int adapterIndex, bool isIntegrated) : IGpuPowerSource
    {

        public GpuPowerReading? Read()
        {
            if (reader._library == 0)
            {
                return null;
            }
            double? watts = null;
            GpuThrottle? throttle = null;
            if (reader._querySensors is not null)
            {
                var data = new ADLPMLogDataOutput { Size = sizeof(ADLPMLogDataOutput) };
                if (reader._querySensors(reader._context, adapterIndex, &data) == ADL_OK)
                {
                    var sensors = new ReadOnlySpan<(int, int)>(data.Sensors, ADL_PMLOG_MAX_SENSORS);
                    watts = GpuPowerCalculator.GetAmdPower(sensors, isIntegrated);
                    throttle = GpuThrottleCalculator.FromAmd(sensors);
                }
            }
            int power = 0;
            // 参数 0：显卡总功耗，单位是 1/256 瓦
            if (watts is null && !isIntegrated && reader._getCurrentPower is not null && reader._getCurrentPower(reader._context, adapterIndex, 0, &power) == ADL_OK && power > 0)
            {
                watts = power / 256.0;
            }
            return watts is null && throttle is null ? null : new GpuPowerReading(watts, IsIntegrated: isIntegrated, Throttle: throttle);
        }

    }


    // 文本都是 256 字节，用不到，只占位置
    [StructLayout(LayoutKind.Explicit, Size = 1572)]
    private struct AdapterInfo
    {
        [FieldOffset(0)]
        public int Size;
        [FieldOffset(4)]
        public int AdapterIndex;
        [FieldOffset(264)]
        public int BusNumber;
        [FieldOffset(268)]
        public int DeviceNumber;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct ADLPMLogDataOutput
    {
        public int Size;
        /// <summary>每个传感器两个数：是否支持、数值。</summary>
        public fixed int Sensors[ADL_PMLOG_MAX_SENSORS * 2];
    }

}

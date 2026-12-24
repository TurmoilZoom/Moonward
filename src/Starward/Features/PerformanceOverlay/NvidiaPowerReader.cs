using System.Runtime.InteropServices;
using System.Text;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用 NVIDIA 驱动自带的管理库（NVML，nvml.dll）读取整张显卡的功耗和降频原因。
/// </summary>
internal sealed unsafe class NvidiaPowerReader : IGpuPowerReader
{

    private nint _library;

    private delegate* unmanaged[Cdecl]<int> _shutdown;

    private delegate* unmanaged[Cdecl]<byte*, nint*, int> _getHandleByPciBusId;

    private delegate* unmanaged[Cdecl]<nint, uint*, int> _getPowerUsage;

    private delegate* unmanaged[Cdecl]<nint, uint*, int> _getPowerLimit;

    /// <summary>驱动没有时为 null。</summary>
    private delegate* unmanaged[Cdecl]<nint, ulong*, int> _getThrottleReasons;


    private NvidiaPowerReader()
    {

    }


    /// <summary>
    /// 加载并初始化驱动自带的库。
    /// </summary>
    /// <returns>没有安装 NVIDIA 驱动，或驱动没有正常工作时为 null；用完要释放。</returns>
    public static NvidiaPowerReader? TryOpen()
    {
        return IGpuPowerReader.TryLoadLibrary("nvml.dll", out nint library) ? TryOpen(library) : null;
    }


    private static NvidiaPowerReader? TryOpen(nint library)
    {
        if (NativeLibrary.TryGetExport(library, "nvmlInit_v2", out nint init)
            && NativeLibrary.TryGetExport(library, "nvmlShutdown", out nint shutdown)
            && NativeLibrary.TryGetExport(library, "nvmlDeviceGetHandleByPciBusId_v2", out nint getHandleByPciBusId)
            && NativeLibrary.TryGetExport(library, "nvmlDeviceGetPowerUsage", out nint getPowerUsage)
            && NativeLibrary.TryGetExport(library, "nvmlDeviceGetEnforcedPowerLimit", out nint getPowerLimit)
            && ((delegate* unmanaged[Cdecl]<int>)init)() == 0)
        {
            // 较新的驱动改了名，旧名称以后可能会去掉
            if (!NativeLibrary.TryGetExport(library, "nvmlDeviceGetCurrentClocksEventReasons", out nint getThrottleReasons))
            {
                _ = NativeLibrary.TryGetExport(library, "nvmlDeviceGetCurrentClocksThrottleReasons", out getThrottleReasons);
            }
            return new NvidiaPowerReader
            {
                _library = library,
                _shutdown = (delegate* unmanaged[Cdecl]<int>)shutdown,
                _getHandleByPciBusId = (delegate* unmanaged[Cdecl]<byte*, nint*, int>)getHandleByPciBusId,
                _getPowerUsage = (delegate* unmanaged[Cdecl]<nint, uint*, int>)getPowerUsage,
                _getPowerLimit = (delegate* unmanaged[Cdecl]<nint, uint*, int>)getPowerLimit,
                _getThrottleReasons = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)getThrottleReasons,
            };
        }
        NativeLibrary.Free(library);
        return null;
    }


    /// <inheritdoc/>
    public IGpuPowerSource? Find(in GpuLocation location)
    {
        nint handle = 0;
        // 转成字节后要以 0 结尾
        fixed (byte* id = Encoding.ASCII.GetBytes($"00000000:{location.Bus:X2}:{location.Device:X2}.{location.Function:X}\0"))
        {
            return _library != 0 && _getHandleByPciBusId(id, &handle) == 0 ? new Source(this, handle) : null;
        }
    }


    public void Dispose()
    {
        if (_library != 0)
        {
            _ = _shutdown();
            // 只是归还引用：这个库初始化过一次后会把自己留在进程里，直到程序退出，反复开关不会越积越多
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }


    private sealed class Source(NvidiaPowerReader reader, nint device) : IGpuPowerSource
    {

        public GpuPowerReading? Read()
        {
            // 部分笔记本显卡不支持读功耗；上限在笔记本上会随电源模式变化，每次都读
            double? watts = Read(reader._getPowerUsage);
            GpuThrottle? throttle = ReadThrottle();
            return watts is null && throttle is null ? null : new GpuPowerReading(watts, watts is null ? null : Read(reader._getPowerLimit), Throttle: throttle);
        }


        private GpuThrottle? ReadThrottle()
        {
            ulong reasons = 0;
            return reader._library != 0 && reader._getThrottleReasons is not null && reader._getThrottleReasons(device, &reasons) == 0 ? GpuThrottleCalculator.FromNvidia(reasons) : null;
        }


        private double? Read(delegate* unmanaged[Cdecl]<nint, uint*, int> function)
        {
            uint milliwatts = 0;
            return reader._library != 0 && function(device, &milliwatts) == 0 && milliwatts > 0 ? milliwatts / 1000.0 : null;
        }

    }

}

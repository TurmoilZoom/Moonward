using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用 Intel 驱动自带的控制库（IGCL，ControlLib.dll）读取独立显卡的功耗和降频原因。
/// 功耗优先取整张显卡的，没有时取芯片的（Arc A 系列只有芯片的）。
/// 核显不用它，见 <see cref="SystemPerformanceReader.IntelIntegratedGpuPower"/>。
/// </summary>
/// <remarks>接口见 https://github.com/intel/drivers.gpu.control-library </remarks>
internal sealed unsafe class IntelPowerReader : IGpuPowerReader
{

    private const int CTL_RESULT_SUCCESS = 0;

    /// <summary>1.1，即官方头文件里的 CTL_IMPL_VERSION。</summary>
    private const uint CTL_IMPL_VERSION = (1 << 16) | 1;

    /// <summary>读取功耗等遥测数据需要它。</summary>
    private const uint CTL_INIT_FLAG_USE_LEVEL_ZERO = 1;

    /// <summary>显示适配器的驱动信息所在的注册表项，各显卡是下面的 0000、0001…</summary>
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";


    private nint _library;

    private nint _api;

    private delegate* unmanaged[Cdecl]<nint, int> _close;

    private delegate* unmanaged[Cdecl]<nint, uint*, nint*, int> _enumerateDevices;

    private delegate* unmanaged[Cdecl]<nint, ctl_device_adapter_properties_t*, int> _getDeviceProperties;

    private delegate* unmanaged[Cdecl]<nint, ctl_power_telemetry_t*, int> _getPowerTelemetry;


    private IntelPowerReader()
    {

    }


    /// <summary>
    /// 加载并初始化驱动自带的库。
    /// </summary>
    /// <returns>没有安装 Intel 显卡驱动、驱动没有正常工作，或几块显卡的驱动新旧混用时为 null；用完要释放。</returns>
    public static IntelPowerReader? TryOpen()
    {
        // 驱动只对 64 位程序提供遥测数据
        return nint.Size == 8 && !IsControlLibraryMixed() && IGpuPowerReader.TryLoadLibrary("ControlLib.dll", out nint library) ? TryOpen(library) : null;
    }


    private static IntelPowerReader? TryOpen(nint library)
    {
        nint api = 0;
        var args = new ctl_init_args_t { Size = (uint)sizeof(ctl_init_args_t), AppVersion = CTL_IMPL_VERSION, Flags = CTL_INIT_FLAG_USE_LEVEL_ZERO };
        if (NativeLibrary.TryGetExport(library, "ctlInit", out nint init)
            && NativeLibrary.TryGetExport(library, "ctlClose", out nint close)
            && NativeLibrary.TryGetExport(library, "ctlEnumerateDevices", out nint enumerateDevices)
            && NativeLibrary.TryGetExport(library, "ctlGetDeviceProperties", out nint getDeviceProperties)
            && NativeLibrary.TryGetExport(library, "ctlPowerTelemetryGet", out nint getPowerTelemetry)
            && ((delegate* unmanaged[Cdecl]<ctl_init_args_t*, nint*, int>)init)(&args, &api) == CTL_RESULT_SUCCESS)
        {
            return new IntelPowerReader
            {
                _library = library,
                _api = api,
                _close = (delegate* unmanaged[Cdecl]<nint, int>)close,
                _enumerateDevices = (delegate* unmanaged[Cdecl]<nint, uint*, nint*, int>)enumerateDevices,
                _getDeviceProperties = (delegate* unmanaged[Cdecl]<nint, ctl_device_adapter_properties_t*, int>)getDeviceProperties,
                _getPowerTelemetry = (delegate* unmanaged[Cdecl]<nint, ctl_power_telemetry_t*, int>)getPowerTelemetry,
            };
        }
        NativeLibrary.Free(library);
        return null;
    }


    /// <summary>几块 Intel 显卡（通常是核显加独显）的驱动是否新旧混用，无法确定时按混用处理。</summary>
    private static bool IsControlLibraryMixed()
    {
        try
        {
            var versions = new List<Version>();
            using RegistryKey? displayClass = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            foreach (string name in displayClass?.GetSubKeyNames() ?? [])
            {
                // 除了各显卡，还有普通用户无权打开的 Properties
                if (!int.TryParse(name, out _))
                {
                    continue;
                }
                using RegistryKey? adapter = displayClass!.OpenSubKey(name);
                // 换过显卡时会留下旧的记录，它的文件多半已经不在
                if (adapter?.GetValue("ControlApiPath") is string path && File.Exists(path))
                {
                    FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                    versions.Add(new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart));
                }
            }
            return GpuPowerCalculator.IsIntelControlLibraryMixed(versions);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }


    /// <inheritdoc/>
    public IGpuPowerSource? Find(in GpuLocation location)
    {
        uint count = 0;
        if (_library == 0 || _enumerateDevices(_api, &count, null) != CTL_RESULT_SUCCESS || count == 0)
        {
            return null;
        }
        var devices = new nint[count];
        fixed (nint* p = devices)
        {
            if (_enumerateDevices(_api, &count, p) != CTL_RESULT_SUCCESS)
            {
                return null;
            }
        }
        foreach (nint device in devices)
        {
            long luid = 0;
            var properties = new ctl_device_adapter_properties_t
            {
                Size = (uint)sizeof(ctl_device_adapter_properties_t),
                DeviceId = &luid,
                DeviceIdSize = sizeof(long),
            };
            if (device != 0 && _getDeviceProperties(device, &properties) == CTL_RESULT_SUCCESS && luid == location.Luid)
            {
                return new Source(this, device);
            }
        }
        return null;
    }


    public void Dispose()
    {
        if (_library != 0)
        {
            // 与官方的加载代码一致：没有完全关闭时不卸载
            if (_close(_api) == CTL_RESULT_SUCCESS)
            {
                NativeLibrary.Free(_library);
            }
            _library = 0;
        }
    }


    /// <remarks>驱动只给累计能量，功耗是与上一次读取之间的平均值，第一次读取没有数值。</remarks>
    private sealed class Source(IntelPowerReader reader, nint device) : IGpuPowerSource
    {

        private double? _seconds;

        private double? _cardEnergy;

        private double? _chipEnergy;

        private double? _watts;


        public GpuPowerReading? Read()
        {
            var telemetry = new ctl_power_telemetry_t { Size = (uint)sizeof(ctl_power_telemetry_t), Version = 1 };
            if (reader._library == 0 || reader._getPowerTelemetry(device, &telemetry) != CTL_RESULT_SUCCESS)
            {
                return null;
            }
            GpuThrottle throttle = GpuThrottleCalculator.Get(telemetry.GpuTemperatureLimited != 0, (telemetry.GpuPowerLimited | telemetry.GpuCurrentLimited) != 0);
            double? cardEnergy = telemetry.TotalCardEnergyCounter.GetValue();
            double? chipEnergy = telemetry.GpuEnergyCounter.GetValue();
            if (telemetry.TimeStamp.GetValue() is not double seconds || (cardEnergy ?? chipEnergy) is null)
            {
                return new GpuPowerReading(null, Throttle: throttle);
            }
            // 驱动每 50 毫秒更新一次，读得太快时时间不变，沿用上一次的结果
            if (seconds != _seconds)
            {
                double elapsed = seconds - _seconds ?? 0;
                _watts = GpuPowerCalculator.GetAveragePower(_cardEnergy, cardEnergy, elapsed) ?? GpuPowerCalculator.GetAveragePower(_chipEnergy, chipEnergy, elapsed);
                (_seconds, _cardEnergy, _chipEnergy) = (seconds, cardEnergy, chipEnergy);
            }
            return new GpuPowerReading(_watts, Throttle: throttle);
        }

    }


    [StructLayout(LayoutKind.Explicit, Size = 36)]
    private struct ctl_init_args_t
    {
        [FieldOffset(0)]
        public uint Size;
        [FieldOffset(4)]
        public byte Version;
        [FieldOffset(8)]
        public uint AppVersion;
        [FieldOffset(12)]
        public uint Flags;
    }


    // 只写出用到的字段，位置按 64 位程序计算
    [StructLayout(LayoutKind.Explicit, Size = 320)]
    private struct ctl_device_adapter_properties_t
    {
        [FieldOffset(0)]
        public uint Size;
        [FieldOffset(4)]
        public byte Version;
        /// <summary>指向接收 LUID 的变量。</summary>
        [FieldOffset(8)]
        public long* DeviceId;
        [FieldOffset(16)]
        public uint DeviceIdSize;
    }


    [StructLayout(LayoutKind.Explicit, Size = 1024)]
    private struct ctl_power_telemetry_t
    {
        [FieldOffset(0)]
        public uint Size;
        [FieldOffset(4)]
        public byte Version;
        /// <summary>秒。</summary>
        [FieldOffset(8)]
        public ctl_oc_telemetry_item_t TimeStamp;
        /// <summary>芯片的累计能量（焦耳）。</summary>
        [FieldOffset(32)]
        public ctl_oc_telemetry_item_t GpuEnergyCounter;
        /// <summary>频率因功耗上限受到限制，以下几项都是 0 或 1。</summary>
        [FieldOffset(200)]
        public byte GpuPowerLimited;
        /// <summary>频率因温度上限受到限制。</summary>
        [FieldOffset(201)]
        public byte GpuTemperatureLimited;
        /// <summary>频率因供电电流上限受到限制。</summary>
        [FieldOffset(202)]
        public byte GpuCurrentLimited;
        /// <summary>整张显卡的累计能量（焦耳）。</summary>
        [FieldOffset(384)]
        public ctl_oc_telemetry_item_t TotalCardEnergyCounter;
    }


    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct ctl_oc_telemetry_item_t
    {
        [FieldOffset(0)]
        public byte Supported;
        [FieldOffset(4)]
        public int Units;
        [FieldOffset(8)]
        public int Type;
        [FieldOffset(16)]
        public long Int64;
        [FieldOffset(16)]
        public ulong UInt64;
        [FieldOffset(16)]
        public double Double;


        /// <returns>不支持时为 null。</returns>
        public readonly double? GetValue() => Supported == 0 ? null : Type switch
        {
            // CTL_DATA_TYPE_INT64、CTL_DATA_TYPE_UINT64、CTL_DATA_TYPE_DOUBLE
            6 => Int64,
            7 => UInt64,
            9 => Double,
            _ => null,
        };
    }

}

using Microsoft.Win32;
using Starward.Features.Feedback;
using Starward.Features.HoYoPlay;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Vanara.PInvoke;

namespace Starward.Features.ComputerInfo;

/// <summary>
/// 读取本机硬件配置。都是只读查询，不需要管理员权限；不读取序列号等能识别设备的信息。
/// </summary>
/// <remarks>不用 WMI：首次查询要等服务启动，而且要多引用一个包。各方法都可能等待设备响应，在后台线程调用。</remarks>
internal static partial class ComputerInfoReader
{

    private const string BiosKey = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";

    private const string ProcessorKey = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0";



    /// <summary>
    /// 操作系统版本与架构。
    /// </summary>
    public static List<ComputerInfoItem> GetOperatingSystem()
    {
        (string name, string build) = IssueReportService.GetWindowsVersion();
        string architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "ARM64",
            var value => value.ToString(),
        };
        return [new ComputerInfoItem { Name = name, Detail = ComputerInfoText.Join(build, architecture) }];
    }



    /// <summary>
    /// 整机型号，用于笔记本和品牌机。
    /// </summary>
    /// <returns>组装机没有整机型号，返回空列表</returns>
    public static List<ComputerInfoItem> GetDeviceModel()
    {
        const uint POWER_PLATFORM_ROLE_V2 = 2;
        const int PlatformRoleMobile = 2, PlatformRoleSlate = 8;
        ComputerInfoItem? item = ComputerInfoText.DescribeDeviceModel(ReadBiosText("SystemManufacturer"),
                                                                      ReadBiosText("SystemProductName"),
                                                                      ReadBiosText("SystemFamily"),
                                                                      ReadBiosText("BaseBoardProduct"),
                                                                      PowerDeterminePlatformRoleEx(POWER_PLATFORM_ROLE_V2) is PlatformRoleMobile or PlatformRoleSlate);
        return item is null ? [] : [item];
    }



    /// <summary>
    /// 主板型号与 BIOS 版本。
    /// </summary>
    public static List<ComputerInfoItem> GetMotherboard()
    {
        string? manufacturer = ReadBiosText("BaseBoardManufacturer");
        string? product = ReadBiosText("BaseBoardProduct");
        if (manufacturer is null && product is null)
        {
            return [];
        }
        string? version = ReadBiosText("BIOSVersion");
        string date = ComputerInfoText.FormatBiosDate(ReadBiosText("BIOSReleaseDate"));
        string? bios = version is null ? null : date.Length > 0 ? $"BIOS {version} ({date})" : $"BIOS {version}";
        return
        [
            new ComputerInfoItem
            {
                Name = product ?? manufacturer!,
                Detail = ComputerInfoText.Join(product is null ? null : manufacturer, bios),
            }
        ];
    }



    /// <summary>
    /// 处理器名称、核心数与基准频率。
    /// </summary>
    public static List<ComputerInfoItem> GetProcessor()
    {
        string name = ComputerInfoText.CleanProcessorName(Registry.GetValue(ProcessorKey, "ProcessorNameString", null) as string);
        if (name.Length == 0)
        {
            return [];
        }
        (int cores, int threads) = GetProcessorCoreCount();
        string? count = cores > 0 ? string.Format(Lang.ComputerInfoSetting_CoresAndThreads, cores, threads) : null;
        string frequency = ComputerInfoText.FormatFrequency(GetBaseFrequency());
        return [new ComputerInfoItem { Name = name, Detail = ComputerInfoText.Join(count, frequency) }];
    }



    /// <summary>
    /// 内存总容量、类型与各内存条。
    /// </summary>
    public static List<ComputerInfoItem> GetMemory()
    {
        List<MemoryModule> modules = SmbiosMemoryTable.Parse(GetSmbiosTable());
        long totalMB = GetTotalMemoryMB();
        if (totalMB <= 0)
        {
            return [];
        }
        string type = string.Join(" / ", modules.Select(x => x.TypeName).Where(x => x.Length > 0).Distinct());
        return
        [
            new ComputerInfoItem
            {
                Name = $"{SmbiosMemoryTable.FormatSize(totalMB)} {type}".Trim(),
                Detail = SmbiosMemoryTable.Describe(modules),
            }
        ];
    }



    /// <summary>
    /// 显卡名称、显存与驱动版本，独立显卡排在前面。
    /// </summary>
    public static List<ComputerInfoItem> GetGraphicsCards()
    {
        var adapters = new List<GraphicsAdapter>();
        using (SetupAPI.SafeHDEVINFO devInfo = SetupAPI.SetupDiGetClassDevs(SetupAPI.GUID_DEVCLASS_DISPLAY, null, HWND.NULL, SetupAPI.DIGCF.DIGCF_PRESENT))
        {
            if (devInfo.IsInvalid)
            {
                return [];
            }
            foreach (SetupAPI.SP_DEVINFO_DATA data in SetupAPI.SetupDiEnumDeviceInfo(devInfo))
            {
                string? name = HoYoPlayService.GetDeviceName(devInfo, data);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    adapters.Add(new GraphicsAdapter(name,
                                                     HoYoPlayService.GetDeviceProperty(devInfo, data, SetupAPI.DEVPKEY_Device_DriverVersion) ?? "",
                                                     HoYoPlayService.GetDeviceProperty(devInfo, data, SetupAPI.DEVPKEY_Device_InstanceId) ?? ""));
                }
            }
        }
        var items = new List<ComputerInfoItem>();
        foreach ((GraphicsAdapter adapter, ulong bytes) in GraphicsAdapter.SelectPhysical(adapters, GetDedicatedVideoMemory()))
        {
            string memory = ComputerInfoText.FormatVideoMemory(bytes);
            string driver = ComputerInfoText.FormatDriverVersion(adapter.Name, adapter.DriverVersion);
            items.Add(new ComputerInfoItem
            {
                Name = ComputerInfoText.RemoveTrademarks(adapter.Name),
                Detail = ComputerInfoText.Join(memory.Length > 0 ? string.Format(Lang.ComputerInfoSetting_VideoMemory, memory) : null,
                                               driver.Length > 0 ? string.Format(Lang.ComputerInfoSetting_DriverVersion, driver) : null),
            });
        }
        return items;
    }



    /// <summary>
    /// 正在使用的显示器及其当前分辨率、刷新率，主显示器排在前面。
    /// </summary>
    public static List<ComputerInfoItem> GetDisplays()
    {
        User32.QueryDisplayConfig(User32.QDC.QDC_ONLY_ACTIVE_PATHS, out Gdi32.DISPLAYCONFIG_PATH_INFO[] paths, out Gdi32.DISPLAYCONFIG_MODE_INFO[] modes, out _).ThrowIfFailed();
        var displays = new List<(ComputerInfoItem Item, bool IsPrimary)>();
        foreach (Gdi32.DISPLAYCONFIG_PATH_INFO path in paths)
        {
            Gdi32.DISPLAYCONFIG_SOURCE_MODE source = modes.FirstOrDefault(x => x.infoType is Gdi32.DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE
                                                                             && x.adapterId == path.sourceInfo.adapterId
                                                                             && x.id == path.sourceInfo.id).sourceMode;
            string? resolution = source.width > 0 ? $"{source.width} × {source.height}" : null;
            Gdi32.DISPLAYCONFIG_RATIONAL rate = path.targetInfo.refreshRate;
            string? refreshRate = rate.Numerator > 0 && rate.Denominator > 0 ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round((double)rate.Numerator / rate.Denominator):0} Hz") : null;
            displays.Add((new ComputerInfoItem
            {
                Name = GetDisplayName(path.targetInfo),
                Detail = ComputerInfoText.Join(resolution, refreshRate, IsHdrEnabled(path.targetInfo) ? Lang.ComputerInfoSetting_HdrOn : null),
            }, source.position.X == 0 && source.position.Y == 0));
        }
        return displays.OrderByDescending(x => x.IsPrimary).Select(x => x.Item).ToList();
    }



    /// <summary>
    /// 物理磁盘的型号、类型、容量与盘符，不含网络驱动器和光驱。按盘符排列，没有盘符的在最后。
    /// </summary>
    public static List<ComputerInfoItem> GetDisks()
    {
        const int MaxDiskCount = 32;
        Dictionary<uint, List<string>> driveLetters = GetDriveLettersByDisk();
        var disks = new List<(ComputerInfoItem Item, string? Letters)>();
        // 编号可能有空缺（拔掉过外置硬盘），打不开的跳过，不能就此停下
        for (uint i = 0; i < MaxDiskCount; i++)
        {
            using Kernel32.SafeHFILE hDevice = OpenDevice($@"\\.\PhysicalDrive{i}");
            if (hDevice.IsInvalid)
            {
                continue;
            }
            long size = DriveHelper.GetDeviceSize(hDevice);
            // 没有插卡的读卡器也占一个编号
            if (size <= 0)
            {
                continue;
            }
            string? type = DriveHelper.GetDeviceMediaType(hDevice) switch
            {
                DiskMediaType.SSD => Lang.DiskTypeBadge_SSD,
                DiskMediaType.HDD => Lang.DiskTypeBadge_HDD,
                DiskMediaType.Removable => Lang.DiskTypeBadge_Removable,
                _ => null,
            };
            string model = DriveHelper.GetDeviceModel(hDevice);
            string? letters = driveLetters.TryGetValue(i, out List<string>? list) ? string.Join(' ', list) : null;
            disks.Add((new ComputerInfoItem
            {
                Name = model.Length > 0 ? model : Lang.ComputerInfoSetting_Storage,
                Detail = ComputerInfoText.Join(type, ComputerInfoText.FormatDiskSize(size), letters),
            }, letters));
        }
        return disks.OrderBy(x => x.Letters is null).ThenBy(x => x.Letters, StringComparer.Ordinal).Select(x => x.Item).ToList();
    }



    private static string? ReadBiosText(string name)
    {
        return ComputerInfoText.NormalizeBiosText(Registry.GetValue(BiosKey, name, null) as string);
    }



    /// <summary>
    /// 物理核心数与逻辑处理器数。不用 <see cref="Environment.ProcessorCount"/>：它受进程的处理器关联限制。
    /// </summary>
    /// <returns>查询失败时均为 0</returns>
    private static unsafe (int Cores, int Threads) GetProcessorCoreCount()
    {
        uint length = 0;
        Kernel32.GetLogicalProcessorInformationEx(Kernel32.LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0)
        {
            return default;
        }
        byte[] buffer = new byte[length];
        fixed (byte* p = buffer)
        {
            if (!Kernel32.GetLogicalProcessorInformationEx(Kernel32.LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore, (nint)p, ref length))
            {
                return default;
            }
            int cores = 0, threads = 0;
            // 每个核心一条 SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX：偏移 4 是本条长度，偏移 30 是 GroupCount，偏移 32 起是各组的 GROUP_AFFINITY（开头为掩码）
            int affinitySize = sizeof(nint) + 8;
            for (uint offset = 0; offset + 32 <= length;)
            {
                byte* item = p + offset;
                uint size = *(uint*)(item + 4);
                if (size == 0)
                {
                    break;
                }
                cores++;
                int groupCount = Math.Max((int)*(ushort*)(item + 30), 1);
                for (int i = 0; i < groupCount && 32 + (i + 1) * affinitySize <= size; i++)
                {
                    threads += BitOperations.PopCount(*(nuint*)(item + 32 + i * affinitySize));
                }
                offset += size;
            }
            return (cores, threads);
        }
    }



    /// <summary>
    /// 处理器基准频率（MHz）。
    /// </summary>
    /// <returns>都取不到时为 0</returns>
    private static unsafe int GetBaseFrequency()
    {
        const int ProcessorInformation = 11;
        // PROCESSOR_POWER_INFORMATION 是 6 个 uint，第 2 个是 MaxMhz；每个逻辑处理器一条，一个处理器组最多 64 条
        const int FieldCount = 6, MaxProcessorCount = 64;
        uint* buffer = stackalloc uint[FieldCount * MaxProcessorCount];
        new Span<uint>(buffer, FieldCount * MaxProcessorCount).Clear();
        if (CallNtPowerInformation(ProcessorInformation, 0, 0, (nint)buffer, FieldCount * MaxProcessorCount * sizeof(uint)) == 0)
        {
            // 大小核处理器各核心不同，取大核的
            uint max = 0;
            for (int i = 0; i < MaxProcessorCount; i++)
            {
                max = Math.Max(max, buffer[i * FieldCount + 1]);
            }
            if (max > 0)
            {
                return (int)max;
            }
        }
        // 注册表里的是时间戳计数器的频率，在部分笔记本处理器上与基准频率不同，只作后备
        return Registry.GetValue(ProcessorKey, "~MHz", null) as int? ?? 0;
    }


    [LibraryImport("powrprof.dll")]
    private static partial uint CallNtPowerInformation(int informationLevel, nint inputBuffer, uint inputBufferLength, nint outputBuffer, uint outputBufferLength);


    [LibraryImport("powrprof.dll")]
    private static partial int PowerDeterminePlatformRoleEx(uint version);



    private static unsafe byte[] GetSmbiosTable()
    {
        uint size = Kernel32.GetSystemFirmwareTable(Kernel32.FirmwareTableProviderId.RSMB, 0, IntPtr.Zero, 0);
        if (size == 0)
        {
            return [];
        }
        byte[] buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            uint written = Kernel32.GetSystemFirmwareTable(Kernel32.FirmwareTableProviderId.RSMB, 0, (nint)p, size);
            return written == size ? buffer : [];
        }
    }



    /// <summary>
    /// 已安装的内存总量。固件没有提供时（部分虚拟机）改用系统可用总量，会略小于实际安装量。
    /// </summary>
    private static long GetTotalMemoryMB()
    {
        if (Kernel32.GetPhysicallyInstalledSystemMemory(out ulong installedKB) && installedKB > 0)
        {
            return (long)(installedKB / 1024);
        }
        return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20;
    }



    private static string GetDisplayName(Gdi32.DISPLAYCONFIG_PATH_TARGET_INFO target)
    {
        try
        {
            var info = User32.DisplayConfigGetDeviceInfo<Gdi32.DISPLAYCONFIG_TARGET_DEVICE_NAME>(target.adapterId, target.id, Gdi32.DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME);
            if (!string.IsNullOrWhiteSpace(info.monitorFriendlyDeviceName))
            {
                return info.monitorFriendlyDeviceName.Trim();
            }
        }
        catch { }
        // 笔记本屏幕的 EDID 里通常没有名称
        return target.outputTechnology is Gdi32.DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
                                       or Gdi32.DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS
                                       or Gdi32.DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
                                       or Gdi32.DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED
            ? Lang.ComputerInfoSetting_BuiltInDisplay
            : Lang.ComputerInfoSetting_Display;
    }



    private static bool IsHdrEnabled(Gdi32.DISPLAYCONFIG_PATH_TARGET_INFO target)
    {
        try
        {
            var info = User32.DisplayConfigGetDeviceInfo<Gdi32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>(target.adapterId, target.id, Gdi32.DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO);
            // SDR 显示器开启「自动管理应用的颜色」后 advancedColorEnabled 也会为 true，此时 wideColorEnforced 同时为 true
            return info.value.HasFlag(Gdi32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_VALUE.advancedColorEnabled)
                && !info.value.HasFlag(Gdi32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_VALUE.wideColorEnforced);
        }
        catch
        {
            return false;
        }
    }



    /// <summary>
    /// 以 0 访问权限打开设备：只能查询属性，不需要管理员权限，也不会唤醒休眠的硬盘去读数据。
    /// </summary>
    private static Kernel32.SafeHFILE OpenDevice(string path)
    {
        return Kernel32.CreateFile(path, 0, FileShare.ReadWrite | FileShare.Delete, null, FileMode.Open, 0, HFILE.NULL);
    }



    /// <summary>
    /// 各物理磁盘上的盘符。
    /// </summary>
    private static Dictionary<uint, List<string>> GetDriveLettersByDisk()
    {
        var result = new Dictionary<uint, List<string>>();
        foreach (string root in Environment.GetLogicalDrives())
        {
            if (DriveHelper.GetDriveType(root) is not (DriveType.Fixed or DriveType.Removable))
            {
                continue;
            }
            string letter = root.TrimEnd('\\');
            using Kernel32.SafeHFILE hDevice = OpenDevice($@"\\.\{letter}");
            if (!hDevice.IsInvalid && DriveHelper.TryGetDiskNumber(hDevice, out uint number))
            {
                if (!result.TryGetValue(number, out List<string>? letters))
                {
                    result[number] = letters = [];
                }
                letters.Add(letter);
            }
        }
        return result;
    }



    #region DXGI


    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");


    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid riid, out nint factory);


    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DXGI_ADAPTER_DESC
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
    }


    /// <summary>
    /// 各显卡的专用显存。不用注册表里的 <c>qwMemorySize</c>：Intel 核显在那里记的是共享内存上限，会被误当成显存。
    /// </summary>
    /// <returns>以厂商、设备编号为键；DXGI 不可用时为空</returns>
    private static Dictionary<(uint Vendor, uint Device), ulong> GetDedicatedVideoMemory()
    {
        var result = new Dictionary<(uint, uint), ulong>();
        foreach (DxgiAdapter adapter in GetDxgiAdapters())
        {
            result[(adapter.VendorId, adapter.DeviceId)] = adapter.DedicatedVideoMemory;
        }
        return result;
    }


    /// <summary>
    /// 列出 DXGI 适配器。
    /// </summary>
    /// <returns>DXGI 不可用时为空</returns>
    internal static unsafe List<DxgiAdapter> GetDxgiAdapters()
    {
        var result = new List<DxgiAdapter>();
        if (CreateDXGIFactory1(in IID_IDXGIFactory1, out nint factory) < 0)
        {
            return result;
        }
        try
        {
            for (uint i = 0; ; i++)
            {
                nint adapter = 0;
                // IDXGIFactory::EnumAdapters，枚举完时返回 DXGI_ERROR_NOT_FOUND
                int hr = ((delegate* unmanaged<nint, uint, nint*, int>)(*(void***)factory)[7])(factory, i, &adapter);
                if (hr < 0)
                {
                    break;
                }
                try
                {
                    DXGI_ADAPTER_DESC desc = default;
                    // IDXGIAdapter::GetDesc
                    if (((delegate* unmanaged<nint, DXGI_ADAPTER_DESC*, int>)(*(void***)adapter)[8])(adapter, &desc) >= 0)
                    {
                        result.Add(new DxgiAdapter(desc.VendorId, desc.DeviceId, desc.DedicatedVideoMemory, desc.AdapterLuid));
                    }
                }
                finally
                {
                    Marshal.Release(adapter);
                }
            }
        }
        finally
        {
            Marshal.Release(factory);
        }
        return result;
    }


    #endregion

}


/// <summary>
/// 一个 DXGI 适配器。
/// </summary>
/// <param name="VendorId">厂商编号</param>
/// <param name="DeviceId">设备编号</param>
/// <param name="DedicatedVideoMemory">专用显存字节数</param>
/// <param name="Luid">本次开机期间的标识，驱动重启后会变</param>
internal readonly record struct DxgiAdapter(uint VendorId, uint DeviceId, ulong DedicatedVideoMemory, long Luid)
{

    /// <summary>系统自带的软件渲染器（Microsoft Basic Render Driver），不是显卡。</summary>
    public bool IsSoftware => VendorId == 0x1414 && DeviceId == 0x8C;

}

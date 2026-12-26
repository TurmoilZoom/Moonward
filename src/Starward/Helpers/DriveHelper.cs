using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Vanara.PInvoke;

namespace Starward.Helpers;

internal abstract class DriveHelper
{


    public static unsafe bool IsDeviceRemovableOrOnUSB(string path)
    {
        try
        {
            DriveInfo drive = new DriveInfo(path);
            if (drive.DriveType is DriveType.Removable)
            {
                return true;
            }
            string fileName = $@"\\.\{drive.Name.Trim('\\')}";
            using Kernel32.SafeHFILE hDevice = Kernel32.CreateFile(fileName, 0, FileShare.ReadWrite | FileShare.Delete, null, FileMode.Open, 0, HFILE.NULL);
            if (hDevice.IsInvalid)
            {
                return false;
            }
            return TryGetBusType(hDevice, out Kernel32.STORAGE_BUS_TYPE busType) && busType == Kernel32.STORAGE_BUS_TYPE.BusTypeUsb;
        }
        catch { }
        return false;
    }



    /// <summary>
    /// 查询存储设备的总线类型（USB / SATA / NVMe 等）。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的卷设备句柄</param>
    /// <param name="busType">总线类型</param>
    /// <returns>查询是否成功</returns>
    private static unsafe bool TryGetBusType(Kernel32.SafeHFILE hDevice, out Kernel32.STORAGE_BUS_TYPE busType)
    {
        busType = default;
        Span<byte> buffer = stackalloc byte[1024];
        if (!TryGetDeviceDescriptor(hDevice, buffer, out STORAGE_DEVICE_DESCRIPTOR descriptor))
        {
            return false;
        }
        busType = descriptor.BusType;
        return true;
    }



    /// <summary>
    /// 查询存储设备的描述信息，型号等字符串在 <paramref name="buffer"/> 里，按描述信息给出的偏移读取。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的卷设备或物理磁盘句柄</param>
    /// <param name="buffer">接收完整数据的缓冲区</param>
    /// <param name="descriptor">描述信息</param>
    /// <returns>查询是否成功</returns>
    private static unsafe bool TryGetDeviceDescriptor(Kernel32.SafeHFILE hDevice, Span<byte> buffer, out STORAGE_DEVICE_DESCRIPTOR descriptor)
    {
        descriptor = default;
        STORAGE_PROPERTY_QUERY query = new()
        {
            PropertyId = Kernel32.STORAGE_PROPERTY_ID.StorageDeviceProperty,
            QueryType = Kernel32.STORAGE_QUERY_TYPE.PropertyStandardQuery,
        };
        fixed (byte* pBuffer = buffer)
        {
            bool result = Kernel32.DeviceIoControl(hDevice,
                                                   Kernel32.IOControlCode.IOCTL_STORAGE_QUERY_PROPERTY,
                                                   (nint)(&query),
                                                   (uint)sizeof(STORAGE_PROPERTY_QUERY),
                                                   (nint)pBuffer,
                                                   (uint)buffer.Length,
                                                   out uint bytesReturned,
                                                   IntPtr.Zero);
            if (!result || bytesReturned < sizeof(STORAGE_DEVICE_DESCRIPTOR))
            {
                return false;
            }
            descriptor = *(STORAGE_DEVICE_DESCRIPTOR*)pBuffer;
            return true;
        }
    }



    /// <summary>
    /// 获取存储设备的型号。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的物理磁盘句柄</param>
    /// <returns>厂商与产品名，如 <c>Samsung PSSD T7</c>；设备没有提供时为空字符串</returns>
    public static string GetDeviceModel(Kernel32.SafeHFILE hDevice)
    {
        Span<byte> buffer = stackalloc byte[1024];
        if (!TryGetDeviceDescriptor(hDevice, buffer, out STORAGE_DEVICE_DESCRIPTOR descriptor))
        {
            return "";
        }
        string vendor = ReadDescriptorString(buffer, descriptor.VendorIdOffset);
        string product = ReadDescriptorString(buffer, descriptor.ProductIdOffset);
        // 部分控制器驱动在厂商栏填的是接口名，不是厂商
        if (vendor.Equals("NVMe", StringComparison.OrdinalIgnoreCase) || vendor.Equals("ATA", StringComparison.OrdinalIgnoreCase))
        {
            vendor = "";
        }
        return $"{vendor} {product}".Trim();
    }


    /// <summary>
    /// 读取描述信息里以 0 结尾的 ASCII 字符串。
    /// </summary>
    /// <param name="buffer">描述信息的完整数据</param>
    /// <param name="offset">字符串相对数据开头的偏移，0 表示设备没有提供</param>
    private static string ReadDescriptorString(ReadOnlySpan<byte> buffer, uint offset)
    {
        if (offset == 0 || offset >= buffer.Length)
        {
            return "";
        }
        ReadOnlySpan<byte> text = buffer[(int)offset..];
        int end = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end >= 0 ? text[..end] : text).Trim();
    }



    /// <summary>
    /// 获取物理磁盘的总容量。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的物理磁盘句柄</param>
    /// <returns>字节数；没有介质（空读卡器）或查询失败时为 0</returns>
    public static unsafe long GetDeviceSize(Kernel32.SafeHFILE hDevice)
    {
        // DISK_GEOMETRY_EX：24 字节的 DISK_GEOMETRY 之后是 8 字节的总容量，再往后是长度不定的分区信息
        Span<byte> buffer = stackalloc byte[256];
        fixed (byte* pBuffer = buffer)
        {
            bool result = Kernel32.DeviceIoControl(hDevice,
                                                   Kernel32.IOControlCode.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX,
                                                   IntPtr.Zero,
                                                   0,
                                                   (nint)pBuffer,
                                                   (uint)buffer.Length,
                                                   out uint bytesReturned,
                                                   IntPtr.Zero);
            return result && bytesReturned >= 32 ? *(long*)(pBuffer + 24) : 0;
        }
    }



    /// <summary>
    /// 获取卷所在物理磁盘的编号，即 <c>\\.\PhysicalDriveN</c> 里的 N。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的卷设备句柄</param>
    /// <param name="diskNumber">物理磁盘编号</param>
    /// <returns>查询是否成功；跨多块磁盘的卷与光驱返回 false</returns>
    public static unsafe bool TryGetDiskNumber(Kernel32.SafeHFILE hDevice, out uint diskNumber)
    {
        const uint FILE_DEVICE_DISK = 7;
        // STORAGE_DEVICE_NUMBER：DeviceType、DeviceNumber、PartitionNumber
        uint* number = stackalloc uint[3];
        bool result = Kernel32.DeviceIoControl(hDevice,
                                               Kernel32.IOControlCode.IOCTL_STORAGE_GET_DEVICE_NUMBER,
                                               IntPtr.Zero,
                                               0,
                                               (nint)number,
                                               3 * sizeof(uint),
                                               out uint bytesReturned,
                                               IntPtr.Zero);
        diskNumber = number[1];
        return result && bytesReturned >= 3 * sizeof(uint) && number[0] == FILE_DEVICE_DISK;
    }



    /// <summary>
    /// 获取路径所在磁盘的类型：网络位置、可移动存储，或按有无寻道惩罚区分的 SSD / HDD。
    /// </summary>
    /// <param name="path">文件或文件夹路径，可以尚不存在</param>
    /// <returns>识别结果；驱动器不存在、光驱或设备不支持查询时返回 <see cref="DiskMediaType.Unknown"/></returns>
    public static DiskMediaType GetDiskMediaType(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            // 按字面判断网络共享路径，不去访问可能已离线的服务器
            if (IsUncPath(fullPath))
            {
                return DiskMediaType.Network;
            }
            string? root = GetPathRoot(fullPath);
            if (string.IsNullOrWhiteSpace(root))
            {
                return DiskMediaType.Unknown;
            }
            switch ((DriveType)Kernel32.GetDriveType(root))
            {
                case DriveType.Network:
                    return DiskMediaType.Network;
                case DriveType.Removable:
                    return DiskMediaType.Removable;
                case DriveType.Fixed:
                    break;
                default:
                    // 光驱、内存盘、不存在的盘符
                    return DiskMediaType.Unknown;
            }
            string device = GetVolumeDevicePath(fullPath) ?? $@"\\.\{root.TrimEnd('\\')}";
            using Kernel32.SafeHFILE hDevice = Kernel32.CreateFile(device, 0, FileShare.ReadWrite | FileShare.Delete, null, FileMode.Open, 0, HFILE.NULL);
            if (hDevice.IsInvalid)
            {
                return DiskMediaType.Unknown;
            }
            return GetDeviceMediaType(hDevice);
        }
        catch { }
        return DiskMediaType.Unknown;
    }



    /// <summary>
    /// 获取存储设备的类型：USB 设备算可移动存储，其余按有无寻道惩罚区分 SSD / HDD。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的卷设备或物理磁盘句柄</param>
    /// <returns>识别结果；设备不支持查询时返回 <see cref="DiskMediaType.Unknown"/></returns>
    public static unsafe DiskMediaType GetDeviceMediaType(Kernel32.SafeHFILE hDevice)
    {
        // USB 外置硬盘在系统里是「固定磁盘」，与 IsDeviceRemovableOrOnUSB 一致按可移动处理，优先于 SSD / HDD
        if (TryGetBusType(hDevice, out Kernel32.STORAGE_BUS_TYPE busType) && busType == Kernel32.STORAGE_BUS_TYPE.BusTypeUsb)
        {
            return DiskMediaType.Removable;
        }
        return TryGetSeekPenalty(hDevice, out bool incursSeekPenalty) ? (incursSeekPenalty ? DiskMediaType.HDD : DiskMediaType.SSD) : DiskMediaType.Unknown;
    }



    /// <summary>
    /// 查询存储设备有没有寻道惩罚，机械硬盘有、固态硬盘没有。
    /// </summary>
    /// <param name="hDevice">以 0 访问权限打开的卷设备或物理磁盘句柄</param>
    /// <param name="incursSeekPenalty">是否有寻道惩罚</param>
    /// <returns>查询是否成功；很多 USB 硬盘盒不支持</returns>
    private static unsafe bool TryGetSeekPenalty(Kernel32.SafeHFILE hDevice, out bool incursSeekPenalty)
    {
        STORAGE_PROPERTY_QUERY query = new()
        {
            PropertyId = Kernel32.STORAGE_PROPERTY_ID.StorageDeviceSeekPenaltyProperty,
            QueryType = Kernel32.STORAGE_QUERY_TYPE.PropertyStandardQuery,
        };
        DEVICE_SEEK_PENALTY_DESCRIPTOR descriptor = default;
        bool result = Kernel32.DeviceIoControl(hDevice,
                                               Kernel32.IOControlCode.IOCTL_STORAGE_QUERY_PROPERTY,
                                               (nint)(&query),
                                               (uint)sizeof(STORAGE_PROPERTY_QUERY),
                                               (nint)(&descriptor),
                                               (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR),
                                               out uint bytesReturned,
                                               IntPtr.Zero);
        incursSeekPenalty = descriptor.IncursSeekPenalty != 0;
        // 返回的数据至少要覆盖到 IncursSeekPenalty（偏移 8 的 1 字节）
        return result && bytesReturned >= 9;
    }



    /// <summary>
    /// 获取路径所在机械硬盘的标识，用来让同一块硬盘上的读写逐个进行。
    /// </summary>
    /// <param name="path">文件或文件夹路径，可以尚不存在</param>
    /// <returns>同一块硬盘的各个分区相同；不在机械硬盘上时返回 null。
    /// USB 设备没有说明自己是固态硬盘时也算机械硬盘：很多 USB 硬盘盒不支持查询，误判只是改为逐个读写，影响不大</returns>
    public static string? GetRotationalDiskId(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            if (GetDiskMediaType(fullPath) is not (DiskMediaType.HDD or DiskMediaType.Removable))
            {
                return null;
            }
            string device = GetVolumeDevicePath(fullPath) ?? $@"\\.\{GetPathRoot(fullPath)!.TrimEnd('\\')}";
            using Kernel32.SafeHFILE hDevice = Kernel32.CreateFile(device, 0, FileShare.ReadWrite | FileShare.Delete, null, FileMode.Open, 0, HFILE.NULL);
            if (hDevice.IsInvalid || (TryGetSeekPenalty(hDevice, out bool incursSeekPenalty) && !incursSeekPenalty))
            {
                return null;
            }
            return TryGetDiskNumber(hDevice, out uint diskNumber) ? $"PhysicalDrive{diskNumber}" : device;
        }
        catch { }
        return null;
    }



    /// <summary>
    /// 把路径解析为所在卷的设备路径（\\?\Volume{GUID}），挂载到文件夹的卷也能对应到正确的磁盘。
    /// </summary>
    /// <param name="path">文件或文件夹路径，可以尚不存在</param>
    /// <returns>卷设备路径；解析失败时返回 null，由调用方回退到盘符</returns>
    private static string? GetVolumeDevicePath(string path)
    {
        // 安装路径通常还没创建，向上找到最近一级已存在的目录再解析挂载点
        string? dir = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            dir = Path.GetDirectoryName(dir);
        }
        if (string.IsNullOrEmpty(dir)
            || !Kernel32.GetVolumePathName(dir, out string? mountPoint)
            || string.IsNullOrWhiteSpace(mountPoint)
            || !Kernel32.GetVolumeNameForVolumeMountPoint(mountPoint, out string? volumeName)
            || string.IsNullOrWhiteSpace(volumeName))
        {
            return null;
        }
        // 带结尾反斜杠打开的是卷的根目录而不是卷设备，DeviceIoControl 会失败
        return volumeName.TrimEnd('\\');
    }



    /// <summary>
    /// 是否为网络共享路径（\\server\share 或 \\?\UNC\server\share）。
    /// </summary>
    /// <param name="fullPath">完整路径</param>
    /// <returns>是网络共享路径时为 true</returns>
    private static bool IsUncPath(string fullPath)
    {
        if (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // \\?\ 与 \\.\ 开头的是本机设备路径，不是网络共享
        return fullPath.StartsWith(@"\\") && !fullPath.StartsWith(@"\\?\") && !fullPath.StartsWith(@"\\.\");
    }



    private static string? GetPathRoot(string path)
    {
        string? root = Path.GetPathRoot(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(root) && !root.EndsWith('\\'))
        {
            root += '\\';
        }
        return root;
    }


    public static DriveType GetDriveType(string path)
    {
        string? root = GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(root))
        {
            return DriveType.Unknown;
        }
        return (DriveType)Kernel32.GetDriveType(root);
    }



    public static long GetDriveAvailableSpace(string path)
    {
        string? root = GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new DriveNotFoundException($"The path '{path}' does not have a valid root directory.");
        }
        else
        {
            if (!Kernel32.GetDiskFreeSpaceEx(root, out ulong freeBytesAvailable, out ulong totalNumberOfBytes, out ulong totalNumberOfFreeBytes))
            {
                Kernel32.GetLastError().ThrowIfFailed($"Failed to get disk free space information for path '{path}'.");
            }
            return (long)freeBytesAvailable;
        }
    }


    public static string? GetDriveFormat(string path)
    {
        string? root = GetPathRoot(path);
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }
        else
        {
            if (!Kernel32.GetVolumeInformation(root, out string? volumeName, out uint volumeSerialNumber, out uint maximumComponentLength, out Kernel32.FileSystemFlags fileSystemFlags, out string? fileSystemName))
            {
                Kernel32.GetLastError().ThrowIfFailed($"Failed to get volume information for path '{path}'.");
            }
            return fileSystemName;
        }
    }



    [StructLayout(LayoutKind.Sequential)]
    internal struct STORAGE_PROPERTY_QUERY
    {
        public Kernel32.STORAGE_PROPERTY_ID PropertyId;
        public Kernel32.STORAGE_QUERY_TYPE QueryType;
        public byte AdditionalParameters;
    }


    [StructLayout(LayoutKind.Sequential)]
    internal struct STORAGE_DEVICE_DESCRIPTOR
    {
        public uint Version;
        public uint Size;
        public byte DeviceType;
        public byte DeviceTypeModifier;
        public byte RemovableMedia;
        public byte CommandQueueing;
        public uint VendorIdOffset;
        public uint ProductIdOffset;
        public uint ProductRevisionOffset;
        public uint SerialNumberOffset;
        public Kernel32.STORAGE_BUS_TYPE BusType;
        public uint RawPropertiesLength;
    }


    [StructLayout(LayoutKind.Sequential)]
    internal struct DEVICE_SEEK_PENALTY_DESCRIPTOR
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

}
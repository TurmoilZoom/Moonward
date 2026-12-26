using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Vanara.PInvoke;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 识别同一游戏的几个区服通过硬链接共用的文件：同一份数据在磁盘上只有一份，文件 ID 相同。
/// </summary>
internal static partial class LanTransferHardLink
{

    private const int BufferSize = 64 << 10;

    private const int FileIdExtdDirectoryInfo = 19;

    private const int VolumeIdLength = sizeof(ulong);

    private const int FileIdLength = 16;

    /// <summary>原神国服（含 B 服）与国际服的数据文件夹名不同，里面的文件大多相同。</summary>
    private static readonly string[] GenshinDataFolders = ["YuanShen_Data", "GenshinImpact_Data"];

    /// <summary>游戏运行时自己写入的文件夹，不与其他区服共用，否则会互相影响。</summary>
    private static readonly string[] RuntimeFolders = ["Persistent", "webCaches"];


    /// <summary>
    /// 取一个文件夹里各个文件的标识，标识相同的就是同一份数据。
    /// 随目录项一起读取，不用逐个打开文件，几万个文件也只要约 0.1 秒。
    /// </summary>
    /// <param name="folder">文件夹的完整路径，不包括子文件夹。</param>
    /// <returns>文件名到标识的映射。读不到时为空，例如磁盘格式不支持，这种磁盘也没有硬链接。</returns>
    public static unsafe Dictionary<string, string> GetLinkIds(string folder)
    {
        Dictionary<string, string> ids = new(StringComparer.Ordinal);
        using SafeFileHandle handle = OpenFolder(folder);
        if (handle.IsInvalid || GetVolumeId(handle) is not ulong volume)
        {
            return ids;
        }
        Span<byte> key = stackalloc byte[VolumeIdLength + FileIdLength];
        BinaryPrimitives.WriteUInt64LittleEndian(key, volume);
        byte[] buffer = new byte[BufferSize];
        fixed (byte* pointer = buffer)
        {
            while (GetFileInformationByHandleEx(handle, FileIdExtdDirectoryInfo, pointer, BufferSize))
            {
                // FILE_ID_EXTD_DIR_INFO：NextEntryOffset 0、FileAttributes 56、FileNameLength 60、FileId 72、FileName 88
                int offset = 0, next;
                do
                {
                    ReadOnlySpan<byte> entry = buffer.AsSpan(offset);
                    next = BinaryPrimitives.ReadInt32LittleEndian(entry);
                    if (((FileAttributes)BinaryPrimitives.ReadInt32LittleEndian(entry[56..]) & FileAttributes.Directory) == 0)
                    {
                        int nameLength = BinaryPrimitives.ReadInt32LittleEndian(entry[60..]);
                        entry.Slice(72, FileIdLength).CopyTo(key[VolumeIdLength..]);
                        // 要发给对方，取摘要：短一些，也不暴露磁盘的序列号
                        ids[new string(MemoryMarshal.Cast<byte, char>(entry.Slice(88, nameLength)))] = Convert.ToHexString(SHA256.HashData(key), 0, 8);
                    }
                    offset += next;
                }
                while (next != 0);
            }
        }
        return ids;
    }


    /// <summary>
    /// 读取一个文件的标识、大小，以及有几个硬链接指向它。
    /// </summary>
    /// <returns>文件不存在或打不开时为 <see langword="false"/>。</returns>
    public static bool TryGetFileInfo(string path, [NotNullWhen(true)] out string? id, out uint links, out long size)
    {
        id = null;
        links = 0;
        size = 0;
        try
        {
            using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var standard = Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_STANDARD_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileStandardInfo);
            var fileId = Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_ID_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileIdInfo);
            id = Convert.ToHexString(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref fileId, 1)));
            links = standard.NumberOfLinks;
            size = standard.EndOfFile;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }


    /// <summary>
    /// 一个文件在同一游戏另一个区服里的位置。
    /// </summary>
    /// <param name="folder">另一个区服的目录。</param>
    /// <param name="relativePath">以 <c>/</c> 分隔的相对路径。</param>
    /// <returns>可能有的完整路径，不检查文件是否存在；游戏运行时写入的文件不能共用，返回空列表。</returns>
    public static List<string> GetPathsInOtherServer(string folder, string relativePath)
    {
        string[] segments = relativePath.Split('/');
        if (segments.SkipLast(1).Any(x => RuntimeFolders.Contains(x, StringComparer.OrdinalIgnoreCase)))
        {
            return [];
        }
        List<string> paths = [];
        string[] names = segments.Length > 1 && GenshinDataFolders.Contains(segments[0], StringComparer.OrdinalIgnoreCase) ? GenshinDataFolders : [segments[0]];
        foreach (string name in names)
        {
            segments[0] = name;
            if (LanTransferPath.TryResolve(folder, string.Join('/', segments), out string path))
            {
                paths.Add(path);
            }
        }
        return paths;
    }


    private static SafeFileHandle OpenFolder(string folder)
    {
        const uint FILE_LIST_DIRECTORY = 0x0001, FILE_SHARE_ALL = 0x0007, OPEN_EXISTING = 3, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        // 超过传统长度限制的路径要加前缀才能打开
        string path = folder.Length < 248 || folder.StartsWith(@"\\", StringComparison.Ordinal) ? folder : @"\\?\" + folder;
        return CreateFile(path, FILE_LIST_DIRECTORY, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
    }


    private static ulong? GetVolumeId(SafeFileHandle handle)
    {
        try
        {
            return Kernel32.GetFileInformationByHandleEx<Kernel32.FILE_ID_INFO>(handle, Kernel32.FILE_INFO_BY_HANDLE_CLASS.FileIdInfo).VolumeSerialNumber;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }


    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int fileInformationClass, byte* buffer, uint bufferSize);

}

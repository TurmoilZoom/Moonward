using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Starward.Features.GameSelector;

/// <summary>
/// 统计若干游戏目录的文件大小，并按文件 ID 找出通过硬链接共用的数据。
/// 用目录句柄的 FileIdExtdDirectoryInfo 枚举，文件 ID 随目录项一起返回，不必逐个打开文件：
/// 本机 6 个区服约 4.7 万个文件，逐个打开读 ID 约 5.4 秒，按目录枚举约 0.1 秒，结果一致。
/// </summary>
internal static partial class InstalledGameScanner
{


    /// <summary>
    /// 一次读取的目录项缓冲区大小
    /// </summary>
    private const int BufferSize = 64 * 1024;

    private const int FileIdExtdDirectoryInfo = 19;

    private const uint FILE_LIST_DIRECTORY = 0x0001;
    private const uint FILE_SHARE_ALL = 0x0001 | 0x0002 | 0x0004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

    private const int ERROR_NO_MORE_FILES = 18;


    /// <summary>
    /// 同一卷上的一份文件数据
    /// </summary>
    /// <param name="Volume">卷在 <see cref="InstalledGameScanResult.Volumes"/> 中的序号</param>
    /// <param name="Low">128 位文件 ID 的低 64 位</param>
    /// <param name="High">128 位文件 ID 的高 64 位</param>
    private readonly record struct FileKey(int Volume, ulong Low, ulong High);


    /// <summary>
    /// 一份文件数据的大小，以及引用它的目录（按目录序号置位）
    /// </summary>
    private struct FileEntry
    {
        public long Size;
        public ulong FolderMask;
    }



    /// <summary>
    /// 统计各目录的大小与共用情况。要遍历全部文件，调用方应放到后台线程。
    /// </summary>
    /// <param name="folders">互不相同的游戏目录（完整路径），最多 64 个，超出的不统计共用关系</param>
    /// <param name="cancellationToken">取消统计</param>
    /// <returns>与 <paramref name="folders"/> 一一对应的统计结果</returns>
    /// <exception cref="OperationCanceledException">已取消</exception>
    public static InstalledGameScanResult Scan(IReadOnlyList<string> folders, CancellationToken cancellationToken = default)
    {
        var result = new InstalledGameScanResult(folders.Count);
        var files = new Dictionary<FileKey, FileEntry>();
        byte[] buffer = new byte[BufferSize];
        for (int i = 0; i < folders.Count; i++)
        {
            string root = (Path.GetPathRoot(folders[i]) ?? folders[i]).ToUpperInvariant();
            int volume = result.Volumes.IndexOf(root);
            if (volume < 0)
            {
                volume = result.Volumes.Count;
                result.Volumes.Add(root);
            }
            ulong mask = i < 64 ? 1UL << i : 0;
            result.TotalBytes[i] = ScanFolder(folders[i], volume, mask, files, buffer, result, cancellationToken);
        }

        foreach ((FileKey key, FileEntry entry) in files)
        {
            result.UniqueBytes += entry.Size;
            if (BitOperations.PopCount(entry.FolderMask) < 2)
            {
                continue;
            }
            ulong rest = entry.FolderMask;
            while (rest != 0)
            {
                int index = BitOperations.TrailingZeroCount(rest);
                rest &= rest - 1;
                result.SharedBytes[index] += entry.Size;
                result.PartnerMasks[index] |= entry.FolderMask & ~(1UL << index);
            }
        }
        return result;
    }



    /// <summary>
    /// 递归统计一个游戏目录。不进入符号链接与挂载点，也不计入符号链接文件，避免绕回自身或算到别的卷。
    /// </summary>
    /// <param name="folder">游戏目录</param>
    /// <param name="volume">所在卷的序号</param>
    /// <param name="mask">本目录的置位，为 0 时只计大小不参与共用判断</param>
    /// <param name="files">全部目录共用的文件数据表</param>
    /// <param name="buffer">目录项缓冲区</param>
    /// <param name="result">文件系统不支持文件 ID 时，把这部分大小直接计入不重复的占用</param>
    /// <param name="cancellationToken">取消统计</param>
    /// <returns>目录内全部文件的大小之和，同一份数据的多个名字分别计入</returns>
    private static unsafe long ScanFolder(string folder, int volume, ulong mask, Dictionary<FileKey, FileEntry> files, byte[] buffer, InstalledGameScanResult result, CancellationToken cancellationToken)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.TryPop(out string? directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SafeFileHandle handle = CreateFile(ToExtendedPath(directory), FILE_LIST_DIRECTORY, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
            if (handle.IsInvalid)
            {
                // 没有权限或已被删除的子目录跳过
                continue;
            }
            bool first = true;
            fixed (byte* pointer = buffer)
            {
                while (GetFileInformationByHandleEx(handle, FileIdExtdDirectoryInfo, pointer, (uint)buffer.Length))
                {
                    first = false;
                    total += ParseEntries(buffer, directory, volume, mask, files, stack);
                }
            }
            if (first && Marshal.GetLastPInvokeError() != ERROR_NO_MORE_FILES)
            {
                // FAT32、exFAT 等不支持文件 ID 的文件系统，本来也不能创建硬链接，按普通方式统计这一层
                total += ScanDirectoryWithoutFileId(directory, stack, result);
            }
        }
        return total;
    }



    /// <summary>
    /// 解析一批 FILE_ID_EXTD_DIR_INFO 目录项：子目录压栈，文件按文件 ID 记录。
    /// 结构偏移：NextEntryOffset 0、EndOfFile 40、FileAttributes 56、FileNameLength 60、FileId 72（16 字节）、FileName 88。
    /// </summary>
    /// <param name="buffer">GetFileInformationByHandleEx 填好的缓冲区</param>
    /// <param name="directory">目录项所在目录</param>
    /// <param name="volume">所在卷的序号</param>
    /// <param name="mask">本目录的置位</param>
    /// <param name="files">文件数据表</param>
    /// <param name="stack">待遍历的子目录</param>
    /// <returns>这批目录项中文件的大小之和</returns>
    private static long ParseEntries(byte[] buffer, string directory, int volume, ulong mask, Dictionary<FileKey, FileEntry> files, Stack<string> stack)
    {
        long total = 0;
        int offset = 0;
        while (true)
        {
            ReadOnlySpan<byte> entry = buffer.AsSpan(offset);
            uint next = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            uint attributes = BinaryPrimitives.ReadUInt32LittleEndian(entry[56..]);
            if ((attributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0)
            {
                if ((attributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
                {
                    int nameLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[60..]);
                    ReadOnlySpan<char> name = MemoryMarshal.Cast<byte, char>(entry.Slice(88, nameLength));
                    if (name is not "." and not "..")
                    {
                        stack.Push(Path.Join(directory, name));
                    }
                }
                else
                {
                    long size = BinaryPrimitives.ReadInt64LittleEndian(entry[40..]);
                    var key = new FileKey(volume, BinaryPrimitives.ReadUInt64LittleEndian(entry[72..]), BinaryPrimitives.ReadUInt64LittleEndian(entry[80..]));
                    ref FileEntry value = ref CollectionsMarshal.GetValueRefOrAddDefault(files, key, out _);
                    value.Size = size;
                    value.FolderMask |= mask;
                    total += size;
                }
            }
            if (next == 0)
            {
                return total;
            }
            offset += (int)next;
        }
    }



    /// <summary>
    /// 不读文件 ID 统计一层目录，文件都视为不与其他目录共用。
    /// </summary>
    /// <param name="directory">目录</param>
    /// <param name="stack">待遍历的子目录</param>
    /// <param name="result">把文件大小计入不重复的占用</param>
    /// <returns>这一层文件的大小之和</returns>
    private static long ScanDirectoryWithoutFileId(string directory, Stack<string> stack, InstalledGameScanResult result)
    {
        long total = 0;
        try
        {
            foreach (FileSystemInfo info in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }
                if (info is DirectoryInfo)
                {
                    stack.Push(info.FullName);
                }
                else if (info is FileInfo file)
                {
                    total += file.Length;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        result.UniqueBytes += total;
        return total;
    }



    /// <summary>
    /// 超过传统长度限制的路径加上 \\?\ 前缀，CreateFileW 才能打开。
    /// </summary>
    /// <param name="path">完整路径</param>
    /// <returns>可以直接传给 CreateFileW 的路径</returns>
    private static string ToExtendedPath(string path)
    {
        if (path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\?\UNC\" + path[2..];
        }
        return @"\\?\" + path;
    }



    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int fileInformationClass, byte* buffer, uint bufferSize);


}



/// <summary>
/// <see cref="InstalledGameScanner.Scan"/> 的结果，数组与传入的目录一一对应
/// </summary>
internal sealed class InstalledGameScanResult
{

    public InstalledGameScanResult(int count)
    {
        TotalBytes = new long[count];
        SharedBytes = new long[count];
        PartnerMasks = new ulong[count];
    }

    /// <summary>
    /// 各目录内全部文件的大小之和（资源管理器显示的大小），同一份数据的多个名字分别计入
    /// </summary>
    public long[] TotalBytes { get; }

    /// <summary>
    /// 各目录中同时被其他目录引用的数据量，即通过硬链接与其他区服共用的部分
    /// </summary>
    public long[] SharedBytes { get; }

    /// <summary>
    /// 与各目录共用数据的其他目录，按目录序号置位
    /// </summary>
    public ulong[] PartnerMasks { get; }

    /// <summary>
    /// 全部目录实际占用的空间，同一份数据只计一次
    /// </summary>
    public long UniqueBytes { get; set; }

    /// <summary>
    /// 涉及的卷（大写的根目录，如 D:\）
    /// </summary>
    public List<string> Volumes { get; } = new();

}

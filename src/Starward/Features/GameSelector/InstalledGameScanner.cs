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
/// 同一游戏的多个区服在同一卷上时，还按相对路径配对，估算改为硬链接后能节省多少（<see cref="InstalledGameScanResult.LinkablePairs"/>）。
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
    /// 游戏目录中某个相对路径上的文件
    /// </summary>
    /// <param name="Size">文件大小</param>
    /// <param name="Key">文件数据</param>
    private readonly record struct PathEntry(long Size, FileKey Key);


    /// <summary>
    /// 原神国服（含 B 服）与国际服的数据目录名不同，硬链接安装时按对方的目录名对应（与 RPC 修复时的对应方式一致），配对前归一成同一个名字
    /// </summary>
    private static readonly string[] GenshinDataFolderNames = ["YuanShen_Data", "GenshinImpact_Data"];

    /// <summary>
    /// 不参与配对的目录名：游戏自己写入的热更资源与网页缓存，修复时不会被链接，计入会高估可节省的空间
    /// </summary>
    private static readonly string[] UnlinkableFolderNames = ["Persistent", "webCaches"];



    /// <summary>
    /// 统计各目录的大小与共用情况。要遍历全部文件，调用方应放到后台线程。
    /// </summary>
    /// <param name="folders">互不相同的游戏目录（完整路径），最多 64 个，超出的不统计共用关系</param>
    /// <param name="linkGroups">与 <paramref name="folders"/> 一一对应的分组（同一游戏），同组且在同一卷上的目录之间估算还能通过硬链接节省多少；
    /// 不支持硬链接的目录为 <see langword="null"/>；整个参数为 <see langword="null"/> 时不估算</param>
    /// <param name="cancellationToken">取消统计</param>
    /// <returns>与 <paramref name="folders"/> 一一对应的统计结果</returns>
    /// <exception cref="OperationCanceledException">已取消</exception>
    public static InstalledGameScanResult Scan(IReadOnlyList<string> folders, IReadOnlyList<string?>? linkGroups = null, CancellationToken cancellationToken = default)
    {
        var result = new InstalledGameScanResult(folders.Count);
        var files = new Dictionary<FileKey, FileEntry>();
        byte[] buffer = new byte[BufferSize];
        int[] volumes = new int[folders.Count];
        for (int i = 0; i < folders.Count; i++)
        {
            string root = (Path.GetPathRoot(folders[i]) ?? folders[i]).ToUpperInvariant();
            int volume = result.Volumes.IndexOf(root);
            if (volume < 0)
            {
                volume = result.Volumes.Count;
                result.Volumes.Add(root);
            }
            volumes[i] = volume;
        }
        // 只有同组、同卷还有别的目录时才记相对路径，其余目录不多花内存
        var paths = new Dictionary<string, PathEntry>?[folders.Count];
        for (int i = 0; i < folders.Count; i++)
        {
            string? group = linkGroups is not null && i < linkGroups.Count ? linkGroups[i] : null;
            if (group is null)
            {
                continue;
            }
            for (int j = 0; j < folders.Count; j++)
            {
                if (j != i && volumes[j] == volumes[i] && j < linkGroups!.Count && linkGroups[j] == group)
                {
                    paths[i] = new Dictionary<string, PathEntry>(StringComparer.OrdinalIgnoreCase);
                    break;
                }
            }
        }
        for (int i = 0; i < folders.Count; i++)
        {
            ulong mask = i < 64 ? 1UL << i : 0;
            result.TotalBytes[i] = ScanFolder(folders[i], volumes[i], mask, files, paths[i], buffer, result, cancellationToken);
        }

        for (int i = 0; i < folders.Count; i++)
        {
            for (int j = i + 1; j < folders.Count; j++)
            {
                if (paths[i] is { } first && paths[j] is { } second && linkGroups![i] == linkGroups[j] && volumes[i] == volumes[j])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    result.LinkablePairs.Add(new InstalledGameLinkablePair(i, j, GetLinkableBytes(first, second)));
                }
            }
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
    /// 两个游戏目录中相对路径相同、大小相同、但还不是同一份数据的文件大小之和，即改为硬链接后最多能节省的空间。
    /// 大小相同不代表内容相同，修复时还会按清单校验，所以这只是估算。
    /// </summary>
    /// <param name="first">一个目录的相对路径表</param>
    /// <param name="second">另一个目录的相对路径表</param>
    /// <returns>字节数</returns>
    private static long GetLinkableBytes(Dictionary<string, PathEntry> first, Dictionary<string, PathEntry> second)
    {
        (Dictionary<string, PathEntry> small, Dictionary<string, PathEntry> large) = first.Count <= second.Count ? (first, second) : (second, first);
        long bytes = 0;
        foreach ((string path, PathEntry entry) in small)
        {
            if (entry.Size > 0 && large.TryGetValue(path, out PathEntry other) && other.Size == entry.Size && other.Key != entry.Key)
            {
                bytes += entry.Size;
            }
        }
        return bytes;
    }



    /// <summary>
    /// 子目录相对于游戏目录的路径，用作配对的键：原神的数据目录名归一，热更与缓存目录不参与配对。
    /// </summary>
    /// <param name="folder">游戏目录</param>
    /// <param name="directory">游戏目录或其中的子目录</param>
    /// <returns>相对路径，游戏目录本身为空串；不参与配对时为 <see langword="null"/></returns>
    private static string? GetRelativeKey(string folder, string directory)
    {
        if (directory.Length <= folder.Length)
        {
            return "";
        }
        // 游戏装在盘符根目录时 folder 自带末尾分隔符
        int prefix = Path.EndsInDirectorySeparator(folder) ? folder.Length : folder.Length + 1;
        string relative = directory[prefix..];
        foreach (string segment in relative.Split(Path.DirectorySeparatorChar))
        {
            if (Array.Exists(UnlinkableFolderNames, x => x.Equals(segment, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
        }
        foreach (string name in GenshinDataFolderNames)
        {
            if (relative.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (relative.Length == name.Length || relative[name.Length] == Path.DirectorySeparatorChar))
            {
                return "*_Data" + relative[name.Length..];
            }
        }
        return relative;
    }



    /// <summary>
    /// 递归统计一个游戏目录。不进入符号链接与挂载点，也不计入符号链接文件，避免绕回自身或算到别的卷。
    /// </summary>
    /// <param name="folder">游戏目录</param>
    /// <param name="volume">所在卷的序号</param>
    /// <param name="mask">本目录的置位，为 0 时只计大小不参与共用判断</param>
    /// <param name="files">全部目录共用的文件数据表</param>
    /// <param name="paths">本目录的相对路径表，不估算硬链接时为 <see langword="null"/></param>
    /// <param name="buffer">目录项缓冲区</param>
    /// <param name="result">文件系统不支持文件 ID 时，把这部分大小直接计入不重复的占用</param>
    /// <param name="cancellationToken">取消统计</param>
    /// <returns>目录内全部文件的大小之和，同一份数据的多个名字分别计入</returns>
    private static unsafe long ScanFolder(string folder, int volume, ulong mask, Dictionary<FileKey, FileEntry> files, Dictionary<string, PathEntry>? paths, byte[] buffer, InstalledGameScanResult result, CancellationToken cancellationToken)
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
            string? relative = paths is null ? null : GetRelativeKey(folder, directory);
            bool first = true;
            fixed (byte* pointer = buffer)
            {
                while (GetFileInformationByHandleEx(handle, FileIdExtdDirectoryInfo, pointer, (uint)buffer.Length))
                {
                    first = false;
                    total += ParseEntries(buffer, directory, volume, mask, files, relative is null ? null : paths, relative, stack);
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
    /// <param name="paths">游戏目录的相对路径表，不记录时为 <see langword="null"/></param>
    /// <param name="relative">目录项所在目录的相对路径键（见 <see cref="GetRelativeKey"/>）</param>
    /// <param name="stack">待遍历的子目录</param>
    /// <returns>这批目录项中文件的大小之和</returns>
    private static long ParseEntries(byte[] buffer, string directory, int volume, ulong mask, Dictionary<FileKey, FileEntry> files, Dictionary<string, PathEntry>? paths, string? relative, Stack<string> stack)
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
                    if (paths is not null)
                    {
                        int nameLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[60..]);
                        ReadOnlySpan<char> name = MemoryMarshal.Cast<byte, char>(entry.Slice(88, nameLength));
                        paths[Path.Join(relative, name)] = new PathEntry(size, key);
                    }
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

    /// <summary>
    /// 同组、同卷的每一对目录还能通过硬链接节省的空间
    /// </summary>
    public List<InstalledGameLinkablePair> LinkablePairs { get; } = new();


    /// <summary>
    /// 两个目录之间还能通过硬链接节省的空间
    /// </summary>
    /// <param name="first">目录序号</param>
    /// <param name="second">另一个目录序号</param>
    /// <returns>字节数；这两个目录没有估算（不同组、不同卷）时为 0</returns>
    public long GetLinkableBytes(int first, int second)
    {
        foreach (InstalledGameLinkablePair pair in LinkablePairs)
        {
            if ((pair.First == first && pair.Second == second) || (pair.First == second && pair.Second == first))
            {
                return pair.Bytes;
            }
        }
        return 0;
    }

}



/// <summary>
/// 一对游戏目录中相对路径相同、大小相同、但还不是同一份数据的文件大小之和
/// </summary>
/// <param name="First">目录序号</param>
/// <param name="Second">另一个目录序号</param>
/// <param name="Bytes">字节数</param>
internal readonly record struct InstalledGameLinkablePair(int First, int Second, long Bytes);

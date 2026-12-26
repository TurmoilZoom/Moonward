using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 列出一项内容里要发送的文件。
/// </summary>
internal static class LanTransferScanner
{

    /// <summary>
    /// 发送游戏时跳过的文件夹：网页缓存（里面有抽卡链接和登录状态）、账号 SDK 缓存、按 UID 保存的本地数据、日志、截图和相册。
    /// 都由游戏在运行时生成，不在官方的文件清单里；加新的名字前先在各游戏的 <c>pkg_version</c> 里确认，
    /// 例如 <c>APMCrashReporter</c> 看着像日志，其实是游戏自带的程序。
    /// </summary>
    private static readonly HashSet<string> ExcludedGameFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "webCaches", "SDKCaches", "LocalStorage", "LogDir", "log", "ScreenShot", "ScreenShots", "PhotoAlbum",
        // 下载更新时的临时文件夹
        "staging",
    };

    /// <summary>
    /// 只在游戏的运行数据文件夹 <c>Persistent</c> 下跳过的文件夹，原神在别处有同名的游戏文件：
    /// <c>astrolabe</c> 和 <c>Sophon</c> 是等待上报的日志和设备标识，<c>PhData</c> 和 <c>PhotoTempAlbum</c> 是按 UID 保存的照片。
    /// </summary>
    private static readonly HashSet<string> ExcludedPersistentFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "astrolabe", "Sophon", "PhData", "PhotoTempAlbum",
    };

    private const string PersistentFolderName = "Persistent";

    /// <summary>崩溃报告，里面有带 Windows 用户名的路径。</summary>
    private const string CrashReportFileName = "Crash.zip";

    private static readonly HashSet<string> ExcludedSystemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information",
    };


    /// <summary>
    /// 列出文件。不跟随符号链接和目录联接，免得发送到选中的文件夹之外的内容，或者绕圈。
    /// </summary>
    /// <param name="kind">内容种类，<see cref="LanTransferItemKind.Game"/> 时跳过账号相关的缓存和日志，并给出文件的标识。</param>
    /// <param name="path">文件，或文件夹的完整路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>文件列表，读不到的只计数。</returns>
    /// <exception cref="IOException"><paramref name="path"/> 不存在或读取失败。</exception>
    /// <exception cref="UnauthorizedAccessException">没有读取 <paramref name="path"/> 的权限。</exception>
    public static LanTransferFileList Scan(LanTransferItemKind kind, string path, CancellationToken cancellationToken = default)
    {
        var list = new LanTransferFileList();
        if (kind is LanTransferItemKind.File)
        {
            var file = new FileInfo(path);
            // 文件不存在时 Length 会抛 FileNotFoundException
            list.Files.Add(new LanTransferFile { Path = file.Name, Size = file.Length, ModifiedTime = file.LastWriteTimeUtc.Ticks });
            return list;
        }

        var folders = new Stack<(DirectoryInfo Folder, string RelativePath)>();
        folders.Push((new DirectoryInfo(path), ""));
        while (folders.TryPop(out (DirectoryInfo Folder, string RelativePath) current))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool empty = true;
            Dictionary<string, string>? linkIds = kind is LanTransferItemKind.Game ? LanTransferHardLink.GetLinkIds(current.Folder.FullName) : null;
            try
            {
                foreach (FileSystemInfo info in current.Folder.EnumerateFileSystemInfos())
                {
                    empty = false;
                    bool isFolder = (info.Attributes & FileAttributes.Directory) != 0;
                    if (IsExcluded(kind, info.Name, isFolder, current.Folder.Name))
                    {
                        continue;
                    }
                    // 网盘的占位文件也带 ReparsePoint 标记，要看是不是真的链接
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0 && info.LinkTarget is not null)
                    {
                        continue;
                    }
                    if (!LanTransferPath.IsValidName(info.Name))
                    {
                        // 对方创建不了这种名字的文件，发过去也会被拒绝
                        list.InaccessibleCount++;
                        continue;
                    }
                    string relativePath = current.RelativePath.Length == 0 ? info.Name : $"{current.RelativePath}/{info.Name}";
                    if (isFolder)
                    {
                        folders.Push(((DirectoryInfo)info, relativePath));
                    }
                    else
                    {
                        list.Files.Add(new LanTransferFile
                        {
                            Path = relativePath,
                            Size = ((FileInfo)info).Length,
                            ModifiedTime = info.LastWriteTimeUtc.Ticks,
                            LinkId = linkIds?.GetValueOrDefault(info.Name),
                        });
                    }
                }
            }
            catch (Exception ex) when (current.RelativePath.Length > 0 && ex is IOException or UnauthorizedAccessException)
            {
                list.InaccessibleCount++;
                continue;
            }
            if (empty && current.RelativePath.Length > 0)
            {
                list.Files.Add(new LanTransferFile { Path = current.RelativePath, IsFolder = true });
            }
        }
        return list;
    }


    private static bool IsExcluded(LanTransferItemKind kind, string name, bool isFolder, string parentName)
    {
        bool isGame = kind is LanTransferItemKind.Game;
        if (isFolder)
        {
            return ExcludedSystemFolders.Contains(name)
                || (isGame && ExcludedGameFolders.Contains(name))
                || (isGame && ExcludedPersistentFolders.Contains(name) && string.Equals(parentName, PersistentFolderName, StringComparison.OrdinalIgnoreCase));
        }
        // 没收完的临时文件，以及安装、更新游戏时没下载完的文件
        return name.EndsWith(LanTransferPath.PartialExtension, StringComparison.OrdinalIgnoreCase)
            || (isGame && (name.EndsWith("_tmp", StringComparison.OrdinalIgnoreCase) || IsLog(name)));
    }


    /// <summary>
    /// 是否是日志或崩溃报告，官方的文件清单里没有这样的名字。日志的备份是 <c>*.log.bak</c>。
    /// </summary>
    private static bool IsLog(string name)
    {
        return name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".log.", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, CrashReportFileName, StringComparison.OrdinalIgnoreCase);
    }

}

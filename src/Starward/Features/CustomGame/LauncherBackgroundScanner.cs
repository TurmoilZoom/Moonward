using Microsoft.Win32;
using Starward.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.CustomGame;

/// <summary>
/// 从某个游戏启动器自己的目录里找封面（静态 KV 图与动态封面视频）。
/// <para>
/// 只扫这个启动器的目录，不做全盘 / 全 AppData 搜索：扫描范围由
/// <see cref="KnownGameProfiles"/> 的资料加上启动器安装根目录决定，结果可控、也不会误收别的软件素材。
/// </para>
/// <para>
/// 不依赖启动器私有接口：文件内容按 magic 判定类型而不是看扩展名。蓝色星原的动态封面存成
/// <c>video_*.dat</c>（内含 MP4），鸣潮（Kuro / KRLauncher）的封面来自内嵌 Edge WebView 的
/// <c>Cache_Data\f_0000xx</c>（无扩展名）。
/// </para>
/// </summary>
public static partial class LauncherBackgroundScanner
{

    /// <summary>
    /// 启动器目录下的常见素材目录名（大小写不敏感）。<c>Cache_Data</c> 是 Chromium / Edge WebView 的磁盘缓存。
    /// </summary>
    private static readonly string[] CacheFolderNames =
    [
        "MediaCache", "media_cache", "Cache", "cache", "webcache", "WebCache",
        "Cache_Data", "bg", "background", "Backgrounds",
    ];


    /// <summary>背景文件名关键词，命中任一即视为候选。</summary>
    private static readonly string[] FileNameKeywords = ["bg", "background", "splash", "login", "kv", "poster", "video", "cover", "banner"];


    /// <summary>图片最小体积：太小的基本都是 logo、图标、按钮。</summary>
    private const long MinImageBytes = 96 * 1024;


    /// <summary>视频最小体积：动态封面一般几百 KB 以上。</summary>
    private const long MinVideoBytes = 512 * 1024;


    /// <summary>单个候选最多返回的数量。</summary>
    private const int MaxCandidates = 60;


    /// <summary>候选图的最小宽度：启动器 KV / 登录背景都是宽幅大图。</summary>
    private const int MinImageWidth = 640;


    /// <summary>候选图的最小宽高比：背景是横图，竖图多是角色立绘。</summary>
    private const double MinAspectRatio = 1.2;


    /// <summary>目录递归的最大层数，避免在大目录里扫太久。</summary>
    private const int MaxDepth = 5;


    /// <summary>
    /// 扫描指定游戏 / 启动器目录里的封面，动态封面在前，同类按最后写入时间倒序。
    /// </summary>
    /// <param name="exePath">用户选中的 exe（或其所在目录）。为空时返回空列表。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>候选封面列表。</returns>
    public static Task<List<LauncherBackgroundCandidate>> ScanForGameAsync(string? exePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return new List<LauncherBackgroundCandidate>();
            }
            KnownGameProfile? profile = KnownGameProfiles.Match(exePath);
            string root = KnownGameProfiles.GetInstallRoot(exePath);
            string launcherName = profile?.Name ?? Path.GetFileName(root);
            var result = new List<LauncherBackgroundCandidate>();
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1) 资料里写明的素材目录（如蓝色星原 <安装根>\AppData\MediaCache、鸣潮 %APPDATA%\KRLauncher\…\Cache_Data）
            foreach (string folder in KnownGameProfiles.GetBackgroundFolders(exePath))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                CollectFrom(folder, launcherName, trustAllFiles: true, result, seenFiles, cancellationToken);
            }

            // 2) 启动器安装根目录下名字像素材的目录（只在这个根目录内部，不再向上或向外扩）
            foreach (string folder in EnumerateCacheFolders(root))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                bool browserCache = Path.GetFileName(folder).Equals("Cache_Data", StringComparison.OrdinalIgnoreCase);
                CollectFrom(folder, launcherName, browserCache, result, seenFiles, cancellationToken);
            }

            return result.OrderBy(x => x.IsVideo ? 0 : 1)
                         .ThenByDescending(x => x.LastWriteTime)
                         .Take(MaxCandidates)
                         .ToList();
        }, cancellationToken);
    }



    /// <summary>
    /// 在启动器安装根目录下找素材目录：本层的常见缓存名，以及 <c>AppData\MediaCache</c>、
    /// <c>&lt;版本号&gt;\Assets\GameIcons</c> 这类固定布局。
    /// </summary>
    /// <param name="root">安装根目录。</param>
    /// <returns>存在的素材目录。</returns>
    private static IEnumerable<string> EnumerateCacheFolders(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            yield break;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string sub in (string[])["", "AppData", "data"])
        {
            foreach (string cacheName in CacheFolderNames)
            {
                string folder = sub.Length == 0 ? Path.Join(root, cacheName) : Path.Join(root, sub, cacheName);
                if (Directory.Exists(folder) && seen.Add(folder))
                {
                    yield return folder;
                }
            }
        }
        // 只往下一层看：<安装根>\<版本号或产品>\<缓存名>，Electron / WPF 启动器常见这种布局
        foreach (string child in SafeEnumerateDirectories(root))
        {
            foreach (string cacheName in CacheFolderNames)
            {
                string folder = Path.Join(child, cacheName);
                if (Directory.Exists(folder) && seen.Add(folder))
                {
                    yield return folder;
                }
            }
        }
    }



    /// <summary>
    /// 收集一个目录里的封面（不递归，递归由调用方按需展开到子目录）。
    /// </summary>
    /// <param name="folder">目录。</param>
    /// <param name="launcherName">启动器显示名。</param>
    /// <param name="trustAllFiles">是否信任本目录里的所有文件（WebView 缓存里的文件名没有语义）。</param>
    /// <param name="result">结果列表。</param>
    /// <param name="seenFiles">已收集的原始文件，去重用。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void CollectFrom(string folder, string launcherName, bool trustAllFiles,
                                    List<LauncherBackgroundCandidate> result, HashSet<string> seenFiles, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }
        try
        {
            foreach (string file in EnumerateFilesSafe(folder))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                if (!seenFiles.Add(file))
                {
                    continue;
                }
                if (TryCreateCandidate(file, launcherName, trustAllFiles) is LauncherBackgroundCandidate candidate)
                {
                    result.Add(candidate);
                }
            }
        }
        catch
        {
            // 目录无权限
        }
    }



    /// <summary>
    /// 把一个文件判断成候选封面。图片要求横版大图，视频要求完整可播。
    /// </summary>
    /// <param name="file">文件路径。</param>
    /// <param name="launcherName">启动器显示名。</param>
    /// <param name="trustAllFiles">文件名是否可以没有语义（WebView 缓存）。</param>
    /// <returns>候选；不符合条件时为 <see langword="null"/>。</returns>
    private static LauncherBackgroundCandidate? TryCreateCandidate(string file, string launcherName, bool trustAllFiles)
    {
        try
        {
            FileInfo info = new(file);
            if (info.Length < MinImageBytes)
            {
                return null;
            }
            bool nameLike = trustAllFiles || IsBackgroundLikeName(Path.GetFileNameWithoutExtension(file));
            if (!nameLike)
            {
                return null;
            }
            (bool isVideo, bool isImage) = SniffMediaKind(file);
            if (!isVideo && !isImage)
            {
                return null;
            }
            if (isVideo)
            {
                if (info.Length < MinVideoBytes || !IsCompleteMediaFile(file))
                {
                    // 浏览器缓存里的视频常常是被截断的分片（尾部补零填充），播不了
                    return null;
                }
            }
            else if (!IsWideImage(file))
            {
                // 竖图 / 方形缩略图铺到 16:9 背景上只会裁得剩中间一条
                return null;
            }
            string playable = KnownGameProfiles.EnsurePlayableMediaPath(file, isVideo);
            return new LauncherBackgroundCandidate
            {
                FilePath = playable,
                SourcePath = file,
                LauncherName = launcherName,
                LastWriteTime = info.LastWriteTime,
                Length = info.Length,
                IsVideo = isVideo,
            };
        }
        catch
        {
            return null;
        }
    }



    /// <summary>
    /// 枚举目录里的文件；启动器目录常有多层嵌套，这里按 <see cref="MaxDepth"/> 限深递归。
    /// </summary>
    /// <param name="folder">起始目录。</param>
    /// <returns>文件路径序列。</returns>
    private static IEnumerable<string> EnumerateFilesSafe(string folder)
    {
        var queue = new Queue<(string Folder, int Depth)>();
        queue.Enqueue((folder, 0));
        while (queue.Count > 0)
        {
            (string current, int depth) = queue.Dequeue();
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(current).ToList();
            }
            catch
            {
                continue;
            }
            foreach (string file in files)
            {
                yield return file;
            }
            if (depth >= MaxDepth)
            {
                continue;
            }
            foreach (string child in SafeEnumerateDirectories(current))
            {
                queue.Enqueue((child, depth + 1));
            }
        }
    }



    /// <summary>
    /// 图片是否够宽（横版、宽度不低于 <see cref="MinImageWidth"/>）。只读文件头里的尺寸，不解码整张图。
    /// </summary>
    /// <param name="path">图片路径。</param>
    /// <returns>符合背景比例时返回 <see langword="true"/>；读不出尺寸时按通过处理。</returns>
    internal static bool IsWideImage(string path)
    {
        try
        {
            (int width, int height) = ReadImageSize(path);
            if (width <= 0 || height <= 0)
            {
                // 读不出尺寸（如 webp 变体）时交给后续解码判断
                return true;
            }
            return width >= MinImageWidth && width >= height * MinAspectRatio;
        }
        catch
        {
            return true;
        }
    }



    /// <summary>
    /// 从文件头读出 PNG / JPEG / BMP / WEBP 的像素尺寸（不解码像素）。
    /// </summary>
    /// <param name="path">图片路径。</param>
    /// <returns>(宽, 高)；不支持的格式返回 (0, 0)。</returns>
    private static (int Width, int Height) ReadImageSize(string path)
    {
        using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> buffer = stackalloc byte[64];
        int read = fs.Read(buffer);
        if (read < 26)
        {
            return (0, 0);
        }
        // PNG：IHDR 在固定的 16..24
        if (buffer[0] is 0x89 && buffer[1] is 0x50 && buffer[2] is 0x4E && buffer[3] is 0x47)
        {
            int w = (buffer[16] << 24) | (buffer[17] << 16) | (buffer[18] << 8) | buffer[19];
            int h = (buffer[20] << 24) | (buffer[21] << 16) | (buffer[22] << 8) | buffer[23];
            return (w, h);
        }
        // BMP
        if (buffer[0] is (byte)'B' && buffer[1] is (byte)'M')
        {
            int w = BitConverter.ToInt32(buffer[18..22]);
            int h = Math.Abs(BitConverter.ToInt32(buffer[22..26]));
            return (w, h);
        }
        // WEBP：VP8X / VP8 / VP8L 三种头
        if (buffer[0] is (byte)'R' && buffer[8] is (byte)'W' && buffer[9] is (byte)'E' && buffer[10] is (byte)'B' && buffer[11] is (byte)'P')
        {
            return ReadWebpSize(path);
        }
        // JPEG：扫 SOFn 段
        if (buffer[0] is 0xFF && buffer[1] is 0xD8)
        {
            fs.Seek(2, SeekOrigin.Begin);
            Span<byte> seg = stackalloc byte[9];
            while (true)
            {
                int b = fs.ReadByte();
                if (b < 0)
                {
                    return (0, 0);
                }
                if (b != 0xFF)
                {
                    continue;
                }
                int marker = fs.ReadByte();
                while (marker == 0xFF)
                {
                    marker = fs.ReadByte();
                }
                if (marker < 0)
                {
                    return (0, 0);
                }
                // SOF0..SOF15（不含 DHT/JPG/DAC）
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    if (fs.Read(seg) < 9)
                    {
                        return (0, 0);
                    }
                    int h = (seg[3] << 8) | seg[4];
                    int w = (seg[5] << 8) | seg[6];
                    return (w, h);
                }
                int len = (fs.ReadByte() << 8) | fs.ReadByte();
                if (len < 2)
                {
                    return (0, 0);
                }
                fs.Seek(len - 2, SeekOrigin.Current);
            }
        }
        return (0, 0);
    }



    /// <summary>
    /// 从 WEBP 的文件头读尺寸（VP8X 扩展头 / VP8 有损 / VP8L 无损三种）。
    /// </summary>
    /// <param name="path">webp 文件路径。</param>
    /// <returns>(宽, 高)；读不出返回 (0, 0)。</returns>
    private static (int Width, int Height) ReadWebpSize(string path)
    {
        using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] head = new byte[32];
        if (fs.Read(head, 0, head.Length) < 30)
        {
            return (0, 0);
        }
        string chunk = System.Text.Encoding.ASCII.GetString(head, 12, 4);
        if (chunk is "VP8X")
        {
            int w = 1 + (head[24] | (head[25] << 8) | (head[26] << 16));
            int h = 1 + (head[27] | (head[28] << 8) | (head[29] << 16));
            return (w, h);
        }
        if (chunk is "VP8 ")
        {
            int w = (head[26] | (head[27] << 8)) & 0x3FFF;
            int h = (head[28] | (head[29] << 8)) & 0x3FFF;
            return (w, h);
        }
        if (chunk is "VP8L")
        {
            int bits = head[21] | (head[22] << 8) | (head[23] << 16) | (head[24] << 24);
            int w = (bits & 0x3FFF) + 1;
            int h = ((bits >> 14) & 0x3FFF) + 1;
            return (w, h);
        }
        return (0, 0);
    }



    /// <summary>
    /// 按文件头判断是图片还是视频（不看扩展名）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>(是视频, 是图片)。</returns>
    internal static (bool IsVideo, bool IsImage) SniffMediaKind(string path)
    {
        try
        {
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 512, FileOptions.SequentialScan);
            Span<byte> head = stackalloc byte[32];
            int read = fs.Read(head);
            if (read < 12)
            {
                return (false, false);
            }
            // PNG
            if (head[0] is 0x89 && head[1] is 0x50 && head[2] is 0x4E && head[3] is 0x47)
            {
                return (false, true);
            }
            // JPEG
            if (head[0] is 0xFF && head[1] is 0xD8 && head[2] is 0xFF)
            {
                return (false, true);
            }
            // RIFF....WEBP / RIFF....AVI
            if (head[0] is (byte)'R' && head[1] is (byte)'I' && head[2] is (byte)'F' && head[3] is (byte)'F')
            {
                if (head[8] is (byte)'W' && head[9] is (byte)'E' && head[10] is (byte)'B' && head[11] is (byte)'P')
                {
                    return (false, true);
                }
                if (head[8] is (byte)'A' && head[9] is (byte)'V' && head[10] is (byte)'I')
                {
                    return (true, false);
                }
            }
            // BMP
            if (head[0] is (byte)'B' && head[1] is (byte)'M')
            {
                return (false, true);
            }
            // ISO-BMFF（mp4 / mov / m4v）：[4 字节长度] ftyp
            if (head[4] is (byte)'f' && head[5] is (byte)'t' && head[6] is (byte)'y' && head[7] is (byte)'p')
            {
                return (true, false);
            }
            // WebM / Matroska
            if (head[0] is 0x1A && head[1] is 0x45 && head[2] is 0xDF && head[3] is 0xA3)
            {
                return (true, false);
            }
            return (false, false);
        }
        catch
        {
            return (false, false);
        }
    }



    /// <summary>
    /// 视频是否完整：含 <c>moov</c> 与 <c>mdat</c>，且尾部不是浏览器缓存的零 / 'Z' 填充。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>可以播放时返回 <see langword="true"/>。</returns>
    private static bool IsCompleteMediaFile(string path)
    {
        try
        {
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            long length = fs.Length;
            // 尾部检查：分片常被填充到固定块大小，最后若干字节是全 0 或 'Z'
            int tailLen = (int)Math.Min(64, length);
            fs.Seek(-tailLen, SeekOrigin.End);
            byte[] tail = new byte[tailLen];
            int read = fs.Read(tail);
            bool allZero = true, allZ = true;
            for (int i = 0; i < read; i++)
            {
                if (tail[i] != 0)
                {
                    allZero = false;
                }
                if (tail[i] != (byte)'Z')
                {
                    allZ = false;
                }
            }
            if (allZero || allZ)
            {
                return false;
            }
            // moov/mdat 至少各出现一次
            fs.Seek(0, SeekOrigin.Begin);
            byte[] buffer = new byte[1 << 16];
            bool hasMoov = false, hasMdat = false;
            long remaining = length;
            while (remaining > 0)
            {
                int n = fs.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (n <= 0)
                {
                    break;
                }
                ReadOnlySpan<byte> span = buffer.AsSpan(0, n);
                if (!hasMoov && span.IndexOf("moov"u8) >= 0)
                {
                    hasMoov = true;
                }
                if (!hasMdat && span.IndexOf("mdat"u8) >= 0)
                {
                    hasMdat = true;
                }
                if (hasMoov && hasMdat)
                {
                    return true;
                }
                remaining -= n;
            }
            return hasMoov && hasMdat;
        }
        catch
        {
            return false;
        }
    }



    /// <summary>
    /// 文件名是否像背景：<c>bg_123</c>、<c>background</c>、<c>login_bg</c>、<c>video_xxx</c> 命中；<c>logo</c>、<c>icon</c> 不命中。
    /// </summary>
    /// <param name="stem">不含扩展名的文件名。</param>
    /// <returns>命中关键词且不像图标时返回 <see langword="true"/>。</returns>
    internal static bool IsBackgroundLikeName(string stem)
    {
        if (IconNameRegex().IsMatch(stem))
        {
            return false;
        }
        return FileNameKeywords.Any(k => stem.Contains(k, StringComparison.OrdinalIgnoreCase));
    }


    [GeneratedRegex("^(logo|icon|ico|avatar|emoji|btn|button)", RegexOptions.IgnoreCase)]
    private static partial Regex IconNameRegex();



    private static IEnumerable<string> SafeEnumerateDirectories(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).ToList();
        }
        catch
        {
            return [];
        }
    }


}

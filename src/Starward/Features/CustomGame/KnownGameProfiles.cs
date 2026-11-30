using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.CustomGame;

/// <summary>
/// 一个已知启动器 / 游戏的目录布局：用于在用户选中 exe 后自动补齐名称、图标与背景，
/// 以及让背景扫描知道这些启动器把素材放在哪。
/// </summary>
public class KnownGameProfile
{

    /// <summary>显示名，也是补齐名称时的默认值。</summary>
    public string Name { get; init; } = "";


    /// <summary>安装根目录下用于识别该游戏的文件或目录名（命中任一即认为属于该游戏）。</summary>
    public string[] Markers { get; init; } = [];


    /// <summary>启动参数（部分启动器需要固定参数才进游戏，留空表示不需要）。</summary>
    public string? Arguments { get; init; }


    /// <summary>游戏本体 exe 的候选相对路径（相对安装根目录）。</summary>
    public string[] GameExePaths { get; init; } = [];


    /// <summary>图标候选相对路径（.ico / .png / exe），相对安装根目录。</summary>
    public string[] IconPaths { get; init; } = [];


    /// <summary>存放封面的相对目录（相对安装根目录）。</summary>
    public string[] BackgroundFolders { get; init; } = [];


    /// <summary>
    /// 用户数据目录（<c>%APPDATA%</c>）下的封面目录模板，<c>{0}</c> 会被替换成该目录下的每个子目录名。
    /// 鸣潮这类内嵌 WebView 的启动器把 KV 与动态封面存在自己的用户数据里。
    /// </summary>
    public string[] RoamingBackgroundFolders { get; init; } = [];

}


/// <summary>
/// 已知启动器 / 游戏的适配表。只描述目录布局，不依赖它们的私有接口：
/// 用户选到这些目录下的 exe 时，名称、图标、背景都能自动补齐；扫描封面时也能直接定位到它们的素材目录。
/// </summary>
public static class KnownGameProfiles
{


    /// <summary>
    /// 蓝色星原：旅谣（Electron 启动器）。启动器缓存固定在 <c>&lt;安装根&gt;\AppData\MediaCache</c>，
    /// 静态封面是 <c>bg_*.png</c>，动态封面是 <c>video_*.dat</c>（内含 MP4，靠文件头识别）。
    /// </summary>
    private static readonly KnownGameProfile AzurPromilia = new()
    {
        Name = "蓝色星原：旅谣",
        Markers = ["AzurPromilia_Game", "AzurPromilia"],
        GameExePaths = [@"AzurPromilia_Game\AzurPromilia.exe"],
        IconPaths = [@"AzurPromilia_Game\AzurPromilia.exe"],
        BackgroundFolders = [@"AppData\MediaCache"],
    };


    /// <summary>
    /// 鸣潮（Kuro Games / KRLauncher）。启动器是 WPF + 内嵌 Edge WebView：
    /// 程序在 <c>&lt;安装根&gt;\&lt;版本号&gt;</c>，图标在 <c>&lt;版本号&gt;\Assets\GameIcons\*.ico</c>，
    /// 封面（静态与动态）都落在 <c>%APPDATA%\KRLauncher\&lt;产品号&gt;\KRWebViewUserData\EBWebView\Default\Cache\Cache_Data</c>。
    /// 游戏本体装在 <c>&lt;安装根&gt;\Wuthering Waves Game</c>。
    /// </summary>
    private static readonly KnownGameProfile WutheringWaves = new()
    {
        Name = "鸣潮",
        Markers = ["Wuthering Waves Game", "Wuthering Waves", "KRLauncher.SkinRes.dll"],
        GameExePaths =
        [
            @"Wuthering Waves Game\Wuthering Waves.exe",
            @"Wuthering Waves Game\Client\Binaries\Win64\Client-Win64-Shipping.exe",
            @"Wuthering Waves Game\Client\Binaries\Win64\Wuthering Waves.exe",
        ],
        IconPaths = [@"Assets\GameIcons\aki.ico"],
        BackgroundFolders = [],
        RoamingBackgroundFolders = [@"KRLauncher\{0}\KRWebViewUserData\EBWebView\Default\Cache\Cache_Data"],
    };


    private static readonly KnownGameProfile[] All = [AzurPromilia, WutheringWaves];



    /// <summary>
    /// 按某个路径认出它属于哪个已知游戏。
    /// </summary>
    /// <param name="path">exe 或目录路径。</param>
    /// <returns>匹配的资料；不在已知游戏目录里时为 <see langword="null"/>。</returns>
    public static KnownGameProfile? Match(string? path)
    {
        string? root = FindRoot(path);
        if (root is null)
        {
            return null;
        }
        return All.FirstOrDefault(p => p.Markers.Any(m => Directory.Exists(Path.Join(root, m)) || File.Exists(Path.Join(root, m))));
    }



    /// <summary>
    /// 反查已知游戏的安装根目录（从 exe 往上找 Marker）。
    /// </summary>
    /// <param name="path">exe 或目录路径。</param>
    /// <returns>安装根目录；认不出时返回路径所在目录。</returns>
    public static string GetInstallRoot(string? path) => FindRoot(path) ?? "";



    private static string? FindRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        string? dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        // 最多向上找 4 层：exe 常在 <安装根>\<版本号>\... 或 <安装根>\<游戏目录>\... 里
        for (int i = 0; i < 4 && !string.IsNullOrWhiteSpace(dir); i++)
        {
            string root = dir!;
            if (All.Any(p => p.Markers.Any(m => Directory.Exists(Path.Join(root, m)) || File.Exists(Path.Join(root, m)))))
            {
                return root;
            }
            dir = Path.GetDirectoryName(root);
        }
        return null;
    }



    /// <summary>
    /// 找出该游戏已存在的游戏本体 exe。
    /// </summary>
    /// <param name="root">安装根目录。</param>
    /// <returns>exe 完整路径；找不到时为 <see langword="null"/>。</returns>
    public static string? FindGameExe(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return null;
        }
        KnownGameProfile? profile = Match(root);
        foreach (string relative in profile?.GameExePaths ?? [])
        {
            // 相对路径可能含版本号目录，按首段通配展开一层
            string path = Path.Join(root, relative);
            if (File.Exists(path))
            {
                return path;
            }
            string pattern = Path.GetFileName(relative);
            string? folder = Path.GetDirectoryName(relative);
            if (!string.IsNullOrEmpty(folder))
            {
                string full = Path.Join(root, folder);
                string? dir = Path.GetDirectoryName(full);
                if (Directory.Exists(dir))
                {
                    foreach (string candidate in SafeEnumerateDirectories(dir))
                    {
                        string file = Path.Join(candidate, Path.GetFileName(full), pattern);
                        if (File.Exists(file))
                        {
                            return file;
                        }
                    }
                }
            }
        }
        // 资料里没写或写了但不存在时，退到「安装根下 *_Game 目录里的同名 exe」。
        // 只在这个目录的第一、二层里找，不做全盘递归：游戏目录动辄几十 GB，全递归会让 UI 卡住
        foreach (string gameDir in SafeEnumerateDirectories(root).Where(d => d.EndsWith("_Game", StringComparison.OrdinalIgnoreCase)))
        {
            string stem = Path.GetFileName(gameDir)[..^"_Game".Length];
            foreach (string candidate in EnumerateExeShallow(gameDir, stem))
            {
                return candidate;
            }
        }
        return null;
    }



    /// <summary>
    /// 在目录的前两层里找名字匹配的 exe（<c>AzurPromilia_Game\AzurPromilia.exe</c>、
    /// <c>Wuthering Waves Game\Client\Binaries\Win64\...</c> 这类布局）。不做深层递归。
    /// </summary>
    /// <param name="folder">起始目录。</param>
    /// <param name="stem">期望的文件名（不含扩展名）。</param>
    /// <returns>匹配的 exe 路径序列。</returns>
    private static IEnumerable<string> EnumerateExeShallow(string folder, string stem)
    {
        foreach (string file in SafeEnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly))
        {
            if (Path.GetFileNameWithoutExtension(file).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }
        foreach (string child in SafeEnumerateDirectories(folder))
        {
            foreach (string file in SafeEnumerateFiles(child, "*.exe", SearchOption.TopDirectoryOnly))
            {
                if (Path.GetFileNameWithoutExtension(file).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }



    /// <summary>
    /// 找出该游戏可用的图标文件。
    /// </summary>
    /// <param name="path">exe 或安装根目录。</param>
    /// <returns>图标文件完整路径；找不到时为 <see langword="null"/>。</returns>
    public static string? FindIcon(string? path)
    {
        string? root = FindRoot(path);
        if (root is null)
        {
            return null;
        }
        KnownGameProfile? profile = Match(root);
        foreach (string relative in profile?.IconPaths ?? [])
        {
            string path2 = ResolveVersionedPath(root, relative);
            if (path2 is not null && File.Exists(path2))
            {
                return path2;
            }
        }
        // 版本号子目录里的 Assets\GameIcons（鸣潮这类把图标放在「版本号\Assets\GameIcons」的布局）
        return SafeEnumerateDirectories(root)
               .SelectMany(d => SafeEnumerateFiles(Path.Join(d, "Assets", "GameIcons"), "*.ico", SearchOption.TopDirectoryOnly))
               .OrderByDescending(File.GetLastWriteTime)
               .FirstOrDefault();
    }



    /// <summary>
    /// 解析相对路径：直接拼不行时，把首段当成版本号通配（如 <c>Assets\GameIcons\aki.ico</c> →
    /// <c>&lt;root&gt;\3.1.0.1\Assets\GameIcons\aki.ico</c>）。
    /// </summary>
    /// <param name="root">安装根目录。</param>
    /// <param name="relative">相对路径。</param>
    /// <returns>实际路径；找不到时为 <see langword="null"/>。</returns>
    private static string? ResolveVersionedPath(string root, string relative)
    {
        string direct = Path.Join(root, relative);
        if (File.Exists(direct))
        {
            return direct;
        }
        return SafeEnumerateDirectories(root)
               .Select(d => Path.Join(d, relative))
               .FirstOrDefault(File.Exists);
    }



    /// <summary>
    /// 该游戏所有可能存放封面的目录：安装根目录下的素材目录 + 用户数据目录里的 WebView 缓存。
    /// </summary>
    /// <param name="exePath">用户选中的 exe 或安装根目录。</param>
    /// <returns>存在的目录列表。</returns>
    public static List<string> GetBackgroundFolders(string? exePath)
    {
        var list = new List<string>();
        string? root = FindRoot(exePath);
        if (root is null)
        {
            return list;
        }
        KnownGameProfile? profile = Match(root);
        if (profile is null)
        {
            return list;
        }
        foreach (string relative in profile.BackgroundFolders)
        {
            string folder = Path.Join(root, relative);
            if (Directory.Exists(folder))
            {
                list.Add(folder);
            }
        }
        // 用户数据目录：<模板里 {0} 换成每个子目录>
        foreach (string template in profile.RoamingBackgroundFolders)
        {
            string basePart = template.Split('{')[0].TrimEnd('\\');
            string roaming = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), basePart);
            if (!Directory.Exists(roaming))
            {
                continue;
            }
            foreach (string child in SafeEnumerateDirectories(roaming))
            {
                string folder = Path.Join(child, template[(template.IndexOf('}') + 1)..].TrimStart('\\'));
                if (Directory.Exists(folder))
                {
                    list.Add(folder);
                }
            }
        }
        return list;
    }



    /// <summary>
    /// 把非标准扩展名的素材复制一份带正确扩展名的文件，返回可被解码 / 播放的路径。
    /// <list type="bullet">
    /// <item>视频：MediaPlayer 按扩展名判断容器，<c>video_xxx.dat</c>（内含 MP4）与 WebView 缓存的
    /// <c>f_000009</c> 直接喂进去都打不开。</item>
    /// <item>图片：<c>BitmapImage</c> / <c>BitmapDecoder</c> 拿不到无扩展名的 <c>file:///</c> 地址的编码器，
    /// 缩略图会解码失败，列表里显示成空块。</item>
    /// </list>
    /// </summary>
    /// <param name="file">原始文件。</param>
    /// <param name="isVideo">是否为视频。</param>
    /// <returns>可用的文件路径。</returns>
    public static string EnsurePlayableMediaPath(string file, bool isVideo)
    {
        string ext = Path.GetExtension(file);
        string[] known = isVideo ? [".mp4", ".webm", ".mkv"] : [".png", ".jpg", ".webp", ".bmp"];
        if (known.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            return file;
        }
        try
        {
            string folder = Path.Join(AppConfig.CacheFolder, "launcher_cache");
            Directory.CreateDirectory(folder);
            // 目标名带源路径的短哈希：不同启动器的缓存文件都叫 f_000002，只按文件名会互相覆盖
            string suffix = isVideo ? ".mp4" : FileKindExtension(file);
            string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file.ToLowerInvariant())))[..8];
            string target = Path.Join(folder, $"{Path.GetFileNameWithoutExtension(file)}_{hash}{suffix}");
            FileInfo source = new(file);
            if (File.Exists(target))
            {
                FileInfo existing = new(target);
                if (existing.Length == source.Length && existing.LastWriteTimeUtc >= source.LastWriteTimeUtc)
                {
                    return target;
                }
            }
            File.Copy(file, target, true);
            return target;
        }
        catch
        {
            return file;
        }
    }



    /// <summary>
    /// 按文件头给出图片扩展名（缓存里的图片没有扩展名，<c>BitmapDecoder</c> 需要靠扩展名选编码器）。
    /// </summary>
    /// <param name="file">图片文件。</param>
    /// <returns>扩展名，含点。</returns>
    private static string FileKindExtension(string file)
    {
        try
        {
            using FileStream fs = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[16];
            int read = fs.Read(head);
            if (read >= 4 && head[0] is 0x89 && head[1] is 0x50)
            {
                return ".png";
            }
            if (read >= 3 && head[0] is 0xFF && head[1] is 0xD8)
            {
                return ".jpg";
            }
            if (read >= 12 && head[0] is (byte)'R' && head[8] is (byte)'W')
            {
                return ".webp";
            }
            if (read >= 2 && head[0] is (byte)'B' && head[1] is (byte)'M')
            {
                return ".bmp";
            }
        }
        catch
        {
            // 读不到就当 png
        }
        return ".png";
    }



    /// <summary>
    /// 把非标准扩展名的视频复制一份带正确扩展名的文件，返回可播放的路径。
    /// </summary>
    /// <param name="file">原始文件。</param>
    /// <returns>可播放文件路径。</returns>
    public static string EnsurePlayableVideoPath(string file) => EnsurePlayableMediaPath(file, isVideo: true);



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


    private static IEnumerable<string> SafeEnumerateFiles(string folder, string pattern, SearchOption option)
    {
        try
        {
            return Directory.EnumerateFiles(folder, pattern, option).ToList();
        }
        catch
        {
            return [];
        }
    }


}

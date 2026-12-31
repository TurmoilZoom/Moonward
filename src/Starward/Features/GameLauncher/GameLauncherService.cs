using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.HoYoPlay;
using Starward.Features.CustomGame;
using Starward.Features.GameInstall;
using Starward.Features.GameRecord;
using Starward.Features.GameSetting;
using Starward.Features.HoYoPlay;
using Starward.Features.LanTransfer;
using Starward.Features.PlayTime;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace Starward.Features.GameLauncher;

internal partial class GameLauncherService
{


    private readonly ILogger<GameLauncherService> _logger;


    private readonly HoYoPlayService _hoYoPlayService;

    private readonly PlayTimeRecordService _playTimeRecorderService;

    private readonly GameAuthLoginService _gameAuthLoginService;

    private readonly GameRecordService _gameRecordService;


    public GameLauncherService(
        ILogger<GameLauncherService> logger,
        HoYoPlayService hoYoPlayService,
        PlayTimeRecordService playTimeRecorderService,
        GameAuthLoginService gameAuthLoginService,
        GameRecordService gameRecordService)
    {
        _logger = logger;
        _hoYoPlayService = hoYoPlayService;
        _playTimeRecorderService = playTimeRecorderService;
        _gameAuthLoginService = gameAuthLoginService;
        _gameRecordService = gameRecordService;
    }





    /// <summary>
    /// 游戏安装目录，为空时未找到
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetGameInstallPath(GameId gameId)
    {
        return GetGameInstallPath(gameId.GameBiz);
    }


    /// <summary>
    /// 游戏安装目录，为空时未找到
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetGameInstallPath(GameBiz gameBiz)
    {
        var path = AppConfig.GetGameInstallPath(gameBiz);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        path = GetFullPathIfRelativePath(path);
        if (Directory.Exists(path))
        {
            return Path.GetFullPath(path);
        }
        else if (AppConfig.GetGameInstallPathRemovable(gameBiz))
        {
            return path;
        }
        else
        {
            ChangeGameInstallPath(gameBiz, null);
            return null;
        }
    }



    /// <summary>
    /// 游戏安装目录，为空时未找到
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="storageRemoved">可移动存储设备已移除</param>
    /// <returns></returns>
    public static string? GetGameInstallPath(GameId gameId, out bool storageRemoved)
    {
        storageRemoved = false;
        var path = AppConfig.GetGameInstallPath(gameId.GameBiz);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        path = GetFullPathIfRelativePath(path);
        if (Directory.Exists(path))
        {
            return path;
        }
        else if (AppConfig.GetGameInstallPathRemovable(gameId.GameBiz))
        {
            storageRemoved = true;
            return path;
        }
        else
        {
            ChangeGameInstallPath(gameId, null);
            return null;
        }
    }



    /// <summary>
    /// 第一轮自动查找游戏安装目录，依次查找：上次清除的安装路径、安装父目录下以区服命名的子文件夹、官方启动器注册表。
    /// 前两处针对本软件安装（含硬链接）的游戏，要求目录中有游戏 exe。
    /// 第一轮没找到的，再用 <see cref="FindHardLinkedGameInstallPaths"/> 从其他区服反查硬链接。
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <returns>找到的安装目录，未找到时为 <see langword="null"/></returns>
    public static string? FindGameInstallPath(GameBiz gameBiz)
    {
        List<string> candidates = new();
        string? lastPath = AppConfig.GetLastGameInstallPath(gameBiz);
        if (!string.IsNullOrWhiteSpace(lastPath))
        {
            candidates.Add(lastPath);
        }
        // 安装对话框把游戏装在安装父目录下以区服命名的子文件夹（选中的目录本身以区服命名时，记下的父目录是它的上一级）
        string? defaultFolder = AppConfig.DefaultGameInstallationPath;
        if (!string.IsNullOrWhiteSpace(defaultFolder))
        {
            candidates.Add(Path.Join(defaultFolder, gameBiz.ToString()));
        }
        candidates.Add(Path.Join(GetFallbackGameInstallationFolder(), gameBiz.ToString()));
        foreach (string candidate in candidates)
        {
            try
            {
                string folder = GetFullPathIfRelativePath(candidate);
                if (IsGameInstallFolder(gameBiz, folder))
                {
                    return folder;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // 路径无效，跳过
            }
        }
        return FindGameInstallPathFromRegistry(gameBiz);
    }



    /// <summary>
    /// 第二轮自动查找：以已找到的同一游戏其他区服的安装目录为锚点，反查硬链接找到本区服通过硬链接安装的目录。
    /// 只读文件系统、不读写设置，可以放在后台线程。
    /// </summary>
    /// <param name="gameBizs">第一轮没找到的区服</param>
    /// <param name="foundPaths">已找到的区服与安装目录；本轮找到的也会作为后面区服的锚点，但不会改动传入的字典</param>
    /// <returns>本轮找到的区服与安装目录</returns>
    public static List<(GameBiz GameBiz, string Path)> FindHardLinkedGameInstallPaths(IEnumerable<GameBiz> gameBizs, IReadOnlyDictionary<GameBiz, string> foundPaths)
    {
        List<(GameBiz, string)> result = new();
        Dictionary<GameBiz, string> anchors = new(foundPaths);
        // 同一锚点会被同一游戏的多个区服用到，缓存它的外部硬链接，避免重复遍历游戏目录
        Dictionary<string, List<string>> linkPathCache = new(StringComparer.OrdinalIgnoreCase);
        foreach (GameBiz gameBiz in gameBizs)
        {
            if (!GameFeatureConfig.FromGameBiz(gameBiz).SupportHardLink)
            {
                continue;
            }
            foreach (GameBiz sibling in GetHardLinkSiblings(gameBiz))
            {
                if (anchors.TryGetValue(sibling, out string? anchor) && FindHardLinkedGameInstallPath(gameBiz, anchor, linkPathCache) is string path)
                {
                    anchors[gameBiz] = path;
                    result.Add((gameBiz, path));
                    break;
                }
            }
        }
        return result;
    }



    /// <summary>
    /// 只查一个区服时第二轮用的锚点：同一游戏其他区服保存的安装目录，没有时按第一轮的方式查找。只用来反查，不会保存其他区服的路径
    /// </summary>
    /// <param name="gameBiz">要找的区服</param>
    /// <returns>其他区服与安装目录；不支持硬链接的游戏为空</returns>
    public static Dictionary<GameBiz, string> GetHardLinkAnchors(GameBiz gameBiz)
    {
        Dictionary<GameBiz, string> anchors = new();
        if (!GameFeatureConfig.FromGameBiz(gameBiz).SupportHardLink)
        {
            return anchors;
        }
        foreach (GameBiz sibling in GetHardLinkSiblings(gameBiz))
        {
            if ((GetGameInstallPath(sibling) ?? FindGameInstallPath(sibling)) is string path)
            {
                anchors[sibling] = path;
            }
        }
        return anchors;
    }



    /// <summary>
    /// 可能与本区服硬链接的同一游戏其他区服，与安装时选取硬链接源的范围一致
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <returns></returns>
    private static IEnumerable<GameBiz> GetHardLinkSiblings(GameBiz gameBiz)
    {
        foreach (string server in new[] { "cn", "bilibili", "global" })
        {
            GameBiz sibling = $"{gameBiz.Game}_{server}";
            if (sibling != gameBiz)
            {
                yield return sibling;
            }
        }
    }



    /// <summary>
    /// 从锚点目录在目录之外的硬链接中，找本区服的游戏目录
    /// </summary>
    /// <param name="gameBiz">要找的区服</param>
    /// <param name="anchorFolder">其他区服的安装目录</param>
    /// <param name="linkPathCache">锚点目录到其外部硬链接路径的缓存</param>
    /// <returns>找到的安装目录，未找到时为 <see langword="null"/></returns>
    private static string? FindHardLinkedGameInstallPath(GameBiz gameBiz, string anchorFolder, Dictionary<string, List<string>> linkPathCache)
    {
        if (!linkPathCache.TryGetValue(anchorFolder, out List<string>? linkPaths))
        {
            try
            {
                // 可移动存储拔出时保存的路径可能不存在
                linkPaths = Directory.Exists(anchorFolder) ? HardLinkDetector.GetOutsideLinkPaths(anchorFolder) : new List<string>();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                linkPaths = new List<string>();
            }
            linkPathCache[anchorFolder] = linkPaths;
        }
        // 同一目标目录下有多个链接文件，向上查过的目录不再重复查
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
        foreach (string linkPath in linkPaths)
        {
            string? folder = Path.GetDirectoryName(linkPath);
            // 资源文件离游戏目录不会超过这么多层，也避免一路查到盘符根目录
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(folder) && visited.Add(folder); i++)
            {
                // 同一游戏各区服的 exe 可能同名（星铁、绝区零全部同名，原神国服与 B 服同名），以 config.ini 的 game_biz 为准
                if (IsGameInstallFolder(gameBiz, folder) && IsConfigGameBiz(gameBiz, folder))
                {
                    return folder;
                }
                folder = Path.GetDirectoryName(folder);
            }
        }
        return null;
    }



    /// <summary>
    /// 目录中 config.ini 记录的 game_biz 是否为该区服。本软件安装游戏时会写入 game_biz
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <param name="folder">游戏目录</param>
    /// <returns></returns>
    private static bool IsConfigGameBiz(GameBiz gameBiz, string folder)
    {
        try
        {
            string config = Path.Join(folder, "config.ini");
            if (!File.Exists(config))
            {
                return false;
            }
            Match match = GameBizRegex().Match(File.ReadAllText(config));
            return match.Success && match.Groups[1].Value == gameBiz.ToString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }


    [GeneratedRegex(@"^game_biz=(\S+)", RegexOptions.Multiline)]
    private static partial Regex GameBizRegex();



    /// <summary>
    /// 目录中是否有该游戏的 exe；exe 名要联网获取的游戏（未适配的 GameBiz）退而检查 config.ini
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <param name="folder">完整路径</param>
    /// <returns></returns>
    private static bool IsGameInstallFolder(GameBiz gameBiz, string folder)
    {
        return File.Exists(Path.Join(folder, GetGameExeName(gameBiz) ?? "config.ini"));
    }



    /// <summary>
    /// 没有设置默认安装目录时，安装对话框使用的安装父目录：软件在可移动存储上时放在软件旁，否则放在 Program Files 下
    /// </summary>
    /// <returns></returns>
    public static string GetFallbackGameInstallationFolder()
    {
        if (AppConfig.IsAppInRemovableStorage)
        {
            if (AppConfig.IsPortable && Directory.GetParent(AppContext.BaseDirectory) is { } portableRoot)
            {
                // 便携版：游戏装在 Velopack 根目录（current 的上一级）旁，更新替换 current 时不受影响。
                return Path.Combine(portableRoot.FullName, "Games");
            }
            return Path.Combine(Path.GetDirectoryName(AppConfig.MoonwardExecutePath)!, "Games");
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Starward/Games");
    }



    /// <summary>
    /// 从官方启动器（HoYoPlay）写入的注册表查找游戏安装目录
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <returns>存在的安装目录，未找到时为 <see langword="null"/></returns>
    private static string? FindGameInstallPathFromRegistry(GameBiz gameBiz)
    {
        // HoYoPlay 只管国服和国际服，B 服等其他区服没有对应的注册表项
        string? key = gameBiz.Server switch
        {
            "cn" => $@"HKEY_CURRENT_USER\Software\miHoYo\HYP\1_1\{gameBiz}",
            "global" => $@"HKEY_CURRENT_USER\Software\Cognosphere\HYP\1_0\{gameBiz}",
            _ => null,
        };
        if (key is null)
        {
            return null;
        }
        string? path = Registry.GetValue(key, "GameInstallPath", null) as string;
        return Directory.Exists(path) ? path : null;
    }



    /// <summary>
    /// 本地游戏版本
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="installPath"></param>
    /// <returns></returns>
    public async Task<Version?> GetLocalGameVersionAsync(GameId gameId, string? installPath = null)
    {
        return await GetLocalGameVersionAsync(gameId.GameBiz, installPath);
    }



    /// <summary>
    /// 本地游戏版本
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <param name="installPath"></param>
    /// <returns></returns>
    public async Task<Version?> GetLocalGameVersionAsync(GameBiz gameBiz, string? installPath = null)
    {
        installPath ??= GetGameInstallPath(gameBiz);
        if (string.IsNullOrWhiteSpace(installPath))
        {
            return null;
        }
        var config = Path.Join(installPath, "config.ini");
        if (File.Exists(config))
        {
            var str = await File.ReadAllTextAsync(config);
            var matches = GameVersionRegex().Matches(str);
            Version? version = null;
            if (matches.Count > 0)
            {
                _ = Version.TryParse(matches[^1].Groups[1].Value, out version);
            }
            return version;
        }
        else
        {
            _logger.LogWarning("config.ini not found: {path}", config);
            return null;
        }
    }


    [GeneratedRegex(@"game_version=(.+)")]
    private static partial Regex GameVersionRegex();



    /// <summary>
    /// 本地 WPF 包（原神的千星沙箱）版本，即安装时写进 config.ini 的 wpf_version。
    /// </summary>
    /// <param name="installPath">游戏安装目录</param>
    /// <returns>本地版本；没有 config.ini 或没有记录（未安装）时返回 <see langword="null"/></returns>
    public static async Task<string?> GetLocalWPFVersionAsync(string installPath)
    {
        string config = Path.Join(installPath, "config.ini");
        if (!File.Exists(config))
        {
            return null;
        }
        MatchCollection matches = WPFVersionRegex().Matches(await File.ReadAllTextAsync(config));
        if (matches.Count == 0)
        {
            return null;
        }
        string version = matches[^1].Groups[1].Value.Trim();
        return string.IsNullOrEmpty(version) ? null : version;
    }


    [GeneratedRegex(@"wpf_version=(.+)")]
    private static partial Regex WPFVersionRegex();



    /// <summary>
    /// 最新游戏版本
    /// </summary>
    /// <param name="gameBiz"></param>
    /// <returns></returns>
    public async Task<(Version? Latest, Version? Predownload)> GetLatestGameVersionAsync(GameId gameId)
    {
        GameConfig? config = await _hoYoPlayService.GetGameConfigAsync(gameId);
        if (config is null)
        {
            throw new ArgumentOutOfRangeException($"Game config is null ({gameId.Id}, {gameId.GameBiz}).");
        }
        if (config.DefaultDownloadMode is DownloadMode.DOWNLOAD_MODE_CHUNK or DownloadMode.DOWNLOAD_MODE_LDIFF)
        {
            GameBranch? gameBranch = await _hoYoPlayService.GetGameBranchAsync(gameId);
            if (gameBranch is null)
            {
                throw new ArgumentOutOfRangeException($"Game branch is null ({gameId.Id}, {gameId.GameBiz}).");
            }
            _ = Version.TryParse(gameBranch.Main.Tag, out Version? latestVersion);
            _ = Version.TryParse(gameBranch.PreDownload?.Tag, out Version? predownloadVersion);
            return (latestVersion, predownloadVersion);
        }
        else
        {
            GamePackage? package = await _hoYoPlayService.GetGamePackageAsync(gameId);
            if (package is null)
            {
                throw new ArgumentOutOfRangeException($"Game package is null ({gameId.Id}, {gameId.GameBiz}).");
            }
            _ = Version.TryParse(package.Main.Major?.Version, out Version? latestVersion);
            _ = Version.TryParse(package.PreDownload.Major?.Version, out Version? predownloadVersion);
            return (latestVersion, predownloadVersion);
        }
    }




    /// <summary>
    /// 游戏进程名，带 .exe 扩展名
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public async Task<string> GetGameExeNameAsync(GameId gameId)
    {
        string? name = GetGameExeName(gameId.GameBiz);
        if (string.IsNullOrWhiteSpace(name))
        {
            var config = await _hoYoPlayService.GetGameConfigAsync(gameId);
            name = config?.ExeFileName;
        }
        return name ?? throw new ArgumentOutOfRangeException($"Unknown game ({gameId.Id}, {gameId.GameBiz}).");
    }



    /// <summary>
    /// 游戏进程名，带 .exe 扩展名
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetGameExeName(GameBiz gameBiz)
    {
        // 自定义游戏的进程名取自用户选的 exe
        if (gameBiz.IsCustom)
        {
            return CustomGameService.GetExeName(gameBiz);
        }
        string? name = gameBiz.Value switch
        {
            GameBiz.hk4e_cn or GameBiz.hk4e_bilibili => "YuanShen.exe",
            GameBiz.hk4e_global => "GenshinImpact.exe",
            _ => gameBiz.Game switch
            {
                GameBiz.hkrpg => "StarRail.exe",
                GameBiz.bh3 => "BH3.exe",
                GameBiz.nap => "ZenlessZoneZero.exe",
                GameBiz.hyg => "PetitPlanet.exe",
                _ => null,
            },
        };
        return name;
    }



    /// <summary>
    /// 游戏进程文件是否存在
    /// </summary>
    /// <param name="biz"></param>
    /// <param name="installPath"></param>
    /// <returns></returns>
    public async Task<bool> IsGameExeExistsAsync(GameId gameId, string? installPath = null)
    {
        installPath ??= GetGameInstallPath(gameId);
        if (!string.IsNullOrWhiteSpace(installPath))
        {
            var exe = Path.Join(installPath, await GetGameExeNameAsync(gameId));
            return File.Exists(exe);
        }
        return false;
    }



    /// <summary>
    /// 找出要安装或更新的游戏插件：config.ini 记录的版本与官方不同，且游戏目录里的文件与插件的文件清单对不上。
    /// 官方启动器装过插件的目录版本相同直接通过；没记录版本但文件已一致（如另一个启动器装的）也不算
    /// </summary>
    /// <param name="gameId">游戏</param>
    /// <param name="installPath">游戏安装目录，为空时按设置查找</param>
    /// <param name="cancellationToken"></param>
    /// <returns>要更新的插件；不需要更新时为空列表</returns>
    /// <exception cref="miHoYoApiException">获取插件信息失败</exception>
    public async Task<List<GamePlugin>> GetOutdatedGamePluginsAsync(GameId gameId, string? installPath = null, System.Threading.CancellationToken cancellationToken = default)
    {
        List<GamePlugin> outdated = [];
        installPath ??= GetGameInstallPath(gameId);
        if (string.IsNullOrWhiteSpace(installPath))
        {
            return outdated;
        }
        List<GamePlugin> plugins = await _hoYoPlayService.GetGamePluginsAsync(gameId, cancellationToken);
        if (plugins.Count == 0)
        {
            return outdated;
        }
        string configPath = Path.Join(installPath, "config.ini");
        string config = File.Exists(configPath) ? await File.ReadAllTextAsync(configPath, cancellationToken) : "";
        foreach (GamePlugin plugin in plugins)
        {
            string localVersion = Regex.Match(config, $@"^{Regex.Escape(plugin.ConfigIniKey)}=(.+)$", RegexOptions.Multiline).Groups[1].Value.Trim();
            if (localVersion == plugin.Version)
            {
                continue;
            }
            if (!await IsGamePluginIntactAsync(installPath, plugin, cancellationToken))
            {
                _logger.LogInformation("Game plugin {pluginId} of {GameBiz} needs update, local version: {local}, latest version: {latest}", plugin.PluginId, gameId.GameBiz, localVersion, plugin.Version);
                outdated.Add(plugin);
            }
        }
        return outdated;
    }



    /// <summary>
    /// 游戏目录里的文件是否与插件的文件清单一致。大小不同直接判定不一致，不必算 MD5
    /// </summary>
    /// <param name="installPath">游戏安装目录</param>
    /// <param name="plugin">插件</param>
    /// <param name="cancellationToken"></param>
    /// <returns>一致时为 <see langword="true"/>；插件没有文件清单时为 <see langword="false"/></returns>
    private static async Task<bool> IsGamePluginIntactAsync(string installPath, GamePlugin plugin, System.Threading.CancellationToken cancellationToken)
    {
        List<GamePluginValidationFile> files = plugin.PluginPackage.GetValidationFiles();
        if (files.Count == 0)
        {
            return false;
        }
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)) + Path.DirectorySeparatorChar;
        foreach (GamePluginValidationFile file in files)
        {
            string path = Path.GetFullPath(Path.Join(root, file.Path));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(file.MD5))
            {
                return false;
            }
            var info = new FileInfo(path);
            if (!info.Exists || (file.Size is long size && info.Length != size))
            {
                return false;
            }
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, true);
            byte[] hash = await MD5.HashDataAsync(fs, cancellationToken);
            if (!string.Equals(Convert.ToHexStringLower(hash), file.MD5, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }



    /// <summary>
    /// 获取本区服的游戏进程。
    /// 国服与 B 服等区服的 exe 同名，只按进程名会把另一个区服的进程算到本区服头上，
    /// 所以能确认进程位于同名 exe 的其他区服安装目录时将其排除；
    /// 取不到进程路径或路径不在任何已知安装目录时仍算作本区服，与只按进程名查找时一致。
    /// </summary>
    /// <param name="gameId">游戏</param>
    /// <returns>本区服正在运行的游戏进程；没有时返回 <see langword="null"/></returns>
    public async Task<Process?> GetGameProcessAsync(GameId gameId)
    {
        string exeName = await GetGameExeNameAsync(gameId);
        Process[] processes = GetGameProcessesByExeName(exeName);
        if (processes.Length == 0)
        {
            return null;
        }
        List<string> otherFolders = new();
        foreach (GameBiz biz in GameBiz.AllGameBizs)
        {
            if (biz != gameId.GameBiz
                && string.Equals(GetGameExeName(biz), exeName, StringComparison.OrdinalIgnoreCase)
                && GetConfiguredInstallFolder(biz) is string folder)
            {
                otherFolders.Add(folder);
            }
        }
        if (otherFolders.Count == 0)
        {
            return processes[0];
        }
        string? ownFolder = GetConfiguredInstallFolder(gameId.GameBiz);
        foreach (Process process in processes)
        {
            if (TryGetProcessImagePath(process) is not string imagePath)
            {
                return process;
            }
            // 取最长的匹配目录，一个区服装在另一个区服目录的子目录里时也能归到正确的区服
            string? owner = otherFolders.Append(ownFolder)
                .Where(x => x is not null && imagePath.StartsWith(x, StringComparison.OrdinalIgnoreCase))
                .MaxBy(x => x!.Length);
            if (owner is null || owner == ownFolder)
            {
                return process;
            }
        }
        return null;
    }


    /// <summary>
    /// 获取同名 exe 的游戏进程，不区分区服。国服与 B 服是同一个程序、共用注册表键，
    /// 启动前据此拦截，避免另一个区服还开着时再启动一个。
    /// </summary>
    /// <param name="gameId">游戏</param>
    /// <returns>同名 exe 正在运行的任意一个进程；没有时返回 <see langword="null"/></returns>
    public async Task<Process?> GetGameProcessOfAnyServerAsync(GameId gameId)
    {
        return GetGameProcessesByExeName(await GetGameExeNameAsync(gameId)).FirstOrDefault();
    }


    /// <summary>
    /// 按 exe 名获取当前会话中未挂起的进程。
    /// </summary>
    /// <param name="exeName">exe 文件名，带不带 .exe 扩展名均可</param>
    /// <returns>匹配的进程，可能为空数组</returns>
    internal static Process[] GetGameProcessesByExeName(string exeName)
    {
        int currentSessionId = Process.GetCurrentProcess().SessionId;
        return Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exeName))
            .Where(x => x.SessionId == currentSessionId && !IsProcessPending(x))
            .ToArray();
    }


    /// <summary>
    /// 读取设置里保存的安装目录，规范化为以目录分隔符结尾的完整路径，便于做前缀比较。
    /// 不检查目录是否存在，也不像 <see cref="GetGameInstallPath(GameBiz)"/> 那样清理失效路径。
    /// </summary>
    /// <param name="gameBiz">区服</param>
    /// <returns>安装目录；未设置或路径无效时返回 <see langword="null"/></returns>
    private static string? GetConfiguredInstallFolder(GameBiz gameBiz)
    {
        string? path = AppConfig.GetGameInstallPath(gameBiz);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            return Path.TrimEndingDirectorySeparator(GetFullPathIfRelativePath(path)) + Path.DirectorySeparatorChar;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }


    /// <summary>
    /// 获取进程的 exe 完整路径。
    /// </summary>
    /// <param name="process">进程</param>
    /// <returns>exe 完整路径；无权访问或进程已退出时返回 <see langword="null"/></returns>
    internal static string? TryGetProcessImagePath(Process process)
    {
        try
        {
            // 游戏以管理员权限运行，Process.MainModule 要读进程内存会被拒绝；查询受限信息的权限就足够取路径
            using Kernel32.SafeHPROCESS handle = Kernel32.OpenProcess((uint)Kernel32.ProcessAccess.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)process.Id);
            // Vanara 5.0.5 的 out string 重载恒失败（实测 ERROR_INSUFFICIENT_BUFFER），须自己给缓冲区
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (!handle.IsInvalid && Kernel32.QueryFullProcessImageName(handle, Kernel32.PROCESS_NAME.PROCESS_NAME_WIN32, sb, ref size) && size > 0)
            {
                return Path.GetFullPath(sb.ToString(0, (int)size));
            }
        }
        catch { }
        return null;
    }



    /// <summary>
    /// 进程是否只是挂起残留，不能再当成游戏正在运行。
    /// 每次调用都读一份系统进程快照（约 2 ms），每秒轮询请用 <see cref="IsProcessEnded"/> 控制读快照的频率。
    /// </summary>
    /// <param name="process">要检查的进程。只取它的 PID，按 PID 另取一份最新快照来读，不改动这个实例的缓存。</param>
    /// <returns>
    /// 线程全部处于挂起等待、一个线程都没有，或读不到线程信息时返回 <see langword="true"/>；
    /// 仍有未挂起的线程时返回 <see langword="false"/>。
    /// </returns>
    public static bool IsProcessPending(Process process)
    {
        try
        {
            // 只看线程状态，不先判 HasExited：以前它为 true 时直接当成正在运行，Alt+F4 后的残留因此每秒被重新认回来；
            // 无权打开进程时它还会抛 Win32Exception。线程信息来自系统进程快照，不需要打开进程。
            // 有任一线程不是挂起等待，说明游戏还在跑；一个线程都没有，或进程已不在快照里（抛异常），都按残留处理。
            // 不能 Refresh 传进来的实例：首页和常驻侧的计时器、RunningGame.WindowHandle 共用同一个 Process，
            // 另一个线程 Refresh 时这边读到被清空的缓存会抛异常，在这里就成了「残留」，正在玩的游戏会被收回。
            using Process snapshot = Process.GetProcessById(process.Id);
            foreach (ProcessThread thread in snapshot.Threads)
            {
                if (thread.ThreadState is not ThreadState.Wait
                    || thread.WaitReason is not ThreadWaitReason.Suspended)
                {
                    return false;
                }
            }
            return true;
        }
        catch { }
        return true;
    }


    /// <summary>
    /// 每秒轮询游戏进程时，每隔多少次才读一次线程快照（计时器周期 1 秒，即约 5 秒一次）。
    /// </summary>
    internal const int ProcessThreadCheckInterval = 5;


    /// <summary>
    /// 游戏进程是否已经结束，供首页按钮与常驻侧每秒轮询共用。
    /// 退出码每次都查（约 0.02 ms）；「只剩挂起线程」的残留要读系统进程快照才看得出来，由调用方按
    /// <see cref="ProcessThreadCheckInterval"/> 的节奏传 <paramref name="checkThreads"/>，这种残留因此最多晚几秒收回。
    /// </summary>
    /// <param name="process">要检查的进程。</param>
    /// <param name="checkThreads">是否同时用 <see cref="IsProcessPending"/> 检查线程状态。</param>
    /// <returns>已退出，或 <paramref name="checkThreads"/> 为 true 且只剩挂起残留时返回 <see langword="true"/>。</returns>
    public static bool IsProcessEnded(Process process, bool checkThreads)
    {
        try
        {
            // 退出后句柄还被占着的残留，HasExited 同样是 true（读的是退出码），这里直接算结束
            if (process.HasExited)
            {
                return true;
            }
        }
        catch
        {
            // 无权打开进程时 HasExited 抛 Win32Exception，只能等下一次线程快照来判断
        }
        return checkThreads && IsProcessPending(process);
    }



    /// <summary>
    /// 启动游戏。使用自定义启动程序时不注入 <c>login_auth_ticket</c>（游戏由工具自行登录，配置的登录账号在此不生效）。
    /// </summary>
    /// <returns></returns>
    /// <param name="installPath">游戏所在文件夹，由 <c>moonward://</c> 链接指定；为 null 或不存在时用设置的安装目录。</param>
    /// <param name="profile">额外配置文件（config2…）；null 且 <paramref name="useNoneLaunchMethod"/> 为 false 时使用 config1 的 legacy 键。</param>
    /// <param name="useNoneLaunchMethod">「无」：不使用启动参数配置（无命令行参数、无自定义启动程序、不用 CMD 启动），仍应用 DX12 等全局开关。</param>
    /// <param name="loginUid">URL 或调用方显式指定的游戏角色 UID；优先于配置文件中的 <see cref="GameLaunchProfile.LoginUid"/>。自定义程序启动时不用于换票。</param>
    public async Task<Process?> StartGameAsync(GameId gameId, string? installPath = null, GameLaunchProfile? profile = null, bool useNoneLaunchMethod = false, long? loginUid = null)
    {
        const int ERROR_CANCELLED = 0x000004C7;
        try
        {
            if (await GetGameProcessOfAnyServerAsync(gameId) is Process existingProcess)
            {
                throw new GameRunningException(existingProcess.ProcessName, existingProcess.Id);
            }
            // 自定义游戏同样使用启动参数配置（命令行参数、自定义启动程序），但没有登录票据和 DX12 这些米哈游专有的部分
            CustomGameInfo? customGame = CustomGameService.Get(gameId.GameBiz);
            if (customGame is null)
            {
                string? gameFolder = Directory.Exists(installPath) ? installPath : GetGameInstallPath(gameId);
                LanTransferFolderState folderState = LanTransferMarker.GetState(gameFolder);
                if (folderState is not LanTransferFolderState.None)
                {
                    throw new GameFilesIncompleteException(folderState is LanTransferFolderState.Receiving, gameFolder);
                }
            }
            // 「无」：不依赖启动参数配置；否则 profile 非空用其数据，null 用 config1（legacy 键）。
            bool enableThirdPartyTool;
            string? thirdPartyToolPath;
            string? startArgument;
            if (useNoneLaunchMethod)
            {
                enableThirdPartyTool = false;
                thirdPartyToolPath = null;
                startArgument = null;
            }
            else
            {
                enableThirdPartyTool = profile?.EnableThirdPartyTool ?? AppConfig.GetEnableThirdPartyTool(gameId.GameBiz);
                thirdPartyToolPath = profile is null
                    ? GetThirdPartyToolPath(gameId)
                    : (string.IsNullOrWhiteSpace(profile.ThirdPartyToolPath) ? null
                        : IsLaunchUrl(profile.ThirdPartyToolPath) ? profile.ThirdPartyToolPath.Trim()
                        : GetFullPathIfRelativePath(profile.ThirdPartyToolPath));
                startArgument = profile is null ? AppConfig.GetStartArgument(gameId.GameBiz) : profile.Argument;
            }

            string? exe = null, arg = null, verb = null;
            if (customGame is null && Directory.Exists(installPath))
            {
                var e = Path.Join(installPath, await GetGameExeNameAsync(gameId));
                if (File.Exists(e))
                {
                    exe = e;
                }
            }
            bool thirdPartyTool = false;
            bool thirdPartyUrl = false;
            if (string.IsNullOrWhiteSpace(exe) && enableThirdPartyTool)
            {
                exe = thirdPartyToolPath;
                if (IsLaunchUrl(exe))
                {
                    if (IsAllowedLaunchUrl(exe))
                    {
                        if (!IsLaunchUrlRegistered(exe))
                        {
                            // 协议没注册时打开链接不报错，而是弹系统「选择应用」并把它当启动程序返回，首页会一直等；
                            // 也不能悄悄改为直接启动游戏（用户选的是经由该程序启动），交给调用方提示
                            throw new ThirdPartyToolUrlNotRegisteredException(exe!);
                        }
                        // 链接交给系统按协议打开，是否提权由目标程序决定
                        thirdPartyTool = true;
                        thirdPartyUrl = true;
                        verb = "";
                    }
                    else
                    {
                        // 对话框已拦住，这里兜底手改的配置：网页打开后等不到游戏，moonward:// 会拉起自己
                        _logger.LogWarning("Third party tool url is not allowed, ignored: {url}", exe);
                        exe = null;
                    }
                }
                else if (IsMoonwardExecutable(exe))
                {
                    // 对话框已拦住新选择，这里兜底旧配置：忽略并直接启动游戏，否则游戏起不来甚至无限拉起自己
                    _logger.LogWarning("Third party tool is Moonward itself, ignored: {path}", exe);
                    exe = null;
                }
                else if (File.Exists(exe))
                {
                    thirdPartyTool = true;
                    verb = Path.GetExtension(exe) is ".exe" or ".bat" ? "runas" : "";
                }
                else
                {
                    exe = null;
                    // 仅在使用默认配置时清理失效的 legacy 路径；配置文件的路径不在此清除。
                    if (profile is null)
                    {
                        SetThirdPartyToolPath(gameId, null);
                    }
                    _logger.LogWarning("Third party tool not found: {path}", thirdPartyToolPath);
                }
            }
            if (string.IsNullOrWhiteSpace(exe) && customGame is not null)
            {
                // 放在自定义启动程序之后：先填上 exe 的话，用户设的启动程序就被跳过了。
                // exe 以登记的完整路径为准，不靠安装目录 + 文件名拼
                exe = customGame.ExePath;
                if (!File.Exists(exe))
                {
                    _logger.LogWarning("Custom game exe not found: {path}", exe);
                    throw new FileNotFoundException("Game exe not found", Path.GetFileName(exe));
                }
            }
            if (string.IsNullOrWhiteSpace(exe))
            {
                var folder = GetGameInstallPath(gameId);
                var name = await GetGameExeNameAsync(gameId);
                exe = Path.Join(folder, name);
                verb = "runas";
                if (!File.Exists(exe))
                {
                    _logger.LogWarning("Game exe not found: {path}", exe);
                    throw new FileNotFoundException("Game exe not found", name);
                }
            }
            arg = startArgument?.Trim();
            // 自定义程序启动的是工具而非游戏，token 对工具无用且可能干扰其 argparse；自定义游戏没有米哈游账号
            if (!thirdPartyTool && customGame is null)
            {
                long resolvedLoginUid = ResolveLoginUid(gameId.GameBiz, profile, useNoneLaunchMethod, loginUid);
                if (resolvedLoginUid > 0)
                {
                    GameRecordRole? role = _gameRecordService.GetGameRoles(gameId.GameBiz)
                        .FirstOrDefault(r => r.Uid == resolvedLoginUid);
                    if (role is null)
                    {
                        _logger.LogWarning("Login account role not found (biz={Biz}, uid={Uid})", gameId.GameBiz, resolvedLoginUid);
                    }
                    else
                    {
                        string? ticket = await _gameAuthLoginService.CreateAuthTicketByGameRoleAsync(gameId, role);
                        if (!string.IsNullOrWhiteSpace(ticket))
                        {
                            arg += $" login_auth_ticket={ticket}";
                        }
                    }
                }
                else if (AppConfig.EnableLoginAuthTicket is true)
                {
                    string? ticket = await _gameAuthLoginService.CreateAuthTicketByGameBiz(gameId);
                    if (!string.IsNullOrWhiteSpace(ticket))
                    {
                        arg += $" login_auth_ticket={ticket}";
                    }
                }
            }
            // -popupwindow 与 -use-d3d12 是米哈游游戏（Unity）的参数，别的游戏未必认，自定义游戏要用就自己写进启动参数。
            // 自定义启动程序同理：一条龙、三月七遇到不认识的参数会报错退出，BetterGI 会把它当成配置组名；工具会转交参数的话也由用户自己写
            bool appendGameArgument = customGame is null && !thirdPartyTool;
            if (appendGameArgument && AppConfig.GetUsePopupWindow(gameId.GameBiz))
            {
                arg += " -popupwindow";
            }
            if (appendGameArgument && ShouldAppendAutoDx12(gameId.GameBiz, profile, useNoneLaunchMethod))
            {
                arg += " -use-d3d12";
            }
            if (thirdPartyUrl)
            {
                // 按协议打开链接没有命令行，参数无处可传；对话框里也禁用了参数输入
                arg = null;
            }

            if (gameId.GameBiz.Game is GameBiz.hk4e)
            {
                GameSettingService.SetGenshinEnableHDR(gameId.GameBiz, AppConfig.EnableGenshinHDR);
            }
            // 经自定义启动程序启动时，游戏由那个程序拉起，这里不处理
            bool raisePriority = !thirdPartyTool && ResolveRaisePriority(gameId.GameBiz, profile, useNoneLaunchMethod);
            if (raisePriority && customGame is null && !IsConfiguredInstallFolder(gameId, Path.GetDirectoryName(exe)))
            {
                // 链接可以指定任意文件夹，不能让里面的同名程序借 Moonward 的 UAC 提示拿到管理员权限。
                // 按普通方式启动，要不要提权由程序自己请求，UAC 上显示的也是它自己
                _logger.LogWarning("Game folder is not the configured one, priority is not changed: {path}", exe);
                raisePriority = false;
            }
            string gameExe = exe!;
            bool startWithCmd = !thirdPartyTool && ResolveStartWithCmd(gameId.GameBiz, profile, useNoneLaunchMethod);
            if (startWithCmd)
            {
                arg = $"""/c start "" /d "{Path.GetDirectoryName(exe)}" "{exe}" {arg}""";
                exe = "cmd.exe";
            }
            _logger.LogInformation("Start game ({biz})\r\npath: {exe}\r\narg: {arg}", gameId.GameBiz, exe, MaskLoginAuthTicket(arg));
            if (raisePriority && customGame is null)
            {
                // 改优先级要管理员权限，把游戏也交给那个提权的进程启动，只弹一次 UAC。
                // 它会运行到设置完优先级，游戏进程在这期间按进程名找
                Process? booster = GamePriorityBooster.StartGame(gameExe, exe!, arg);
                Task<Process?> findGame = _playTimeRecorderService.StartProcessToLogAsync(gameId, booster);
                if (booster is not null && await Task.WhenAny(findGame, booster.WaitForExitAsync()) != findGame && booster.ExitCode != 0)
                {
                    // 游戏没能启动，不必再等。那个进程不显示提示，在这里抛出，由调用方按普通的启动失败提示；
                    // 错误码是「用户取消」时仍按取消处理
                    throw new Win32Exception(booster.ExitCode);
                }
                return await findGame;
            }
            var info = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arg,
                UseShellExecute = true,
                Verb = verb,
                WorkingDirectory = thirdPartyUrl ? null : Path.GetDirectoryName(exe),
            };
            Process? process;
            try
            {
                process = Process.Start(info);
            }
            catch (Win32Exception ex) when (thirdPartyUrl && ex.NativeErrorCode != ERROR_CANCELLED)
            {
                // 协议还在注册表里而对应程序已删掉（卸载没清干净）时打开失败（实测 CO_E_APPNOTFOUND），与未注册同样提示；
                // 取消了目标程序的 UAC 仍按原逻辑当作用户取消
                throw new ThirdPartyToolUrlNotRegisteredException(exe, ex);
            }
            if (raisePriority)
            {
                AttachPriorityBooster(gameExe);
            }
            if (thirdPartyTool || startWithCmd)
            {
                // 自定义启动程序与 CMD 只是中转，游戏进程要另外按进程名找；自定义启动程序（或它转交给的同一程序已运行实例）
                // 存活期间一直等它拉起游戏。ShellExecute 打开 .url 等非可执行文件时可能拿不到进程（返回 null），此时也要找，只是按固定时长。
                // 链接常拿不到进程，冷启动又慢，按更长时长找。
                return await _playTimeRecorderService.StartProcessToLogAsync(gameId, thirdPartyTool ? process : null,
                    thirdPartyUrl ? LaunchUrlGameWaitTimeout : null,
                    thirdPartyTool ? GetThirdPartyToolImagePath(exe, thirdPartyUrl, process) : null);
            }
            if (process != null)
            {
                await _playTimeRecorderService.StartProcessToLogAsync(gameId, process.Id);
                return process;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            // Operation canceled
            _logger.LogInformation("Start game operation canceled.");
        }
        return null;
    }


    /// <summary>
    /// 文件夹是否就是设置里的游戏安装目录。
    /// </summary>
    /// <param name="gameId">游戏。</param>
    /// <param name="folder">要比较的文件夹，完整路径。</param>
    /// <returns>是同一个文件夹时为 true；没有设置安装目录时为 false。</returns>
    private static bool IsConfiguredInstallFolder(GameId gameId, string? folder)
    {
        string? installPath = GetGameInstallPath(gameId);
        return !string.IsNullOrWhiteSpace(folder) && !string.IsNullOrWhiteSpace(installPath)
            && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(installPath)), StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// 为刚启动的自定义游戏提高优先级。失败只记日志，不影响已经启动的游戏。
    /// </summary>
    /// <param name="gameExe">游戏 exe 的完整路径。</param>
    private void AttachPriorityBooster(string gameExe)
    {
        try
        {
            GamePriorityBooster.Attach(gameExe);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start process to raise game priority: {path}", gameExe);
        }
    }


    /// <summary>
    /// 把启动参数里的 <c>login_auth_ticket</c> 打码后再写日志。
    /// 票据能直接登录游戏账号，而用户报问题时常整份贴出日志，故记录的一律是掩码值。
    /// </summary>
    /// <param name="arg">实际传给游戏的启动参数。</param>
    /// <returns>票据值替换为 <c>***</c> 后的参数；无票据时原样返回。</returns>
    internal static string? MaskLoginAuthTicket(string? arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return arg;
        }
        return LoginAuthTicketRegex().Replace(arg, "login_auth_ticket=***");
    }


    /// <summary>CMD 启动会把参数再包一层引号，故票据值以空白或引号为界。</summary>
    [GeneratedRegex("""login_auth_ticket=[^\s"]+""")]
    private static partial Regex LoginAuthTicketRegex();


    /// <summary>
    /// 解析本次启动是否使用 CMD 启动游戏（按配置文件保存）。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="profile">额外配置文件；null 表示 config1（legacy 键）。</param>
    /// <param name="useNoneLaunchMethod">「无」启动方式：不使用任何配置文件，也不使用 CMD。</param>
    /// <returns>是否使用 CMD 启动。</returns>
    internal static bool ResolveStartWithCmd(GameBiz biz, GameLaunchProfile? profile, bool useNoneLaunchMethod)
    {
        if (useNoneLaunchMethod)
        {
            return false;
        }
        bool? value = profile is null ? AppConfig.GetDefaultLaunchProfileStartWithCmd(biz) : profile.StartWithCmd;
        // 旧版为全局开关，配置文件从未保存过该项时沿用旧值，升级后行为不变
        return value ?? AppConfig.StartGameWithCMD;
    }


    /// <summary>
    /// 解析本次启动后是否提高游戏的进程优先级（按配置文件保存）。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="profile">额外配置文件；null 表示 config1（legacy 键）。</param>
    /// <param name="useNoneLaunchMethod">「无」启动方式：不使用任何配置文件，也不提高优先级。</param>
    /// <returns>是否提高优先级。</returns>
    internal static bool ResolveRaisePriority(GameBiz biz, GameLaunchProfile? profile, bool useNoneLaunchMethod)
    {
        return !useNoneLaunchMethod && (profile?.RaisePriority ?? AppConfig.GetDefaultLaunchProfileRaisePriority(biz));
    }


    /// <summary>
    /// 解析启动时用于 auth ticket 登录的游戏角色 UID。
    /// 优先级：显式参数 → 额外配置 LoginUid → config1 legacy 键 → 0（不指定）。
    /// 「无」启动方式且无显式 uid 时不读取配置登录账号。
    /// </summary>
    internal static long ResolveLoginUid(GameBiz biz, GameLaunchProfile? profile, bool useNoneLaunchMethod, long? explicitLoginUid)
    {
        if (explicitLoginUid is > 0)
        {
            return explicitLoginUid.Value;
        }
        if (useNoneLaunchMethod)
        {
            return 0;
        }
        if (profile?.LoginUid is > 0)
        {
            return profile.LoginUid.Value;
        }
        // profile 为 null 表示 config1（legacy）
        if (profile is null)
        {
            return AppConfig.GetDefaultLaunchLoginUid(biz);
        }
        return 0;
    }


    /// <summary>
    /// 是否在本次启动附加全局 DX12 参数 <c>-use-d3d12</c>。
    /// 全局未开启则否；「无」始终跟随全局；具体配置文件可通过 <see cref="GameLaunchProfile.SkipAutoDx12"/> 单独跳过。
    /// </summary>
    private static bool ShouldAppendAutoDx12(GameBiz biz, GameLaunchProfile? profile, bool useNoneLaunchMethod)
    {
        if (!AppConfig.GetEnableDX12(biz))
        {
            return false;
        }
        if (useNoneLaunchMethod)
        {
            return true;
        }
        return !(profile?.SkipAutoDx12 ?? AppConfig.GetDefaultLaunchProfileSkipAutoDx12(biz));
    }


    /// <summary>
    /// 修改游戏安装目录
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="path"></param>
    /// <returns></returns>
    public static string? ChangeGameInstallPath(GameId gameId, string? path)
    {
        return ChangeGameInstallPath(gameId.GameBiz, path);
    }


    /// <summary>
    /// 修改游戏安装目录
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="path"></param>
    /// <returns></returns>
    public static string? ChangeGameInstallPath(GameBiz gameBiz, string? path)
    {
        if (Directory.Exists(path))
        {
            path = Path.GetFullPath(path);
            string relativePath = GetRelativePathIfInRemovableStorage(path, out bool removable);
            AppConfig.SetGameInstallPath(gameBiz, relativePath);
            AppConfig.SetGameInstallPathRemovable(gameBiz, removable);
        }
        else
        {
            // 清除前记下原路径：软件内安装（含硬链接）的游戏不在官方启动器注册表里，自动查找要靠它找回
            string? previousPath = AppConfig.GetGameInstallPath(gameBiz);
            if (!string.IsNullOrWhiteSpace(previousPath))
            {
                AppConfig.SetLastGameInstallPath(gameBiz, previousPath);
            }
            path = null;
            AppConfig.SetGameInstallPath(gameBiz, null);
            AppConfig.SetGameInstallPathRemovable(gameBiz, false);
        }
        return path;
    }



    /// <summary>
    /// 如果安装在可移动存储设备中，获取相对路径
    /// </summary>
    /// <param name="path"></param>
    /// <param name="removableStorage"></param>
    /// <returns></returns>
    public static string GetRelativePathIfInRemovableStorage(string path, out bool removableStorage)
    {
        removableStorage = DriveHelper.IsDeviceRemovableOrOnUSB(path);
        if (removableStorage && Path.GetPathRoot(AppConfig.MoonwardExecutePath) == Path.GetPathRoot(path))
        {
            path = Path.GetRelativePath(Path.GetDirectoryName(AppConfig.ConfigPath)!, path);
        }
        return path;
    }



    /// <summary>
    /// 如果安装在可移动存储设备中，获取完整路径
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    public static string GetFullPathIfRelativePath(string path)
    {
        if (Path.IsPathFullyQualified(path))
        {
            return Path.GetFullPath(path);
        }
        else
        {
            return Path.GetFullPath(path, Path.GetDirectoryName(AppConfig.ConfigPath)!);
        }
    }




    /// <summary>
    /// 获取第三方工具路径
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetThirdPartyToolPath(GameId gameId)
    {
        string? path = AppConfig.GetThirdPartyToolPath(gameId.GameBiz);
        if (IsLaunchUrl(path))
        {
            // 链接不是文件，不能按路径补全或判存在，否则会被当成失效路径清掉
            return path!.Trim();
        }
        if (!string.IsNullOrWhiteSpace(path))
        {
            path = GetFullPathIfRelativePath(path);
        }
        if (File.Exists(path))
        {
            return path;
        }
        else
        {
            AppConfig.SetThirdPartyToolPath(gameId.GameBiz, null);
            return null;
        }
    }


    /// <summary>
    /// 设置第三方工具路径
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="path"></param>
    /// <returns></returns>
    public static string? SetThirdPartyToolPath(GameId gameId, string? path)
    {
        if (IsLaunchUrl(path))
        {
            path = path!.Trim();
            AppConfig.SetThirdPartyToolPath(gameId.GameBiz, path);
        }
        else if (File.Exists(path))
        {
            path = Path.GetFullPath(path);
            string relativePath = GetRelativePathIfInRemovableStorage(path, out bool removable);
            AppConfig.SetThirdPartyToolPath(gameId.GameBiz, relativePath);
        }
        else
        {
            path = null;
            AppConfig.SetThirdPartyToolPath(gameId.GameBiz, null);
        }
        return path;
    }


    /// <summary>
    /// 判断文件是否为 Moonward 本体：当前运行的 exe，或另一份 Moonward（便携版、Debug 构建等）。
    /// 设为自定义启动程序时，新实例只会把激活转回已运行的实例，游戏不会启动；
    /// 启动参数带 <c>startgame</c> 时还会按同一配置一层层拉起自己，直到资源耗尽。
    /// </summary>
    /// <param name="path">自定义启动程序路径，可为相对路径（可移动存储）。</param>
    /// <returns>是 Moonward 本体时返回 <see langword="true"/>；路径为空、文件不存在或读取失败时返回 <see langword="false"/>。</returns>
    public static bool IsMoonwardExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        try
        {
            path = GetFullPathIfRelativePath(path);
            if (!File.Exists(path))
            {
                return false;
            }
            string self = Path.GetFullPath(AppConfig.MoonwardExecutePath);
            if (string.Equals(path, self, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFileName(path), Path.GetFileName(self), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // 改过文件名的副本按产品名识别
            string? product = FileVersionInfo.GetVersionInfo(path).ProductName;
            return !string.IsNullOrWhiteSpace(product)
                && string.Equals(product, FileVersionInfo.GetVersionInfo(self).ProductName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// 不能作为自定义启动链接的协议：网页打开后不会拉起游戏（file 链接不算链接，见 <see cref="IsLaunchUrl"/>）；
    /// Moonward 自己的协议（含上游 starward://）会转回本程序，<c>startgame</c> 时还会一层层拉起自己。
    /// </summary>
    private static readonly HashSet<string> DisallowedLaunchUrlSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        Uri.UriSchemeHttp,
        Uri.UriSchemeHttps,
        "moonward",
        "starward",
    };


    /// <summary>
    /// 通过链接启动且拿不到中转进程时查找游戏进程的时长。链接的目标程序本该自动拉起游戏，
    /// 但冷启动（如胡桃工具箱加载元数据）常超过启动程序的默认 12 秒。
    /// </summary>
    private static readonly TimeSpan LaunchUrlGameWaitTimeout = TimeSpan.FromSeconds(90);


    /// <summary>
    /// 自定义启动程序是否为链接（URL 协议）形式，如 <c>hutao://launch</c>。只看形式，不判断能否使用。
    /// </summary>
    /// <param name="value">自定义启动程序路径或链接。</param>
    /// <returns>是带协议名的绝对 URI 且不是文件路径时返回 <see langword="true"/>；盘符路径（<c>C:\…</c>）的协议名只有一个字母，不算。</returns>
    public static bool IsLaunchUrl(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri)
            && uri.Scheme.Length > 1
            && !uri.IsFile;
    }


    /// <summary>
    /// 链接能否作为自定义启动程序：须为 <see cref="IsLaunchUrl"/> 形式，且不是 <see cref="DisallowedLaunchUrlSchemes"/> 中的协议。
    /// </summary>
    /// <param name="value">用户输入或已保存的链接。</param>
    /// <returns>可以使用时返回 <see langword="true"/>。</returns>
    public static bool IsAllowedLaunchUrl(string? value)
    {
        return IsLaunchUrl(value)
            && Uri.TryCreate(value!.Trim(), UriKind.Absolute, out Uri? uri)
            && !DisallowedLaunchUrlSchemes.Contains(uri.Scheme);
    }


    /// <summary>
    /// 系统里是否有程序注册了链接的协议。普通程序写注册表注册的（如胡桃安装版 <c>hutao:</c>）与打包应用声明的（如 <c>ms-settings:</c>）都能查到。
    /// </summary>
    /// <param name="value">链接。</param>
    /// <returns>查到协议关联时返回 <see langword="true"/>；不是链接或查不到时返回 <see langword="false"/>。</returns>
    public static bool IsLaunchUrlRegistered(string? value)
    {
        if (!IsLaunchUrl(value) || !Uri.TryCreate(value!.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }
        try
        {
            // 查 ProgID：实测（Win11 26200）普通程序注册的（hutao）与打包应用的（ms-settings）都能查到，未注册的返回 ERROR_NO_ASSOCIATION。
            // 不能查 AppId（普通程序注册的协议没有，会误判为未注册），也不能查命令行 / 可执行文件（带 IS_PROTOCOL 时对所有协议都失败）
            var sb = new StringBuilder(1024);
            uint length = (uint)sb.Capacity;
            return ShlwApi.AssocQueryString(ShlwApi.ASSOCF.ASSOCF_IS_PROTOCOL | ShlwApi.ASSOCF.ASSOCF_INIT_IGNOREUNKNOWN,
                ShlwApi.ASSOCSTR.ASSOCSTR_PROGID, uri.Scheme, null, sb, ref length).Succeeded;
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// 取刚启动的自定义启动程序的 exe 完整路径。单实例程序（如常驻托盘的胡桃工具箱）已在运行时，
    /// 新实例把请求转交给已有实例后马上退出，之后要按此路径找到已有实例继续等它拉起游戏。
    /// </summary>
    /// <param name="exe">启动时打开的文件或链接。</param>
    /// <param name="isUrl"><paramref name="exe"/> 是否为链接。</param>
    /// <param name="process">打开后拿到的进程，可为 <see langword="null"/>。</param>
    /// <returns>exe 完整路径；拿不到，或是系统目录下的程序（不代表启动程序本身）时返回 <see langword="null"/>。</returns>
    private static string? GetThirdPartyToolImagePath(string? exe, bool isUrl, Process? process)
    {
        try
        {
            // 进程一退出就读不到路径（实测 QueryFullProcessImageName 返回错误 31），链接、.lnk 只能趁刚启动时读
            string? path = process is null ? null : TryGetProcessImagePath(process);
            if (path is null && !isUrl && string.Equals(Path.GetExtension(exe), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                path = Path.GetFullPath(exe!);
            }
            // .bat 拿到的是 cmd.exe；系统程序随时可能有无关的实例在运行，按路径跟随会一直等下去
            string windows = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) + Path.DirectorySeparatorChar;
            if (path is not null && path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return path;
        }
        catch
        {
            return null;
        }
    }




}

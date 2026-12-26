using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.GameInstall;
using Starward.Features.GameLauncher;
using Starward.Helpers;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 局域网传输与已安装游戏的衔接：找出能发送的游戏、决定保存位置、收完后登记为安装位置。
/// </summary>
internal static partial class LanTransferGame
{

    private const string ConfigFileName = "config.ini";

    /// <summary>马上要改动的游戏目录，只在界面线程使用。</summary>
    private static readonly List<string> _changingPaths = [];


    /// <summary>
    /// 本机已安装、可以发送的游戏。没有版本记录（没装完）和磁盘已拔出的不列出。
    /// </summary>
    /// <returns>按 <see cref="GameBiz.AllGameBizs"/> 的顺序排列。</returns>
    public static List<(GameId GameId, string InstallPath, Version Version)> GetInstalledGames()
    {
        List<(GameId, string, Version)> games = [];
        foreach (GameBiz biz in GameBiz.AllGameBizs)
        {
            if (GetGameId(biz, null) is GameId gameId
                && GameLauncherService.GetGameInstallPath(gameId, out bool storageRemoved) is string path
                && !storageRemoved
                && GetVersion(path) is Version version)
            {
                games.Add((gameId, Path.GetFullPath(path), version));
            }
        }
        return games;
    }


    /// <summary>
    /// 由区服标识得到 <see cref="GameId"/>。
    /// </summary>
    /// <param name="biz">对方给出的区服标识，也可能是本机版本还不认识的游戏。</param>
    /// <param name="id">对方给出的游戏 ID，只有崩坏3国际服需要。</param>
    /// <returns>本机不支持这个游戏时为 <see langword="null"/>。</returns>
    public static GameId? GetGameId(string? biz, string? id)
    {
        if (!GameBiz.AllGameBizs.Any(x => x.Value == biz) || GameId.FromGameBiz(biz!) is not GameId gameId)
        {
            return null;
        }
        if (gameId.GameBiz == GameBiz.bh3_global)
        {
            // 与主界面一致：本机选过区服就用本机的
            string? selected = AppConfig.LastGameIdOfBH3Global;
            if (!string.IsNullOrWhiteSpace(selected))
            {
                gameId.Id = selected;
            }
            else if (id is not null && GameIdRegex().IsMatch(id))
            {
                gameId.Id = id;
            }
        }
        return gameId;
    }


    [GeneratedRegex("^[0-9A-Za-z]{1,32}$")]
    private static partial Regex GameIdRegex();


    /// <summary>
    /// 游戏的默认保存位置：已安装时就是安装位置（只更新有变化的文件），否则与安装游戏时的默认目录一致。
    /// </summary>
    public static string GetDefaultPath(GameId gameId)
    {
        if (GameLauncherService.GetGameInstallPath(gameId, out bool storageRemoved) is string path && !storageRemoved)
        {
            return Path.GetFullPath(path);
        }
        string? folder = AppConfig.DefaultGameInstallationPath;
        if (!Directory.Exists(folder))
        {
            folder = GameLauncherService.GetFallbackGameInstallationFolder();
            // 默认的父目录在 Program Files 下，安装游戏时由提权的服务写入，这里是普通权限，写不进去
            if (!AppConfig.IsAdmin && !AppConfig.IsAppInRemovableStorage && GetLargestDrive() is string drive)
            {
                folder = Path.Combine(drive, "Games");
            }
        }
        return Path.GetFullPath(Path.Combine(folder, gameId.GameBiz.Value));
    }


    /// <summary>剩余空间最大的固定磁盘。</summary>
    private static string? GetLargestDrive()
    {
        try
        {
            return DriveInfo.GetDrives().Where(x => x is { DriveType: DriveType.Fixed, IsReady: true }).MaxBy(x => x.AvailableFreeSpace)?.RootDirectory.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }


    /// <summary>
    /// 用户选了一个文件夹后，游戏实际保存到哪里：选中的就是游戏目录时直接用，否则在里面新建以区服命名的文件夹。
    /// </summary>
    public static string GetPathInFolder(GameId gameId, string folder)
    {
        string name = gameId.GameBiz.Value;
        if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), name, StringComparison.OrdinalIgnoreCase)
            || File.Exists(Path.Join(folder, GameLauncherService.GetGameExeName(gameId.GameBiz) ?? ConfigFileName)))
        {
            return Path.GetFullPath(folder);
        }
        return Path.GetFullPath(Path.Combine(folder, name));
    }


    /// <summary>
    /// 保存到这个位置时，能否和其他区服通过硬链接共用文件。条件与安装游戏时一致，用户在那里选过不共用时不共用。
    /// </summary>
    public static bool CanLink(GameId gameId, string path)
    {
        return GameFeatureConfig.FromGameId(gameId).SupportHardLink
            && (AppConfig.GetGameInstallHardLink(gameId.GameBiz) ?? true)
            && SupportsHardLink(path);
    }


    /// <summary>
    /// 本机同一磁盘上，同一游戏其他区服的安装位置。
    /// </summary>
    /// <param name="gameId">要接收的区服。</param>
    /// <param name="path">它的保存位置。</param>
    public static List<string> GetOtherServerFolders(GameId gameId, string path)
    {
        List<string> folders = [];
        foreach (GameBiz biz in GameBiz.AllGameBizs.Where(x => x.Game == gameId.GameBiz.Game && x != gameId.GameBiz))
        {
            if (GameLauncherService.GetGameInstallPath(biz) is string folder
                && string.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(folder))
            {
                folders.Add(Path.GetFullPath(folder));
            }
        }
        return folders;
    }


    private static bool SupportsHardLink(string path)
    {
        try
        {
            return DriveHelper.GetDriveFormat(path) is "NTFS";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }


    /// <summary>
    /// 检查能否把游戏保存到这个位置。
    /// </summary>
    /// <returns>不能保存的原因，可以时为 <see langword="null"/>。</returns>
    public static async Task<string?> CheckPathAsync(GameId gameId, string path)
    {
        if (DriveHelper.GetDriveType(path) is DriveType.Network && !new Uri(path).IsUnc)
        {
            return Lang.InstallGameDialog_MappedNetworkDrivesAreNotSupportedPleaseUseANetworkSharePathStartingWithDoubleBackslashes;
        }
        if (Path.GetPathRoot(path) == path)
        {
            return Lang.LauncherPage_PleaseDoNotSelectTheRootDirectoryOfADrive;
        }
        if (ReadConfig(path) is string config && GameBizRegex().Match(config) is { Success: true } match && match.Groups[1].Value != gameId.GameBiz.Value)
        {
            return Lang.LanTransfer_Error_OtherServer;
        }
        if (IsTaskRunning(gameId))
        {
            return string.Format(Lang.DownloadGamePage_TheDownloadTaskOfGameIsAlreadyRunning, gameId.GameBiz.ToGameName());
        }
        if (LanTransferMarker.GetState(path) is LanTransferFolderState.Receiving)
        {
            return Lang.LanTransfer_GameIsReceiving;
        }
        // 只有写进正在使用的安装位置时才有影响
        if (IsSamePath(GameLauncherService.GetGameInstallPath(gameId), path)
            && await AppConfig.GetService<GameLauncherService>().GetGameProcessAsync(gameId) is { } process)
        {
            process.Dispose();
            return Lang.LauncherPage_GameIsRunning;
        }
        return null;
    }


    /// <summary>
    /// 游戏正在安装、更新或修复，此时的文件不完整。
    /// </summary>
    public static bool IsTaskRunning(GameId gameId)
    {
        return AppConfig.GetService<GameInstallService>().GetGameInstallTask(gameId) is { State: not GameInstallState.Stop and not GameInstallState.Finish and not GameInstallState.Error };
    }


    /// <summary>
    /// 登记马上要改动的游戏目录，任务真正开始之前也不能发送。每次调用都要有对应的 <see cref="EndChange"/>。
    /// </summary>
    public static void BeginChange(IEnumerable<string> paths) => _changingPaths.AddRange(paths);


    public static void EndChange(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            _changingPaths.Remove(path);
        }
    }


    /// <summary>
    /// 现在不能发送这个游戏的原因：正在或马上要安装、更新、卸载，正在接收，或者上次接收、更新、修复没有完成，此时的文件不完整。
    /// </summary>
    /// <returns>可以发送时为 <see langword="null"/>。</returns>
    public static string? GetBlockedText(GameId gameId, string path)
    {
        // 接收期间目录也登记在 _changingPaths 里，要先看标记才能给出准确的原因
        LanTransferFolderState state = LanTransferMarker.GetState(path);
        if (state is LanTransferFolderState.Receiving)
        {
            return Lang.LanTransfer_GameIsReceiving;
        }
        if (IsTaskRunning(gameId) || _changingPaths.Any(x => IsSamePath(x, path)))
        {
            return string.Format(Lang.DownloadGamePage_TheDownloadTaskOfGameIsAlreadyRunning, gameId.GameBiz.ToGameName());
        }
        if (state is LanTransferFolderState.Incomplete)
        {
            return Lang.LanTransfer_GameIncomplete;
        }
        return GameInstallMarker.IsIncomplete(path) ? Lang.LanTransfer_GameUpdateIncomplete : null;
    }


    /// <summary>
    /// 登记为游戏的安装位置。本机已经装在别处时不改动，由用户自己决定用哪一份。
    /// </summary>
    /// <param name="gameId">游戏。</param>
    /// <param name="path">收完的游戏目录。</param>
    /// <param name="existingPath">没有改动时，本机原来的安装位置。</param>
    /// <returns>现在的安装位置就是 <paramref name="path"/>。</returns>
    public static bool Register(GameId gameId, string path, out string? existingPath)
    {
        existingPath = GameLauncherService.GetGameInstallPath(gameId);
        if (IsSamePath(existingPath, path))
        {
            return true;
        }
        if (existingPath is not null)
        {
            return false;
        }
        GameLauncherService.ChangeGameInstallPath(gameId, path);
        if (gameId.GameBiz == GameBiz.bh3_global && string.IsNullOrWhiteSpace(AppConfig.LastGameIdOfBH3Global))
        {
            AppConfig.LastGameIdOfBH3Global = gameId.Id;
        }
        return true;
    }


    /// <summary>
    /// 开始「修复游戏」，按官方清单检查收到的文件。
    /// </summary>
    /// <param name="gameId">游戏。</param>
    /// <param name="path">安装位置。</param>
    /// <param name="previousVersion">
    /// 接收之前本机装的版本。修复时按版本记录判断哪些文件是新版本已经移除的，
    /// 所以先把记录改回旧版本，让它把旧文件清理掉，修复完成后会写成最新版本。
    /// </param>
    /// <returns>修复任务，没能开始时为 <see langword="null"/>。</returns>
    public static async Task<GameInstallContext?> StartRepairAsync(GameId gameId, string path, Version? previousVersion)
    {
        AudioLanguage audio = await AppConfig.GetService<GamePackageService>().GetAudioLanguageAsync(gameId, path);
        Version? version = GetVersion(path);
        bool changed = previousVersion is not null && previousVersion < version && TryWriteVersion(path, previousVersion);
        GameInstallContext? task = null;
        try
        {
            task = await AppConfig.GetService<GameInstallService>().StartRepairAsync(gameId, path, audio);
            if (task?.State is GameInstallState.Stop or GameInstallState.Error)
            {
                task = null;
            }
            return task;
        }
        finally
        {
            if (changed && task is null)
            {
                TryWriteVersion(path, version!);
            }
        }
    }


    /// <summary>
    /// 游戏目录里记录的版本。
    /// </summary>
    /// <returns>没有记录或读取失败时为 <see langword="null"/>。</returns>
    public static Version? GetVersion(string path)
    {
        return ReadConfig(path) is string config && GameVersionRegex().Matches(config) is { Count: > 0 } matches && Version.TryParse(matches[^1].Groups[1].Value, out Version? version) ? version : null;
    }


    public static bool IsSamePath(string? path1, string? path2)
    {
        return path1 is not null && path2 is not null
            && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path1)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(path2)), StringComparison.OrdinalIgnoreCase);
    }


    private static string? ReadConfig(string path)
    {
        try
        {
            string file = Path.Join(path, ConfigFileName);
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }


    private static bool TryWriteVersion(string path, Version version)
    {
        try
        {
            if (ReadConfig(path) is not string config)
            {
                return false;
            }
            File.WriteAllText(Path.Join(path, ConfigFileName), GameVersionRegex().Replace(config, $"game_version={version}"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }


    [GeneratedRegex(@"^game_version=([0-9.]+)", RegexOptions.Multiline)]
    private static partial Regex GameVersionRegex();


    [GeneratedRegex(@"^game_biz=(\S+)", RegexOptions.Multiline)]
    private static partial Regex GameBizRegex();

}

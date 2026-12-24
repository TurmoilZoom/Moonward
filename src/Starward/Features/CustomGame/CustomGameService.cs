using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Core;
using Starward.Features.GameLauncher;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Starward.Features.CustomGame;

/// <summary>
/// 自定义游戏（不由 HoYoPlay 接口下发、用户自己添加）的增删改查与图标导入。
/// <para>
/// 每个自定义游戏占用一个 <see cref="GameBiz"/>（<c>custom_{id}</c>），安装目录、自定义背景、启动参数配置、
/// 游玩时长等按区服保存的设置直接复用，不新增数据库表。启动走 <see cref="GameLauncherService.StartGameAsync"/> 的通用流程。
/// </para>
/// </summary>
public static class CustomGameService
{

    private static readonly ILogger _logger = AppConfig.GetLogger<CustomGameInfo>();


    /// <summary>
    /// 图标落盘尺寸。顶部图标栏 40 DIP 在 200% 缩放下是 80 物理像素，卡片悬停层也是 40 DIP，256 足够且不大。
    /// </summary>
    public const int IconSize = 256;


    /// <summary>
    /// 全部自定义游戏的内存副本，避免每次查询都读设置、反序列化。
    /// </summary>
    private static List<CustomGameInfo>? _cache;


    /// <summary>
    /// 由内部 id 拼出区服值。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <returns>形如 <c>custom_ab12…</c> 的区服。</returns>
    public static GameBiz ToGameBiz(string id) => new(GameBiz.CustomPrefix + id);


    /// <summary>
    /// 读取全部自定义游戏。
    /// </summary>
    /// <returns>按添加顺序排列的列表；数据损坏时为空列表。不要直接修改返回的列表。</returns>
    public static IReadOnlyList<CustomGameInfo> GetAll()
    {
        if (_cache is not null)
        {
            return _cache;
        }
        string? json = AppConfig.CustomGames;
        if (string.IsNullOrWhiteSpace(json))
        {
            return _cache = [];
        }
        try
        {
            return _cache = JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.ListCustomGameInfo) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deserialize custom games");
            return _cache = [];
        }
    }


    /// <summary>
    /// 保存全部自定义游戏。
    /// </summary>
    /// <param name="list">要保存的列表。</param>
    private static void Save(List<CustomGameInfo> list)
    {
        _cache = list;
        AppConfig.CustomGames = JsonSerializer.Serialize(list, CustomGameJsonContext.Default.ListCustomGameInfo);
    }


    /// <summary>
    /// 取指定区服对应的自定义游戏。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>不是自定义游戏或已被删除时为 <see langword="null"/>。</returns>
    public static CustomGameInfo? Get(GameBiz gameBiz)
    {
        if (!gameBiz.IsCustom)
        {
            return null;
        }
        string id = gameBiz.CustomGameId;
        return GetAll().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
    }


    /// <summary>
    /// 区服是否可用：官方区服，或仍在列表里的自定义游戏。
    /// <see cref="GameBiz.IsKnown"/> 对自定义游戏只看格式，删掉的自定义游戏（游玩记录还在库里）要靠这里排除。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>可用时返回 <see langword="true"/>。</returns>
    public static bool IsAvailable(GameBiz gameBiz) => gameBiz.IsCustom ? Get(gameBiz) is not null : gameBiz.IsKnown();


    /// <summary>
    /// 自定义游戏的显示名称，取不到时为空字符串。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>显示名称。</returns>
    public static string GetName(GameBiz gameBiz) => Get(gameBiz)?.Name ?? "";


    /// <summary>
    /// 自定义游戏的可执行文件名（含 <c>.exe</c>），按进程名查找、记录游玩时长用。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>文件名；找不到时为 <see langword="null"/>。</returns>
    public static string? GetExeName(GameBiz gameBiz)
    {
        string? path = Get(gameBiz)?.ExePath;
        return string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);
    }


    /// <summary>
    /// 图标目录：数据目录下的 <c>custom_game\icons</c>（不在「清除缓存」的范围内）。
    /// </summary>
    private static string GetIconFolder() => Path.Join(AppConfig.CacheFolder, "custom_game", "icons");


    /// <summary>
    /// 图标的完整路径，供界面直接用 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/> 加载。
    /// <para>
    /// 不要转成 <c>AbsoluteUri</c> 字符串：数据目录可能带非 ASCII 字符，转义成 <c>%E8%BE%93…</c> 后
    /// WinUI 解析该 <c>file:///</c> 地址会解码失败，图标位留空。直接给绝对路径（与首页背景的用法一致）才可靠。
    /// </para>
    /// </summary>
    /// <param name="info">自定义游戏。</param>
    /// <returns>图标路径；没有图标或文件不存在时为 <see langword="null"/>。</returns>
    public static string? GetIconFilePath(CustomGameInfo? info)
    {
        if (string.IsNullOrWhiteSpace(info?.IconFile))
        {
            return null;
        }
        string path = Path.Join(GetIconFolder(), info.IconFile);
        return File.Exists(path) ? path : null;
    }


    /// <summary>
    /// 新增一个自定义游戏：登记 id、导入图标与背景，把安装目录写进按区服保存的设置，并固定到顶部图标栏。
    /// </summary>
    /// <param name="name">显示名称，为空时用 exe 文件名。</param>
    /// <param name="exePath">可执行文件完整路径。</param>
    /// <param name="iconSource">用户选择的图标文件；为空时从 exe 提取。</param>
    /// <param name="backgroundFile">已导入数据目录 <c>bg</c> 的背景文件名，可为空。</param>
    /// <param name="restoreId">
    /// 用户确认要接回的已移除游戏 id（<see cref="FindRemovedByFileName"/> 的结果）。exe 路径与移除时完全相同的会自动沿用，不必传。
    /// </param>
    /// <returns>新建的自定义游戏。</returns>
    public static async Task<CustomGameInfo> AddAsync(string? name, string exePath, string? iconSource, string? backgroundFile, string? restoreId = null)
    {
        exePath = Path.GetFullPath(exePath);
        string? removedId = FindRemovedId(exePath) ?? GetRestorableId(restoreId);
        CustomGameInfo info = new()
        {
            // 游玩记录按区服存，同一个 exe 移除后再添加时沿用原 id，旧记录才能接上
            Id = removedId ?? Guid.NewGuid().ToString("N"),
            Name = NormalizeName(name, exePath),
            ExePath = exePath,
        };
        info.IconFile = await SaveIconAsync(info.Id, iconSource ?? exePath);
        Save([.. GetAll(), info]);
        if (removedId is not null)
        {
            ForgetRemoved(removedId);
            _logger.LogInformation("Re-added custom game reuses id {Id}", removedId);
        }

        GameBiz biz = info.GameBiz;
        GameLauncherService.ChangeGameInstallPath(biz, Path.GetDirectoryName(exePath));
        SetBackground(biz, backgroundFile);
        List<string> selected = AppConfig.SelectedGameBizs?.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList() ?? [];
        if (!selected.Contains(biz.Value))
        {
            selected.Add(biz.Value);
            AppConfig.SelectedGameBizs = string.Join(',', selected);
        }
        return info;
    }


    /// <summary>
    /// 修改自定义游戏的名称、exe 与图标。背景另用 <see cref="SetBackground"/> 改。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <param name="name">显示名称，为空时用 exe 文件名。</param>
    /// <param name="exePath">可执行文件完整路径。</param>
    /// <param name="iconSource">新的图标来源（图片或 exe）；为 <see langword="null"/> 或图片处理失败时保留原图标。</param>
    /// <returns>修改后的自定义游戏；找不到时为 <see langword="null"/>。</returns>
    public static async Task<CustomGameInfo?> UpdateAsync(string id, string? name, string exePath, string? iconSource)
    {
        if (GetAll().FirstOrDefault(x => x.Id == id) is not CustomGameInfo old)
        {
            return null;
        }
        exePath = Path.GetFullPath(exePath);
        CustomGameInfo info = new()
        {
            Id = old.Id,
            Name = NormalizeName(name, exePath),
            ExePath = exePath,
            IconFile = old.IconFile,
        };
        if (iconSource is not null)
        {
            string? newIcon = await SaveIconAsync(id, iconSource);
            // 选的图片处理失败时保留原图标，免得换图失败连旧的一起丢掉；
            // 「用回可执行文件的图标」而 exe 里取不到图标时，按用户意图退回内置图标（对话框预览也是空的）
            if (newIcon is not null || string.Equals(Path.GetFullPath(iconSource), exePath, StringComparison.OrdinalIgnoreCase))
            {
                info.IconFile = newIcon;
                DeleteIconFile(old.IconFile);
            }
        }
        Save([.. GetAll().Select(x => x.Id == id ? info : x)]);
        GameLauncherService.ChangeGameInstallPath(info.GameBiz, Path.GetDirectoryName(exePath));
        return info;
    }


    /// <summary>
    /// 只改 exe 路径，安装目录跟着改。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <param name="exePath">新的可执行文件完整路径。</param>
    private static void UpdateExePath(string id, string exePath)
    {
        if (GetAll().FirstOrDefault(x => x.Id == id) is not CustomGameInfo old)
        {
            return;
        }
        exePath = Path.GetFullPath(exePath);
        CustomGameInfo info = new() { Id = old.Id, Name = old.Name, ExePath = exePath, IconFile = old.IconFile };
        Save([.. GetAll().Select(x => x.Id == id ? info : x)]);
        GameLauncherService.ChangeGameInstallPath(info.GameBiz, Path.GetDirectoryName(exePath));
    }


    /// <summary>
    /// 弹出文件选择框选一个 exe。
    /// </summary>
    /// <param name="xamlRoot">选择框的父窗口。</param>
    /// <returns>选中的文件完整路径；取消或文件不存在时为 <see langword="null"/>。</returns>
    public static async Task<string?> PickExeAsync(XamlRoot xamlRoot)
    {
        string? file = await FileDialogHelper.PickSingleFileAsync(xamlRoot, ("EXE", ".exe"));
        return File.Exists(file) ? file : null;
    }


    /// <summary>
    /// 游戏被移动或删掉后重新选 exe（首页「定位游戏」、游戏设置里的定位与重新定位），安装目录跟着改。
    /// </summary>
    /// <param name="xamlRoot">选择框的父窗口。</param>
    /// <param name="gameBiz">自定义游戏的区服。</param>
    /// <returns>选了新的 exe 时返回 <see langword="true"/>；取消或游戏已被删除时返回 <see langword="false"/>。</returns>
    public static async Task<bool> RelocateAsync(XamlRoot xamlRoot, GameBiz gameBiz)
    {
        if (Get(gameBiz) is not CustomGameInfo info || await PickExeAsync(xamlRoot) is not string file)
        {
            return false;
        }
        UpdateExePath(info.Id, file);
        return true;
    }


    /// <summary>
    /// 删除自定义游戏的记录、图标与按区服的设置。不删游戏文件；游玩记录留在库里，统计里靠 <see cref="IsAvailable"/> 隐藏，
    /// 并记下 id 与 exe 路径，重新添加同一个 exe 时接回。
    /// 导入的背景也不删：<c>bg</c> 里的文件按内容去重，可能被其他游戏共用。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    public static void Remove(string id)
    {
        if (GetAll().FirstOrDefault(x => x.Id == id) is not CustomGameInfo info)
        {
            return;
        }
        Save([.. GetAll().Where(x => x.Id != id)]);
        RememberRemoved(info);

        GameBiz biz = info.GameBiz;
        // 安装目录、背景、启动参数配置等按区服保存的设置一并删掉，不留无主行
        AppConfig.DeleteCustomGameSettings(biz);
        List<string> selected = AppConfig.SelectedGameBizs?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                                          .Where(x => x != biz.Value)
                                                          .ToList() ?? [];
        AppConfig.SelectedGameBizs = string.Join(',', selected);
        DeleteIconFile(info.IconFile);
    }


    #region 已移除的游戏


    /// <summary>
    /// 读取已移除的自定义游戏。
    /// </summary>
    /// <returns>按移除先后排列的列表；没有或数据损坏时为空列表。</returns>
    private static List<CustomGameInfo> GetRemoved()
    {
        string? json = AppConfig.RemovedCustomGames;
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.ListCustomGameInfo) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deserialize removed custom games");
            return [];
        }
    }


    /// <summary>
    /// 保存已移除的自定义游戏，列表为空时清掉设置值。
    /// </summary>
    /// <param name="list">要保存的列表。</param>
    private static void SaveRemoved(List<CustomGameInfo> list)
    {
        AppConfig.RemovedCustomGames = list.Count == 0 ? null : JsonSerializer.Serialize(list, CustomGameJsonContext.Default.ListCustomGameInfo);
    }


    /// <summary>
    /// 记下被移除游戏的 id 与 exe 路径；图标文件随移除删掉了，不记。
    /// </summary>
    /// <param name="info">被移除的自定义游戏。</param>
    private static void RememberRemoved(CustomGameInfo info)
    {
        List<CustomGameInfo> removed = GetRemoved();
        removed.RemoveAll(x => x.Id == info.Id);
        removed.Add(new CustomGameInfo { Id = info.Id, Name = info.Name, ExePath = info.ExePath });
        SaveRemoved(removed);
    }


    /// <summary>
    /// 找同一个 exe 上次移除时的 id，路径完全相同（忽略大小写）才算。
    /// </summary>
    /// <param name="exePath">可执行文件完整路径。</param>
    /// <returns>可沿用的 id；没有记录或该 id 仍在列表里时为 <see langword="null"/>。</returns>
    private static string? FindRemovedId(string exePath)
    {
        // 同一个 exe 移除过多次（同时添加过几份）时取最近一次
        return GetRemoved().LastOrDefault(x => IsReusable(x) && string.Equals(x.ExePath, exePath, StringComparison.OrdinalIgnoreCase))?.Id;
    }


    /// <summary>
    /// 找 exe 文件名相同、路径不同的已移除游戏（游戏挪过位置后再添加），交给用户确认是否接回游玩记录。
    /// 不自动沿用：Launcher.exe 这类通用文件名可能是另一个游戏，时长合并后就分不开了。
    /// </summary>
    /// <param name="exePath">要添加的可执行文件路径。</param>
    /// <returns>最近一次移除的候选；路径完全相同（会自动沿用）或没有同名记录时为 <see langword="null"/>。</returns>
    public static CustomGameInfo? FindRemovedByFileName(string exePath)
    {
        exePath = Path.GetFullPath(exePath);
        if (FindRemovedId(exePath) is not null)
        {
            return null;
        }
        string fileName = Path.GetFileName(exePath);
        return GetRemoved().LastOrDefault(x => IsReusable(x) && string.Equals(Path.GetFileName(x.ExePath), fileName, StringComparison.OrdinalIgnoreCase));
    }


    /// <summary>
    /// 核对调用方传来的待接回 id 仍在已移除列表里、且没被别的游戏占用。
    /// </summary>
    /// <param name="id">待接回的 id。</param>
    /// <returns>可沿用时原样返回，否则为 <see langword="null"/>。</returns>
    private static string? GetRestorableId(string? id)
    {
        return GetRemoved().FirstOrDefault(x => x.Id == id && IsReusable(x))?.Id;
    }


    /// <summary>
    /// 已移除记录的 id 是否可以沿用：不为空，且当前列表里没有同 id 的游戏。
    /// </summary>
    /// <param name="removed">已移除记录。</param>
    /// <returns>可以沿用时返回 <see langword="true"/>。</returns>
    private static bool IsReusable(CustomGameInfo removed)
    {
        return !string.IsNullOrWhiteSpace(removed.Id) && !GetAll().Any(x => x.Id == removed.Id);
    }


    /// <summary>
    /// 已沿用的 id 从已移除列表里去掉。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    private static void ForgetRemoved(string id)
    {
        List<CustomGameInfo> removed = GetRemoved();
        if (removed.RemoveAll(x => x.Id == id) > 0)
        {
            SaveRemoved(removed);
        }
    }


    #endregion


    /// <summary>
    /// 名称为空时用 exe 文件名。
    /// </summary>
    private static string NormalizeName(string? name, string exePath)
    {
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(exePath) : name.Trim();
    }


    /// <summary>
    /// 自定义游戏当前的背景：启用了自定义背景时为其文件名。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <returns>数据目录 <c>bg</c> 中的文件名；未设置时为 <see langword="null"/>。</returns>
    public static string? GetBackground(GameBiz biz)
    {
        return AppConfig.GetEnableCustomBg(biz) && AppConfig.GetCustomBg(biz) is { Length: > 0 } file ? file : null;
    }


    /// <summary>
    /// 设置或清除自定义背景（与「游戏设置 → 自定义背景」写同一组设置），原来选的文件夹一并清掉。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <param name="backgroundFile">数据目录 <c>bg</c> 中的文件名；为空时清除，没有网络链接的话同时关闭自定义背景。</param>
    public static void SetBackground(GameBiz biz, string? backgroundFile)
    {
        bool hasFile = !string.IsNullOrWhiteSpace(backgroundFile);
        AppConfig.SetCustomBg(biz, hasFile ? backgroundFile : null);
        AppConfig.SetBackgroundFolder(biz, null);
        AppConfig.SetEnableCustomBg(biz, hasFile || GetBackgroundLinks(biz).Urls.Count > 0);
        AppConfig.SetBg(biz, hasFile ? backgroundFile : null);
    }


    /// <summary>
    /// 自定义游戏当前的背景文件夹：启用了自定义背景时为其路径。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <returns>文件夹路径，不保证现在还在；未设置时为 <see langword="null"/>。</returns>
    public static string? GetBackgroundFolder(GameBiz biz)
    {
        return AppConfig.GetEnableCustomBg(biz) && AppConfig.GetBackgroundFolder(biz) is { Length: > 0 } folder ? folder : null;
    }


    /// <summary>
    /// 用文件夹作背景，每次切换到这个游戏时从里面随机显示一张。取代原来选的单个文件，接下来就显示它。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <param name="folder">文件夹的完整路径。</param>
    public static void SetBackgroundFolder(GameBiz biz, string folder)
    {
        AppConfig.SetCustomBg(biz, null);
        AppConfig.SetBackgroundFolder(biz, folder);
        AppConfig.SetEnableCustomBg(biz, true);
        AppConfig.SetBg(biz, BackgroundFolder.ToRecord(null));
    }


    /// <summary>
    /// 自定义游戏的网络背景链接，不管自定义背景的开关是否打开。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <returns>链接设置；没有设置过或数据损坏时为空的设置。</returns>
    public static BackgroundLinks GetBackgroundLinks(GameBiz biz)
    {
        string? json = AppConfig.GetBackgroundLinks(biz);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new BackgroundLinks();
        }
        try
        {
            return JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.BackgroundLinks) ?? new BackgroundLinks();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deserialize background links ({Biz})", biz);
            return new BackgroundLinks();
        }
    }


    /// <summary>
    /// 设置或清除网络背景链接。有链接就打开自定义背景；不动已选的本地文件或文件夹，可以并存、在首页切换。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <param name="links">链接设置；没有链接时清除。</param>
    /// <param name="showFile">接下来要显示的背景文件名（数据目录 <c>bg</c> 中）；为空时沿用上次显示的那一张。</param>
    public static void SetBackgroundLinks(GameBiz biz, BackgroundLinks links, string? showFile)
    {
        bool hasLinks = links.Urls.Count > 0;
        AppConfig.SetBackgroundLinks(biz, hasLinks ? JsonSerializer.Serialize(links, CustomGameJsonContext.Default.BackgroundLinks) : null);
        // 清空链接时，开关原来开着且还有本地文件或文件夹才继续开着
        AppConfig.SetEnableCustomBg(biz, hasLinks || GetBackground(biz) is not null || GetBackgroundFolder(biz) is not null);
        if (!string.IsNullOrWhiteSpace(showFile))
        {
            AppConfig.SetBg(biz, showFile);
        }
    }


    #region 图标


    /// <summary>
    /// 把图标来源转成方形 PNG 存进图标目录，返回文件名。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <param name="source">图标来源：exe / dll / ico / 图片。</param>
    /// <returns>图标文件名；取不到图标时为 <see langword="null"/>，界面用内置图标。</returns>
    private static async Task<string?> SaveIconAsync(string id, string source)
    {
        try
        {
            byte[]? png = await BuildIconPngAsync(source);
            if (png is null)
            {
                _logger.LogWarning("No icon could be extracted from {Path}", source);
                return null;
            }
            string folder = GetIconFolder();
            Directory.CreateDirectory(folder);
            // 文件名带时间戳：同名文件会命中 WinUI 的图片缓存，改了图标界面上还是旧的
            string file = $"{id}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.png";
            await File.WriteAllBytesAsync(Path.Join(folder, file), png);
            return file;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Save custom game icon ({Path})", source);
            return null;
        }
    }


    /// <summary>
    /// 删除图标目录里的旧图标，失败只记日志。
    /// </summary>
    private static void DeleteIconFile(string? iconFile)
    {
        if (string.IsNullOrWhiteSpace(iconFile))
        {
            return;
        }
        try
        {
            File.Delete(Path.Join(GetIconFolder(), iconFile));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Delete custom game icon ({File})", iconFile);
        }
    }


    /// <summary>
    /// 取一个文件的图标并转成方形 PNG 字节（不落盘），添加对话框的预览也用它，预览与入库的图标一致。
    /// <para>
    /// exe / dll / ico 先按 256 尺寸取最大的图标资源（<c>PrivateExtractIcons</c>），拿不到再退到 shell 缩略图；
    /// 普通图片直接等比缩放后居中。
    /// </para>
    /// </summary>
    /// <param name="path">exe / dll / ico / 图片。</param>
    /// <returns>PNG 字节；取不到时为 <see langword="null"/>。</returns>
    public static async Task<byte[]?> BuildIconPngAsync(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        byte[]? png = await TryExtractIconPngAsync(path);
        if (png is not null)
        {
            return png;
        }
        string extension = Path.GetExtension(path);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return await TryExtractThumbnailPngAsync(path);
        }
        try
        {
            await using FileStream fs = File.OpenRead(path);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());
            return await ToSquarePngAsync(decoder);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Read icon image ({Path})", path);
            return null;
        }
    }


    /// <summary>
    /// 把任意图片压成 <see cref="IconSize"/> 见方的 PNG：等比缩放后居中，四周补透明，
    /// 这样非正方形的图标在 40×40 的图标栏里不会被拉变形。
    /// </summary>
    /// <param name="decoder">已打开的图片解码器。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]> ToSquarePngAsync(BitmapDecoder decoder)
    {
        double w = decoder.PixelWidth, h = decoder.PixelHeight;
        double scale = Math.Min(IconSize / w, IconSize / h);
        BitmapTransform transform = new()
        {
            ScaledWidth = (uint)Math.Clamp((int)Math.Round(w * scale), 1, IconSize),
            ScaledHeight = (uint)Math.Clamp((int)Math.Round(h * scale), 1, IconSize),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using SoftwareBitmap scaled = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
                                                                           transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] pixels = new byte[scaled.PixelWidth * scaled.PixelHeight * 4];
        scaled.CopyToBuffer(pixels.AsBuffer());
        return await ComposeSquarePngAsync(pixels, scaled.PixelWidth, scaled.PixelHeight);
    }


    /// <summary>
    /// 把 BGRA（直通 alpha）像素居中画到 <see cref="IconSize"/> 见方的透明画布上并编码成 PNG。
    /// </summary>
    /// <param name="pixels">源像素，行宽为 <paramref name="width"/> × 4。</param>
    /// <param name="width">源宽度，不超过 <see cref="IconSize"/>。</param>
    /// <param name="height">源高度，不超过 <see cref="IconSize"/>。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]> ComposeSquarePngAsync(byte[] pixels, int width, int height)
    {
        int offsetX = (IconSize - width) / 2;
        int offsetY = (IconSize - height) / 2;
        byte[] canvas = new byte[IconSize * IconSize * 4];
        for (int y = 0; y < height; y++)
        {
            System.Buffer.BlockCopy(pixels, y * width * 4, canvas, ((y + offsetY) * IconSize + offsetX) * 4, width * 4);
        }
        using SoftwareBitmap square = SoftwareBitmap.CreateCopyFromBuffer(canvas.AsBuffer(), BitmapPixelFormat.Bgra8, IconSize, IconSize, BitmapAlphaMode.Straight);
        using InMemoryRandomAccessStream stream = new();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(square);
        await encoder.FlushAsync();
        stream.Seek(0);
        using MemoryStream ms = new();
        await stream.AsStreamForRead().CopyToAsync(ms);
        return ms.ToArray();
    }


    /// <summary>
    /// 用 <c>PrivateExtractIcons</c> 取 exe / ico / dll 里尺寸最接近 <see cref="IconSize"/> 的图标，转成方形 PNG。
    /// </summary>
    /// <param name="path">图标来源文件。</param>
    /// <returns>PNG 字节；文件里没有图标时为 <see langword="null"/>。</returns>
    private static async Task<byte[]?> TryExtractIconPngAsync(string path)
    {
        // 从大到小试：能拿到 256 就直接用，否则用中等图标，避免 32 像素放大后糊成一片
        foreach (int size in (int[])[IconSize, 128, 64, 48, 32])
        {
            nint[] hIcons = new nint[1];
            try
            {
                uint count = PrivateExtractIcons(path, 0, size, size, hIcons, null, 1, 0);
                if (count is 0 or uint.MaxValue || hIcons[0] == 0)
                {
                    continue;
                }
                if (HIconToPixels(hIcons[0]) is (byte[] pixels, int width, int height))
                {
                    return await ComposeSquarePngAsync(pixels, width, height);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Extract icon ({Path}, {Size})", path, size);
            }
            finally
            {
                if (hIcons[0] != 0)
                {
                    DestroyIcon(hIcons[0]);
                }
            }
        }
        return null;
    }


    /// <summary>
    /// 读出 HICON 的 32 位 BGRA 像素（直通 alpha）。
    /// 没有 alpha 通道的老式图标按不透明处理（不再看掩码），否则会被画成全透明。
    /// </summary>
    /// <param name="hIcon">图标句柄，由调用方负责 DestroyIcon。</param>
    /// <returns>像素与尺寸；读取失败或尺寸超过 <see cref="IconSize"/> 时为 <see langword="null"/>。</returns>
    private static (byte[] Pixels, int Width, int Height)? HIconToPixels(nint hIcon)
    {
        if (!GetIconInfo(hIcon, out ICONINFO info))
        {
            return null;
        }
        nint hdc = 0;
        try
        {
            if (info.hbmColor == 0 || GetObject(info.hbmColor, Marshal.SizeOf<BITMAP>(), out BITMAP bmp) == 0)
            {
                return null;
            }
            int w = bmp.bmWidth, h = bmp.bmHeight;
            if (w <= 0 || h <= 0 || w > IconSize || h > IconSize)
            {
                return null;
            }
            BITMAPINFOHEADER header = new()
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
            };
            byte[] pixels = new byte[w * h * 4];
            hdc = CreateCompatibleDC(0);
            if (hdc == 0 || GetDIBits(hdc, info.hbmColor, 0, (uint)h, pixels, ref header, 0) == 0)
            {
                return null;
            }
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }
            if (!hasAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    pixels[i] = 255;
                }
            }
            return (pixels, w, h);
        }
        finally
        {
            if (hdc != 0)
            {
                DeleteDC(hdc);
            }
            if (info.hbmColor != 0)
            {
                DeleteObject(info.hbmColor);
            }
            if (info.hbmMask != 0)
            {
                DeleteObject(info.hbmMask);
            }
        }
    }


    /// <summary>
    /// 兜底：用 shell 缩略图取图标（部分 exe 没有图标资源，shell 会返回默认程序图标）。
    /// </summary>
    /// <param name="exePath">可执行文件路径。</param>
    /// <returns>PNG 字节；取不到时为 <see langword="null"/>。</returns>
    private static async Task<byte[]?> TryExtractThumbnailPngAsync(string exePath)
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(exePath);
            using StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, IconSize, ThumbnailOptions.UseCurrentScale);
            if (thumb is null || thumb.Size == 0)
            {
                return null;
            }
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(thumb);
            return await ToSquarePngAsync(decoder);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Extract thumbnail icon ({Path})", exePath);
            return null;
        }
    }


    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string szFileName, int nIconIndex, int cxIcon, int cyIcon, nint[] phicon, uint[]? piconid, uint nIcons, uint flags);


    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint hIcon);


    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint hIcon, out ICONINFO piconinfo);


    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint h, int c, out BITMAP pv);


    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);


    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);


    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint ho);


    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);


    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }


    #endregion


}

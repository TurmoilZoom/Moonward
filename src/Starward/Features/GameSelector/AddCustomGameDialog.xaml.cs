using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Features.Background;
using Starward.Features.CustomGame;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;


namespace Starward.Features.GameSelector;

/// <summary>
/// 「添加自定义游戏」对话框：选可执行文件、游戏名、图标与背景，确认后登记到 <see cref="CustomGameService"/>。
/// <para>
/// 图标与背景都要落盘到数据目录（<c>custom_game\icons</c>、<c>bg</c>），所以在主按钮点击时导入；
/// 导入失败（图片解不了、exe 已被删）就地拦下对话框并显示原因，不留下半条记录。
/// </para>
/// </summary>
[INotifyPropertyChanged]
public sealed partial class AddCustomGameDialog : ContentDialog
{


    private readonly ILogger<AddCustomGameDialog> _logger = AppConfig.GetLogger<AddCustomGameDialog>();


    public AddCustomGameDialog()
    {
        this.InitializeComponent();
        this.Loaded += AddCustomGameDialog_Loaded;
    }



    /// <summary>
    /// 添加成功后的自定义游戏；用户取消或失败时为 <see langword="null"/>。
    /// </summary>
    public CustomGameInfo? AddedGame { get; private set; }



    #region 基本信息


    public string GameName { get; set => SetProperty(ref field, value); }


    public string ExePath
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanAdd));
            }
        }
    }


    public string Arguments { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 主按钮是否可用：至少要选到一个存在的可执行文件。
    /// </summary>
    public bool CanAdd => !string.IsNullOrWhiteSpace(ExePath) && File.Exists(ExePath);


    private void AddCustomGameDialog_Loaded(object sender, RoutedEventArgs e)
    {
        this.Bindings.Update();
    }


    /// <summary>
    /// 选择可执行文件。选到已知启动器（蓝色星原 / 鸣潮）时自动补齐名称、游戏本体 exe、图标与封面。
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task PickExeAsync()
    {
        try
        {
            ErrorMessage = null;
            string? file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot, ("Program", ".exe"));
            if (string.IsNullOrWhiteSpace(file))
            {
                return;
            }
            ApplyExePath(file);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game exe");
            ErrorMessage = Lang.CustomGame_ExeNotFound;
        }
    }


    /// <summary>
    /// 用户选到 exe 后：认已知启动器，自动补齐名称、游戏本体 exe、图标与封面，并扫一次背景。
    /// </summary>
    /// <param name="file">选中的 exe。</param>
    private void ApplyExePath(string file)
    {
        ExePath = file;
        KnownGameProfile? profile = KnownGameProfiles.Match(file);
        if (profile is not null)
        {
            // 已知启动器：名称用资料里的正式名；用户选的是启动器 exe 时自动换成游戏本体 exe
            GameName = profile.Name;
            string root = KnownGameProfiles.GetInstallRoot(file);
            if (KnownGameProfiles.FindGameExe(root) is string gameExe && File.Exists(gameExe))
            {
                ExePath = gameExe;
            }
            if (!string.IsNullOrWhiteSpace(profile.Arguments))
            {
                Arguments = profile.Arguments;
            }
        }
        else if (string.IsNullOrWhiteSpace(GameName))
        {
            GameName = GuessGameName(file);
        }
        OnPropertyChanged(nameof(IconName));
        RefreshIconPreviewAsync();
        // 选中路径后顺手扫一次背景（只扫这个游戏自己的目录），用户不用再点「从启动器导入」。
        // ScanForGameAsync 内部已在后台线程读盘，await 回来仍在 UI 线程，集合更新安全
        _ = ScanBackgroundsAsync(silent: true);
    }


    /// <summary>
    /// 用文件名猜一个默认游戏名：去掉 exe 后缀；<c>xxx_Game\xxx.exe</c> 这类直接用文件名即可。
    /// </summary>
    /// <param name="exePath">可执行文件路径。</param>
    /// <returns>猜测出的名称。</returns>
    private static string GuessGameName(string exePath)
    {
        string name = Path.GetFileNameWithoutExtension(exePath);
        // Launcher.exe / start.exe 这类通用名没有信息量，退回上一级目录名
        if (name.Equals("launcher", StringComparison.OrdinalIgnoreCase)
            || name.Equals("start", StringComparison.OrdinalIgnoreCase)
            || name.Equals("game", StringComparison.OrdinalIgnoreCase))
        {
            string? folder = Path.GetFileName(Path.GetDirectoryName(exePath));
            if (!string.IsNullOrWhiteSpace(folder))
            {
                // 形如 AzurPromilia_Game → AzurPromilia
                int index = folder.LastIndexOf('_');
                return index > 0 ? folder[..index] : folder;
            }
        }
        return name;
    }


    #endregion




    #region 图标


    /// <summary>
    /// 用户选择的图标源文件；为空时确认时从 exe（或已知游戏的 .ico）提取。
    /// </summary>
    private string? IconSource { get; set; }


    /// <summary>
    /// 图标预览的图片来源（已裁剪成方形 PNG）。
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? IconPreview { get; set => SetProperty(ref field, value); }


    public string IconName => string.IsNullOrWhiteSpace(IconSource) ? Lang.CustomGame_IconFromExe : Path.GetFileName(IconSource);


    /// <summary>
    /// 当前图标来源：用户选的图 > 已知游戏的 .ico > 选中的 exe。
    /// </summary>
    private string? GetEffectiveIconSource()
    {
        if (!string.IsNullOrWhiteSpace(IconSource))
        {
            return IconSource;
        }
        if (!string.IsNullOrWhiteSpace(ExePath))
        {
            string? known = KnownGameProfiles.FindIcon(KnownGameProfiles.GetInstallRoot(ExePath));
            return known ?? ExePath;
        }
        return null;
    }


    /// <summary>
    /// 刷新图标预览：把来源文件的图标裁成方形再显示，预览与入库后的图标完全一致。
    /// </summary>
    private async void RefreshIconPreviewAsync()
    {
        try
        {
            string? source = GetEffectiveIconSource();
            if (source is null)
            {
                IconPreview = null;
                return;
            }
            // 取图标要读文件、解 ico、编码 PNG，一律放到后台线程，界面不卡
            string? file = await Task.Run(() => CustomGameService.CreateIconPreviewFileAsync(source));
            if (string.IsNullOrWhiteSpace(file))
            {
                IconPreview = null;
                return;
            }
            // 直接给 BitmapImage 绝对路径，不用 file:///：中文路径转义后解不出来
            IconPreview = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(file));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Refresh icon preview");
        }
    }


    [RelayCommand]
    private async Task PickIconAsync()
    {
        try
        {
            string? file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot,
                                                                      ("Image", ".png"),
                                                                      ("Image", ".jpg"),
                                                                      ("Image", ".jpeg"),
                                                                      ("Image", ".webp"),
                                                                      ("Image", ".bmp"),
                                                                      ("Icon", ".ico"));
            if (string.IsNullOrWhiteSpace(file))
            {
                return;
            }
            IconSource = file;
            OnPropertyChanged(nameof(IconName));
            RefreshIconPreviewAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game icon");
        }
    }


    [RelayCommand]
    private void ClearIcon()
    {
        IconSource = null;
        OnPropertyChanged(nameof(IconName));
        RefreshIconPreviewAsync();
    }


    #endregion




    #region 背景


    /// <summary>
    /// 已导入数据目录 <c>bg</c> 的背景文件名；为空表示不设置背景。
    /// </summary>
    public string? BackgroundFile { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 背景的显示名（用户选的文件名）。
    /// </summary>
    public string BackgroundName => BackgroundFile ?? "";


    /// <summary>
    /// 选择本地图片或视频作为背景，直接复制进 <c>bg</c> 目录。
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task PickBackgroundAsync()
    {
        try
        {
            ErrorMessage = null;
            string? file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot,
                                                                      ("Image", ".png"),
                                                                      ("Image", ".jpg"),
                                                                      ("Image", ".jpeg"),
                                                                      ("Image", ".webp"),
                                                                      ("Image", ".bmp"),
                                                                      ("Video", ".mp4"),
                                                                      ("Video", ".webm"));
            if (string.IsNullOrWhiteSpace(file))
            {
                return;
            }
            await SetBackgroundAsync(file);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game background");
            ErrorMessage = Lang.CustomGame_BackgroundFailed;
        }
    }


    /// <summary>
    /// 把指定文件导入 <c>bg</c> 并作为本次添加的背景。
    /// </summary>
    /// <param name="file">源文件路径。</param>
    private async Task SetBackgroundAsync(string file)
    {
        string name = await BackgroundService.ImportBackgroundFileFromPathAsync(file);
        BackgroundFile = name;
        OnPropertyChanged(nameof(BackgroundName));
    }



    #region 从其他启动器导入背景


    /// <summary>
    /// 扫描结果是否展开。
    /// </summary>
    public bool ShowLauncherBackgrounds { get; set => SetProperty(ref field, value); }


    public ObservableCollection<LauncherBackgroundCandidate> LauncherBackgrounds { get; } = new();


    public string? LauncherBackgroundsHint { get; set => SetProperty(ref field, value); }


    private string _scanHintEmpty = "";


    /// <summary>
    /// 重新填空这两个提示（语言切换后由 Bindings.Update 触发不需要，这里只在扫描前赋值）。
    /// </summary>
    private void EnsureScanHints()
    {
        _scanHintEmpty = Lang.CustomGame_NoLauncherBackground;
    }


    /// <summary>
    /// 扫描本机其他启动器缓存里的背景图并铺出缩略图。
    /// </summary>
    /// <param name="sender">菜单项（未使用）。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void MenuFlyoutItem_ScanLauncherBackgrounds_Click(object sender, RoutedEventArgs e)
    {
        await ScanBackgroundsAsync(silent: false);
    }


    /// <summary>
    /// 扫描背景并铺缩略图。动态封面（视频）排在前面并带角标。
    /// </summary>
    /// <param name="silent">为 true 时不报「没找到」，用于选完 exe 后的自动扫描。</param>
    private async Task ScanBackgroundsAsync(bool silent)
    {
        try
        {
            ErrorMessage = null;
            if (string.IsNullOrWhiteSpace(ExePath))
            {
                // 只扫这个游戏自己的启动器目录，没选 exe 就不知道扫哪儿
                LauncherBackgroundsHint = Lang.CustomGame_SelectExeFirst;
                ShowLauncherBackgrounds = true;
                return;
            }
            EnsureScanHints();
            if (!silent || LauncherBackgrounds.Count == 0)
            {
                LauncherBackgroundsHint = Lang.CustomGame_Scanning;
                ShowLauncherBackgrounds = true;
            }
            LauncherBackgrounds.Clear();
            // 扫描本身在后台线程（ScanForGameAsync 内部 Task.Run），await 回来在 UI 线程，可以安全更新集合
            List<LauncherBackgroundCandidate> list = await LauncherBackgroundScanner.ScanForGameAsync(ExePath);
            foreach (LauncherBackgroundCandidate item in list)
            {
                LauncherBackgrounds.Add(item);
            }
            if (list.Count == 0)
            {
                if (silent)
                {
                    // 自动扫描没结果时干脆不展开，免得空面板闪一下
                    ShowLauncherBackgrounds = false;
                    return;
                }
                LauncherBackgroundsHint = _scanHintEmpty;
            }
            else
            {
                int videos = list.Count(x => x.IsVideo);
                LauncherBackgroundsHint = videos > 0
                    ? string.Format(Lang.CustomGame_ScannedBackgroundsWithVideo, list.Count, list.Select(x => x.LauncherName).Distinct().Count(), videos)
                    : string.Format(Lang.CustomGame_ScannedBackgrounds, list.Count, list.Select(x => x.LauncherName).Distinct().Count());
                // 动态封面不能直接当图片显示，逐个生成首帧缩略图；首个视频默认选中，省一次点击
                _ = LoadVideoThumbnailsAsync(list);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scan launcher backgrounds");
            if (!silent)
            {
                ErrorMessage = Lang.CustomGame_BackgroundFailed;
            }
        }
    }


    /// <summary>
    /// 为扫描结果里的动态封面生成首帧缩略图（串行，避免同时开多个解码器）。
    /// </summary>
    /// <param name="list">扫描结果。</param>
    /// <returns>表示异步操作的任务。</returns>
    private static async Task LoadVideoThumbnailsAsync(List<LauncherBackgroundCandidate> list)
    {
        foreach (LauncherBackgroundCandidate item in list.Where(x => x.IsVideo))
        {
            await item.LoadThumbnailAsync();
        }
    }


    private void Button_CloseLauncherBackgrounds_Click(object sender, RoutedEventArgs e)
    {
        ShowLauncherBackgrounds = false;
        LauncherBackgrounds.Clear();
    }


    /// <summary>
    /// 点选一张扫描到的背景：复制进 <c>bg</c> 目录并作为本次添加的背景。
    /// </summary>
    /// <param name="sender">缩略图按钮，Tag 为源文件路径。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void Button_LauncherBackground_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: string file } || !File.Exists(file))
            {
                return;
            }
            ErrorMessage = null;
            await SetBackgroundAsync(file);
            ShowLauncherBackgrounds = false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Use launcher background ({Path})", ((FrameworkElement)sender).Tag);
            ErrorMessage = Lang.CustomGame_BackgroundFailed;
        }
    }


    #endregion




    #endregion




    #region 确认 / 错误


    public string? ErrorMessage { get; set => SetProperty(ref field, value); }



    /// <summary>
    /// 主按钮点击：校验 exe、导入图标与背景、登记自定义游戏。任何一步失败都拦下对话框。
    /// </summary>
    /// <param name="sender">对话框。</param>
    /// <param name="args">可取消的事件参数。</param>
    private async void ContentDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        ContentDialogButtonClickDeferral deferral = args.GetDeferral();
        try
        {
            ErrorMessage = null;
            if (string.IsNullOrWhiteSpace(ExePath) || !File.Exists(ExePath))
            {
                ErrorMessage = Lang.CustomGame_ExeNotFound;
                args.Cancel = true;
                return;
            }
            string? iconWarning = null;
            if (!string.IsNullOrWhiteSpace(IconSource) && !File.Exists(IconSource))
            {
                iconWarning = IconSource;
                IconSource = null;
            }
            AddedGame = await CustomGameService.AddAsync(GameName, ExePath, Arguments, GetEffectiveIconSource(), BackgroundFile);
            if (AddedGame is null)
            {
                ErrorMessage = Lang.CustomGame_AddFailed;
                args.Cancel = true;
                return;
            }
            if (iconWarning is not null)
            {
                _logger.LogWarning("Custom game icon source missing: {Warning}", iconWarning);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add custom game");
            ErrorMessage = Lang.CustomGame_AddFailed;
            args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }


    #endregion


}

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Features.Background;
using Starward.Features.CustomGame;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Streams;


namespace Starward.Features.GameSelector;

/// <summary>
/// 添加或编辑自定义游戏：名称、可执行文件、图标与背景。
/// 不用 ContentDialog 自带的按钮，按钮样式与布局同启动参数配置对话框：右上角关闭（等同取消），底栏「添加 / 保存」。
/// <para>
/// 图标在确认时才生成并落盘（取消不留文件）；背景选中即复制进数据目录 <c>bg</c>，与「自定义背景」对话框一致，
/// <c>bg</c> 里的文件按内容去重，取消后留下的文件之后还能在背景管理里用。
/// 背景也可以选一个文件夹（与单个文件二选一），只记路径、不复制里面的文件。
/// 网络背景在保存时下载一遍，确认是能用的图片或视频才存。
/// </para>
/// </summary>
[INotifyPropertyChanged]
public sealed partial class AddCustomGameDialog : ContentDialog
{


    private readonly ILogger<AddCustomGameDialog> _logger = AppConfig.GetLogger<AddCustomGameDialog>();


    private readonly BackgroundService _backgroundService = AppConfig.GetService<BackgroundService>();


    /// <summary>
    /// 正在编辑的游戏；添加时为 <see langword="null"/>。
    /// </summary>
    private readonly CustomGameInfo? _editing;


    /// <summary>
    /// 打开对话框。
    /// </summary>
    /// <param name="editing">要编辑的自定义游戏；为 <see langword="null"/> 时是添加。</param>
    public AddCustomGameDialog(CustomGameInfo? editing = null)
    {
        _editing = editing;
        this.InitializeComponent();
        // 按钮会把指针事件标成已处理，悬停层要连已处理的一起收
        Button_PickIcon.AddHandler(PointerEnteredEvent, new PointerEventHandler(Button_PickIcon_PointerEntered), true);
        Button_PickIcon.AddHandler(PointerExitedEvent, new PointerEventHandler(Button_PickIcon_PointerExited), true);
        if (editing is not null)
        {
            GameName = editing.Name;
            ExePath = editing.ExePath;
            _keepExistingIcon = !string.IsNullOrWhiteSpace(CustomGameService.GetIconFilePath(editing));
            BackgroundFile = CustomGameService.GetBackground(editing.GameBiz);
            BackgroundFolder = CustomGameService.GetBackgroundFolder(editing.GameBiz);
            _savedLinks = CustomGameService.GetBackgroundLinks(editing.GameBiz);
            BackgroundLinksText = string.Join('\r', _savedLinks.Urls);
            RefreshLinksOnSwitch = _savedLinks.RefreshOnSwitch;
        }
        RefreshIconPreview();
        // 右上角关闭和 Esc 都算取消：停掉还在进行的链接与文件夹检查，不再保存
        Closed += (_, _) =>
        {
            SaveCommand.Cancel();
            PickBackgroundFolderCommand.Cancel();
        };
    }



    /// <summary>
    /// 添加或保存后的自定义游戏；取消时为 <see langword="null"/>。
    /// </summary>
    public CustomGameInfo? Result { get; private set; }


    public string DialogTitle => _editing is null ? Lang.CustomGame_Add : Lang.CustomGame_Edit;


    public string PrimaryButtonLabel => _editing is null ? Lang.CustomGame_AddConfirm : Lang.Common_Save;


    /// <summary>
    /// 底栏按钮的图标：添加为加号，编辑为保存。
    /// </summary>
    public string PrimaryButtonGlyph => _editing is null ? "\uE710" : "\uE74E";


    public string? ErrorMessage { get; set => SetProperty(ref field, value); }


    private string SaveFailedMessage => _editing is null ? Lang.CustomGame_AddFailed : Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;



    #region 名称与可执行文件


    public string? GameName { get; set => SetProperty(ref field, value); }


    public string? ExePath
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanSave));
            }
        }
    }


    /// <summary>
    /// 底栏「添加 / 保存」是否可用：至少要选到一个存在的可执行文件。
    /// </summary>
    public bool CanSave => File.Exists(ExePath);


    /// <summary>
    /// 选择可执行文件。名称还空着时用文件名补一个默认值，用户填过就不覆盖。
    /// </summary>
    [RelayCommand]
    private async Task PickExeAsync()
    {
        try
        {
            ErrorMessage = null;
            if (await CustomGameService.PickExeAsync(this.XamlRoot) is not string file)
            {
                return;
            }
            ExePath = file;
            // 只在添加时找：编辑时 id 已定，换 exe 不会接回别的记录
            RestoreCandidate = _editing is null ? CustomGameService.FindRemovedByFileName(file) : null;
            RestorePlayTime = false;
            if (string.IsNullOrWhiteSpace(GameName))
            {
                GameName = GuessGameName(file);
            }
            // 沿用已有图标时不跟着换 exe 重新提取：那张图标可能是用户自己选的
            if (_pickedIcon is null && !_keepExistingIcon)
            {
                RefreshIconPreview();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game exe");
            ErrorMessage = Lang.CustomGame_ExeNotFound;
        }
    }


    /// <summary>
    /// 之前移除过、exe 文件名相同但路径不同的游戏，可以接回它的游玩记录；路径完全相同的会自动接回，不在这里。
    /// </summary>
    public CustomGameInfo? RestoreCandidate
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(RestoreCandidateTitle));
                OnPropertyChanged(nameof(RestoreCandidateTip));
            }
        }
    }


    public string RestoreCandidateTitle => string.Format(Lang.CustomGame_RestorePlayTime, RestoreCandidate?.Name);


    public string RestoreCandidateTip => string.Format(Lang.CustomGame_RestorePlayTimeTip, RestoreCandidate?.ExePath);


    /// <summary>
    /// 用户是否确认接回 <see cref="RestoreCandidate"/> 的游玩记录，默认不接。
    /// </summary>
    public bool RestorePlayTime { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 用文件名猜一个默认名称。Launcher.exe、start.exe 这类通用名没有信息量，改用所在目录名（去掉 <c>_Game</c> 这类后缀）。
    /// </summary>
    /// <param name="exePath">可执行文件路径。</param>
    /// <returns>猜测出的名称。</returns>
    private static string GuessGameName(string exePath)
    {
        string name = Path.GetFileNameWithoutExtension(exePath);
        if (name.Equals("launcher", StringComparison.OrdinalIgnoreCase)
            || name.Equals("start", StringComparison.OrdinalIgnoreCase)
            || name.Equals("game", StringComparison.OrdinalIgnoreCase))
        {
            string? folder = Path.GetFileName(Path.GetDirectoryName(exePath));
            if (!string.IsNullOrWhiteSpace(folder))
            {
                int index = folder.LastIndexOf('_');
                return index > 0 ? folder[..index] : folder;
            }
        }
        return name;
    }


    #endregion




    #region 图标


    /// <summary>
    /// 用户选的图标文件；为空时用可执行文件的图标（编辑时可能沿用原图标）。
    /// </summary>
    private string? _pickedIcon;


    /// <summary>
    /// 编辑时沿用原来的图标：打开时为 <see langword="true"/>，选了新图标或点「清除」后为 <see langword="false"/>。
    /// </summary>
    private bool _keepExistingIcon;


    /// <summary>
    /// 预览刷新的序号：选文件很快时，较早发起、较晚完成的预览不覆盖新的。
    /// </summary>
    private int _iconPreviewToken;


    public ImageSource? IconPreview { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 是否显示图标角上的「用回可执行文件的图标」：已选了图标文件，或沿用着原图标。
    /// </summary>
    public bool CanClearIcon => _pickedIcon is not null || _keepExistingIcon;


    /// <summary>
    /// 按当前来源刷新预览。预览用的是与入库同一套处理（方形 PNG），只在内存里，不落盘。
    /// </summary>
    private async void RefreshIconPreview()
    {
        int token = ++_iconPreviewToken;
        OnPropertyChanged(nameof(CanClearIcon));
        try
        {
            if (_pickedIcon is null && _keepExistingIcon)
            {
                // 图标文件名每次更换都不同，直接按路径加载不会命中旧缓存
                IconPreview = CustomGameService.GetIconFilePath(_editing) is string path ? new BitmapImage(new Uri(path)) : null;
                return;
            }
            string? source = _pickedIcon ?? (File.Exists(ExePath) ? ExePath : null);
            if (source is null)
            {
                IconPreview = null;
                return;
            }
            // 解 ico、取 exe 图标、编码 PNG 都放到后台线程；回到这里仍在 UI 线程，可以建 BitmapImage
            byte[]? png = await Task.Run(() => CustomGameService.BuildIconPngAsync(source));
            if (token != _iconPreviewToken)
            {
                return;
            }
            if (png is null)
            {
                IconPreview = null;
                return;
            }
            using InMemoryRandomAccessStream stream = new();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            BitmapImage bitmap = new();
            await bitmap.SetSourceAsync(stream);
            if (token == _iconPreviewToken)
            {
                IconPreview = bitmap;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Refresh custom game icon preview");
            if (token == _iconPreviewToken)
            {
                IconPreview = null;
            }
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
            if (!File.Exists(file))
            {
                return;
            }
            _pickedIcon = file;
            _keepExistingIcon = false;
            RefreshIconPreview();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game icon");
        }
    }


    [RelayCommand]
    private void ClearIcon()
    {
        _pickedIcon = null;
        _keepExistingIcon = false;
        RefreshIconPreview();
    }


    /// <summary>
    /// 指针移入图标：显示铅笔遮罩，提示点击可更换。
    /// </summary>
    /// <param name="sender">图标按钮。</param>
    /// <param name="e">指针事件参数。</param>
    private void Button_PickIcon_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        Border_IconHover.Opacity = 1;
    }


    /// <summary>
    /// 指针移出图标（含移到右上角的角标上）：收起铅笔遮罩。
    /// </summary>
    /// <param name="sender">图标按钮。</param>
    /// <param name="e">指针事件参数。</param>
    private void Button_PickIcon_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        Border_IconHover.Opacity = 0;
    }


    #endregion




    #region 背景


    /// <summary>
    /// 数据目录 <c>bg</c> 中的背景文件名；为 <see langword="null"/> 表示没选单个文件。
    /// </summary>
    public string? BackgroundFile
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(BackgroundText));
            }
        }
    }


    /// <summary>
    /// 背景文件夹的完整路径，与 <see cref="BackgroundFile"/> 最多只有一个不为空。
    /// </summary>
    public string? BackgroundFolder
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(BackgroundText));
                OnPropertyChanged(nameof(BackgroundFolderTip));
            }
        }
    }


    /// <summary>
    /// 路径条里显示的内容：文件夹路径或文件名，都没选时为 <see langword="null"/>。
    /// </summary>
    public string? BackgroundText => BackgroundFolder ?? BackgroundFile;


    /// <summary>
    /// 选了文件夹时路径条的悬停说明：完整路径（条里可能显示不全）和随机显示的规则。
    /// </summary>
    public string? BackgroundFolderTip => BackgroundFolder is null ? null : $"{BackgroundFolder}\n{Lang.CustomGame_BackgroundFolderTip}";


    /// <summary>
    /// 编辑时背景是否改过：没改就不动背景设置（保留用户在游戏设置里的选择）。
    /// </summary>
    private bool _backgroundChanged;


    /// <summary>
    /// 下拉按钮多一个箭头，文字较长的语言里会比上面选可执行文件的按钮宽，把那个按钮撑到同样宽。
    /// </summary>
    /// <param name="sender">选择背景的下拉按钮。</param>
    /// <param name="e">事件参数。</param>
    private void DropDownButton_PickBackground_Loaded(object sender, RoutedEventArgs e)
    {
        Button_PickExe.MinWidth = ((FrameworkElement)sender).ActualWidth;
    }


    /// <summary>
    /// 选择图片或视频作为背景：与「自定义背景」对话框同一套选择、校验与导入。
    /// </summary>
    [RelayCommand]
    private async Task PickBackgroundAsync()
    {
        try
        {
            ErrorMessage = null;
            if (await _backgroundService.ChangeCustomBackgroundFileAsync(this.XamlRoot) is not { Length: > 0 } name)
            {
                return;
            }
            BackgroundFolder = null;
            BackgroundFile = name;
            _backgroundChanged = true;
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Pick custom game background");
            ErrorMessage = Lang.CustomGame_BackgroundFailed;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game background");
            ErrorMessage = Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;
        }
    }


    /// <summary>
    /// 选择文件夹作为背景，里面至少要有一个能用的图片或视频。
    /// </summary>
    /// <param name="cancellationToken">对话框关闭时取消。</param>
    [RelayCommand]
    private async Task PickBackgroundFolderAsync(CancellationToken cancellationToken)
    {
        try
        {
            ErrorMessage = null;
            if (await FileDialogHelper.PickFolderAsync(this.XamlRoot) is not { Length: > 0 } folder)
            {
                return;
            }
            if (await _backgroundService.GetFolderBackgroundFileAsync(folder, null, true, cancellationToken) is null)
            {
                ErrorMessage = Lang.CustomGame_BackgroundFolderEmpty;
                return;
            }
            BackgroundFile = null;
            BackgroundFolder = folder;
            _backgroundChanged = true;
        }
        catch (OperationCanceledException)
        {
            // 对话框已关闭
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pick custom game background folder");
            ErrorMessage = Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;
        }
    }


    [RelayCommand]
    private void ClearBackground()
    {
        BackgroundFolder = null;
        BackgroundFile = null;
        _backgroundChanged = true;
    }


    /// <summary>
    /// 打开对话框时已保存的网络背景；添加时为空的设置。
    /// </summary>
    private readonly BackgroundLinks _savedLinks = new();


    /// <summary>
    /// 网络背景输入框的内容，每行一个链接。
    /// </summary>
    public string? BackgroundLinksText { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 每次切换到这个游戏时重新获取网络背景。
    /// </summary>
    public bool RefreshLinksOnSwitch { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 解析输入框里的链接，并把新增的下载一遍，确认能用作背景；原来就有的不再检查，断网时也能改名称等其他内容。
    /// </summary>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>
    /// 要保存的链接设置，以及第一个新增链接的背景文件名（没有新增时为 <see langword="null"/>）；
    /// 有链接不能用时返回 <see langword="null"/>，原因写进 <see cref="ErrorMessage"/>。
    /// </returns>
    private async Task<(BackgroundLinks Links, string? FirstNewFile)?> CheckBackgroundLinksAsync(CancellationToken cancellationToken)
    {
        BackgroundLinks result = new() { RefreshOnSwitch = RefreshLinksOnSwitch };
        if (!BackgroundLinks.TryParse(BackgroundLinksText, out List<(int Line, string Url)> links, out int invalidLine))
        {
            ErrorMessage = string.Format(Lang.CustomGame_BackgroundLinkInvalid, invalidLine);
            return null;
        }
        string? firstNewFile = null;
        foreach ((int line, string url) in links)
        {
            result.Urls.Add(url);
            if (_savedLinks.Urls.Contains(url))
            {
                continue;
            }
            try
            {
                string file = await _backgroundService.GetLinkBackgroundFileAsync(url, cancellationToken: cancellationToken);
                firstNewFile ??= Path.GetFileName(file);
            }
            catch (InvalidDataException ex)
            {
                _logger.LogWarning(ex, "Background link is not a supported image or video");
                ErrorMessage = string.Format(Lang.CustomGame_BackgroundLinkNotMedia, line);
                return null;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
            {
                _logger.LogWarning(ex, "Download background link");
                ErrorMessage = string.Format(Lang.CustomGame_BackgroundLinkFailed, line);
                return null;
            }
        }
        return (result, firstNewFile);
    }


    #endregion




    /// <summary>
    /// 底栏「添加 / 保存」：检查新增的网络背景，生成图标并登记或保存，成功后关闭对话框（<see cref="Result"/> 不为空）；
    /// 失败时留在对话框里显示原因。
    /// </summary>
    /// <param name="cancellationToken">对话框关闭时取消。</param>
    [RelayCommand]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            ErrorMessage = null;
            if (ExePath is not string exePath || !File.Exists(exePath))
            {
                ErrorMessage = Lang.CustomGame_ExeNotFound;
                return;
            }
            // 先查链接再写设置，链接有问题时什么都不改
            if (await CheckBackgroundLinksAsync(cancellationToken) is not (BackgroundLinks links, var firstNewFile))
            {
                return;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (_editing is null)
            {
                string? restoreId = RestorePlayTime ? RestoreCandidate?.Id : null;
                Result = await CustomGameService.AddAsync(GameName, exePath, _pickedIcon, BackgroundFile, restoreId);
            }
            else
            {
                // 沿用原图标时传 null；清除过则从（可能换过的）exe 重新提取
                string? iconSource = _pickedIcon ?? (_keepExistingIcon ? null : exePath);
                Result = await CustomGameService.UpdateAsync(_editing.Id, GameName, exePath, iconSource);
                if (Result is not null && _backgroundChanged)
                {
                    CustomGameService.SetBackground(Result.GameBiz, BackgroundFile);
                }
            }
            if (Result is null)
            {
                ErrorMessage = SaveFailedMessage;
                return;
            }
            if (_backgroundChanged && BackgroundFolder is not null)
            {
                CustomGameService.SetBackgroundFolder(Result.GameBiz, BackgroundFolder);
            }
            if (!links.IsSameAs(_savedLinks))
            {
                // 这次选了本地文件或文件夹就显示它，否则显示新加的链接
                bool pickedLocal = _backgroundChanged && BackgroundText is not null;
                CustomGameService.SetBackgroundLinks(Result.GameBiz, links, pickedLocal ? null : firstNewFile);
            }
            Hide();
        }
        catch (OperationCanceledException)
        {
            // 对话框已关闭
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save custom game");
            ErrorMessage = SaveFailedMessage;
        }
    }


    /// <summary>
    /// 右上角关闭：等同取消，<see cref="Result"/> 保持为空。已复制进 <c>bg</c> 的背景文件留着，见类注释。
    /// </summary>
    [RelayCommand]
    private void Close()
    {
        Hide();
    }


}

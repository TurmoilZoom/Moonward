using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Background;
using Starward.Features.Codec;
using Starward.Features.CustomGame;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;

#pragma warning disable MVVMTK0034 // Direct field reference to [ObservableProperty] backing field
#pragma warning disable MVVMTK0045 // Using [ObservableProperty] on fields is not AOT compatible for WinRT


namespace Starward.Features.GameLauncher;

[INotifyPropertyChanged]
public sealed partial class CustomBackgroundDialog : ContentDialog
{


    private readonly ILogger<CustomBackgroundDialog> _logger = AppConfig.GetLogger<CustomBackgroundDialog>();


    private readonly BackgroundService _backgroundService = AppConfig.GetService<BackgroundService>();


    public CustomBackgroundDialog()
    {
        this.InitializeComponent();
        this.Loaded += CustomBackgroundDialog_Loaded;
        this.Unloaded += CustomBackgroundDialog_Unloaded;
    }



    public GameId CurrentGameId { get; set; }


    public GameBiz CurrentGameBiz { get; set; }



    private void CustomBackgroundDialog_Loaded(object sender, RoutedEventArgs e)
    {
        CurrentGameBiz = CurrentGameId?.GameBiz ?? GameBiz.None;
        IsCustomGame = CurrentGameBiz.IsCustom;
        WeakReferenceMessenger.Default.Register<AccentColorChangedMessage>(this, OnAccentColorChanged);
        InitializeCustomBg();
    }


    private void CustomBackgroundDialog_Unloaded(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        // 对话框关掉后不再检查和更换文件夹
        ChangeCustomBgFolderCommand.Cancel();
    }


    /// <summary>
    /// 自定义背景的强调色变化后，刷新对话框自身的视觉树，
    /// 使“选择”等使用强调色的控件实时生效
    /// </summary>
    private void OnAccentColorChanged(object _, AccentColorChangedMessage __)
    {
        try
        {
            if (this.Content is FrameworkElement ele)
            {
                ele.RequestedTheme = ele.ActualTheme switch
                {
                    ElementTheme.Light => ElementTheme.Dark,
                    ElementTheme.Dark => ElementTheme.Light,
                    _ => ElementTheme.Default,
                };
                ele.RequestedTheme = ElementTheme.Default;
            }
        }
        catch { }
    }



    [RelayCommand]
    private void Close()
    {
        this.Hide();
    }



    /// <summary>
    /// 是否启用自定义背景
    /// </summary>
    [ObservableProperty]
    public bool _EnableCustomBg;
    partial void OnEnableCustomBgChanged(bool value)
    {
        AppConfig.SetEnableCustomBg(CurrentGameBiz, value);
        if (value)
        {
            // 启用自定义背景时，将其记录为当前使用的背景。
            string? customBg = AppConfig.GetCustomBg(CurrentGameBiz);
            if (!string.IsNullOrWhiteSpace(customBg))
            {
                AppConfig.SetBg(CurrentGameBiz, customBg);
            }
        }
        // 音量随自定义背景开关联动：关闭时静音，开启时恢复该游戏的音量。
        WeakReferenceMessenger.Default.Send(new VideoBgVolumeChangedMessage(value ? _videoBgVolume : 0));
        OnPropertyChanged(nameof(VideoBgVolume));
        OnPropertyChanged(nameof(VideoBgVolumeButtonIcon));
        WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
    }


    /// <summary>
    /// 自定义背景，文件名，存储在 UserDataFolder/bg
    /// </summary>
    public string? CustomBg
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CustomBgText));
            }
        }
    }


    /// <summary>
    /// 是否为自定义游戏，只有自定义游戏能选文件夹。
    /// </summary>
    public bool IsCustomGame { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 自定义游戏的背景文件夹，与 <see cref="CustomBg"/> 最多只有一个不为空。
    /// </summary>
    public string? CustomBgFolder
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CustomBgText));
                OnPropertyChanged(nameof(CustomBgFolderTip));
            }
        }
    }


    /// <summary>
    /// 「选择」按钮旁边显示的内容：文件夹路径或文件名，都没有时为 null。
    /// </summary>
    public string? CustomBgText => CustomBgFolder ?? CustomBg;


    /// <summary>
    /// 选了文件夹时的悬停说明：完整路径和随机显示的规则。
    /// </summary>
    public string? CustomBgFolderTip => CustomBgFolder is null ? null : $"{CustomBgFolder}\n{Lang.CustomGame_BackgroundFolderTip}";


    /// <summary>
    /// 背景文件夹自动更换可选的间隔（分钟），0 为不自动更换。
    /// </summary>
    private static readonly int[] FolderIntervalMinutes = [0, 1, 5, 10, 30, 60];


    /// <summary>
    /// <see cref="FolderIntervalMinutes"/> 对应的选项文字。
    /// </summary>
    public List<string> CustomBgFolderIntervals { get; } = FolderIntervalMinutes
        .Select(x => x == 0 ? Lang.CustomGame_BackgroundFolderAutoChangeOff : string.Format(Lang.CustomGame_BackgroundFolderAutoChangeMinutes, x))
        .ToList();


    /// <summary>
    /// 当前选中的间隔，为 <see cref="FolderIntervalMinutes"/> 的序号。
    /// </summary>
    public int CustomBgFolderIntervalIndex
    {
        get;
        set
        {
            if (value < 0 || !SetProperty(ref field, value))
            {
                return;
            }
            int minutes = FolderIntervalMinutes[value];
            // 打开对话框时按设置赋初值也会走到这里
            if (minutes != AppConfig.GetBackgroundFolderInterval(CurrentGameBiz))
            {
                AppConfig.SetBackgroundFolderInterval(CurrentGameBiz, minutes);
                // 背景不变，只为按新间隔重新计时
                WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
            }
        }
    }


    /// <summary>
    /// 修改背景错误信息
    /// </summary>
    public string? ChangeBgError { get; set => SetProperty(ref field, value); }


    private void InitializeCustomBg()
    {
        _EnableCustomBg = AppConfig.GetEnableCustomBg(CurrentGameBiz);
        CustomBg = AppConfig.GetCustomBg(CurrentGameBiz);
        CustomBgFolder = IsCustomGame && AppConfig.GetBackgroundFolder(CurrentGameBiz) is { Length: > 0 } folder ? folder : null;
        CustomBgFolderIntervalIndex = Math.Max(0, Array.IndexOf(FolderIntervalMinutes, AppConfig.GetBackgroundFolderInterval(CurrentGameBiz)));
        _videoBgVolume = AppConfig.GetVideoBgVolume(CurrentGameBiz);
        OnPropertyChanged(nameof(EnableCustomBg));
        OnPropertyChanged(nameof(VideoBgVolume));
        OnPropertyChanged(nameof(VideoBgVolumeButtonIcon));
    }



    /// <summary>
    /// 修改自定义背景
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task ChangeCustomBgAsync()
    {
        try
        {
            ChangeBgError = null;
            string? name = await _backgroundService.ChangeCustomBackgroundFileAsync(this.XamlRoot);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }
            // 可能还在检查刚选的文件夹（网络盘会很慢），以后选的为准
            ChangeCustomBgFolderCommand.Cancel();
            CustomBg = name;
            CustomBgFolder = null;
            AppConfig.SetCustomBg(CurrentGameBiz, name);
            AppConfig.SetBg(CurrentGameBiz, name);
            WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
        }
        catch (COMException ex)
        {
            ChangeBgError = Lang.GameLauncherSettingDialog_CannotDecodeFile;
            _logger.LogError(ex, "Change custom background failed");
        }
        catch (Exception ex)
        {
            ChangeBgError = Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;
            _logger.LogError(ex, "Change custom background failed");
        }
    }



    /// <summary>
    /// 自定义游戏选择背景文件夹，里面至少要有一个能用的图片或视频。选好立即生效，取代原来的单个文件。
    /// </summary>
    /// <param name="cancellationToken">对话框关闭，或检查期间又选了单个文件时取消。</param>
    [RelayCommand]
    private async Task ChangeCustomBgFolderAsync(CancellationToken cancellationToken)
    {
        try
        {
            ChangeBgError = null;
            if (await FileDialogHelper.PickFolderAsync(this.XamlRoot) is not { Length: > 0 } folder)
            {
                return;
            }
            if (await _backgroundService.GetFolderBackgroundFileAsync(folder, null, true, cancellationToken) is null)
            {
                ChangeBgError = Lang.CustomGame_BackgroundFolderEmpty;
                return;
            }
            cancellationToken.ThrowIfCancellationRequested();
            ApplyCustomBgFolder(folder);
        }
        catch (OperationCanceledException)
        {
            // 对话框已关闭，或改选了单个文件
        }
        catch (Exception ex)
        {
            ChangeBgError = Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;
            _logger.LogError(ex, "Change custom background folder failed");
        }
    }


    /// <summary>
    /// 保存并显示选好的背景文件夹。
    /// </summary>
    /// <param name="folder">文件夹的完整路径。</param>
    private void ApplyCustomBgFolder(string folder)
    {
        CustomGameService.SetBackgroundFolder(CurrentGameBiz, folder);
        CustomBg = null;
        CustomBgFolder = folder;
        if (EnableCustomBg)
        {
            WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
        }
        else
        {
            // 检查文件夹期间把开关关掉了：同拖放文件，重新打开，由它通知刷新
            EnableCustomBg = true;
        }
    }



    /// <summary>
    /// 打开自定义背景文件，或背景文件夹
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task OpenCustomBgAsync()
    {
        try
        {
            if (CustomBgFolder is not null)
            {
                await Launcher.LaunchFolderPathAsync(CustomBgFolder);
                return;
            }
            string path = BackgroundService.ResolveBackgroundFile(Path.Join(AppConfig.CacheFolder, "bg", CustomBg)) ?? string.Empty;
            // 解不动的 webm 转码后原片会被删掉，打开实际在播的转码产物
            if (VideoTranscodeService.TryGetTranscodedFile(path, out string? transcoded))
            {
                path = transcoded;
            }
            if (File.Exists(path))
            {
                await Launcher.LaunchUriAsync(new Uri(path));
            }
        }
        catch { }
    }



    /// <summary>
    /// 删除自定义背景。选的是文件夹时只清掉设置，不动文件夹里的文件
    /// </summary>
    [RelayCommand]
    private void DeleteCustomBg()
    {
        CustomBg = null;
        AppConfig.SetCustomBg(CurrentGameBiz, null);
        if (CustomBgFolder is not null)
        {
            CustomBgFolder = null;
            AppConfig.SetBackgroundFolder(CurrentGameBiz, null);
        }
        WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
    }



    /// <summary>
    /// 视频背景音量，每个游戏区服独立设置。关闭自定义背景时显示为 0 且不可调整。
    /// </summary>
    private int _videoBgVolume;
    public int VideoBgVolume
    {
        get => EnableCustomBg ? _videoBgVolume : 0;
        set
        {
            // 关闭自定义背景时不可调整。
            if (!EnableCustomBg)
            {
                return;
            }
            if (SetProperty(ref _videoBgVolume, value))
            {
                OnPropertyChanged(nameof(VideoBgVolumeButtonIcon));
                WeakReferenceMessenger.Default.Send(new VideoBgVolumeChangedMessage(value));
                AppConfig.SetVideoBgVolume(CurrentGameBiz, value);
            }
        }
    }



    /// <summary>
    /// 音量图标
    /// </summary>
    public string VideoBgVolumeButtonIcon => VideoBgVolume switch
    {
        > 66 => "",
        > 33 => "",
        > 1 => "",
        _ => "",
    };


    private int notMuteVolume = 100;

    /// <summary>
    /// 静音
    /// </summary>
    [RelayCommand]
    private void Mute()
    {
        if (VideoBgVolume > 0)
        {
            notMuteVolume = VideoBgVolume;
            VideoBgVolume = 0;
        }
        else
        {
            VideoBgVolume = notMuteVolume;
        }
    }



    /// <summary>
    /// 接受拖放文件
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_BackgroundDragIn_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
    }



    /// <summary>
    /// 拖放文件，修改自定义背景
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private async void Grid_BackgroundDragIn_Drop(object sender, DragEventArgs e)
    {
        ChangeBgError = null;
        var defer = e.GetDeferral();
        try
        {
            if ((await e.DataView.GetStorageItemsAsync()).FirstOrDefault() is StorageFile file)
            {
                string? name = await BackgroundService.ChangeCustomBackgroundFileAsync(file);
                if (string.IsNullOrWhiteSpace(name))
                {
                    return;
                }
                ChangeCustomBgFolderCommand.Cancel();
                CustomBg = name;
                CustomBgFolder = null;
                AppConfig.SetCustomBg(CurrentGameBiz, name);
                AppConfig.SetBg(CurrentGameBiz, name);
                if (EnableCustomBg)
                {
                    WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
                }
                else
                {
                    EnableCustomBg = true;
                }
            }
        }
        catch (COMException ex)
        {
            ChangeBgError = Lang.GameLauncherSettingDialog_CannotDecodeFile;
            _logger.LogError(ex, "Change custom background failed");
        }
        catch (Exception ex)
        {
            ChangeBgError = Lang.GameLauncherSettingDialog_AnUnknownErrorOccurredPleaseCheckTheLogs;
            _logger.LogError(ex, "Change custom background failed");
        }
        defer.Complete();
    }



    private void TextBlock_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
    {
        if (sender.FontSize > 12)
        {
            sender.FontSize -= 1;
        }
    }


}

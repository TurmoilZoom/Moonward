using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Starward.Features.ScreenRecord;
using Starward.Features.Screenshot;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.System;


namespace Starward.Features.Setting;

public sealed partial class ScreenRecordSetting : PageBase
{

    private readonly ILogger<ScreenRecordSetting> _logger = AppConfig.GetLogger<ScreenRecordSetting>();


    public ScreenRecordSetting()
    {
        InitializeComponent();
        HotkeyManager.InitializeHotkeyInput(HotkeyInput_ScreenRecord);
        HotkeyManager.InitializeHotkeyInput(HotkeyInput_InstantReplay);
    }


    protected override void OnLoaded()
    {
        // 本页开着时也可能在托盘菜单里切换
        WeakReferenceMessenger.Default.Register<HotkeyEnabledChangedMessage>(this, (_, message) =>
        {
            if (message.HotkeyId == HotkeyManager.ScreenRecord.Id)
            {
                HotkeyManager.InitializeHotkeyInput(HotkeyInput_ScreenRecord);
                RecordingShortcutDescription = GetRecordingShortcutDescription();
            }
            else if (message.HotkeyId == HotkeyManager.InstantReplay.Id)
            {
                EnableInstantReplay = HotkeyManager.IsEnabled(message.HotkeyId);
            }
        });
    }


    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }


    #region Hotkey


    /// <summary>录屏快捷键的说明，禁用时改为提示去哪里启用。</summary>
    public string RecordingShortcutDescription { get; private set => SetProperty(ref field, value); } = GetRecordingShortcutDescription();


    private static string GetRecordingShortcutDescription()
    {
        return HotkeyManager.GetDescriptionOrDisabledTip(HotkeyManager.ScreenRecord.Id, Lang.ScreenRecordSetting_RecordingShortcutDescription);
    }


    private void HotkeyInput_HotkeyEditing(object sender, HotkeyInputEventArg e)
    {
        try
        {
            HotkeyManager.UnregisterHotkey(e.HotkeyId);
        }
        catch { }
    }


    private void HotkeyInput_HotkeyDeleted(object sender, HotkeyInputEventArg e)
    {
        try
        {
            this.XamlRoot.Content.Focus(FocusState.Programmatic);
            HotkeyManager.DeleteHotkey(e.HotkeyId);
        }
        catch { }
    }


    private void HotkeyInput_HotkeyEditFinished(object sender, HotkeyEditFinishedEventArg e)
    {
        try
        {
            this.XamlRoot.Content.Focus(FocusState.Programmatic);
            HotkeyManager.ApplyEditedHotkey((HotkeyInput)sender, e);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hotkey edit finished");
            InAppToast.MainWindow?.Error(ex, Lang.HotkeySetting_FailedToRegisterTheShortcutKeys);
        }
    }


    #endregion




    /// <summary>录像的保存位置，与截图同一个文件夹。</summary>
    public string Folder { get; } = ScreenshotHelper.GetScreenshotFolder();


    /// <summary>保存位置的说明，文件夹在「游戏截图」页更改。</summary>
    public string FolderDescription => string.Format(Lang.ScreenRecordSetting_SavedWithScreenshots, Lang.MainPage_GameScreenshot);


    /// <summary>页面底部的格式与限制说明。单键快捷键需要管理员权限这一条与其他设置快捷键的页面共用文案。</summary>
    public string Notes => $"{Lang.ScreenRecordSetting_Description}\n• {Lang.HotkeySetting_SingleKeyShortcutsTips}\n{string.Format(Lang.ScreenRecordSetting_ControllerTips, Lang.SettingPage_ControllerEnhancement)}";


    /// <summary>帧率选项的序号，与 <see cref="RecordingFormat.FpsOptions"/> 一一对应。</summary>
    public int FpsIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1，不能存进设置
            if (value >= 0 && SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordFps = RecordingFormat.FpsOptions[value];
                OnPropertyChanged(nameof(FpsDescription));
                OnPropertyChanged(nameof(QualityDescription));
                OnPropertyChanged(nameof(ReplayLengthDescription));
            }
        }
    } = Math.Max(0, Array.FindLastIndex(RecordingFormat.FpsOptions, x => x <= AppConfig.ScreenRecordFps));


    /// <summary>帧率的说明；主显示器的分辨率太高、达不到所选帧率时，改为说明实际会录多少帧。</summary>
    public string FpsDescription
    {
        get
        {
            SizeInt32 screen = GetPrimaryScreenSize();
            int fps = WindowRecorder.GetActualFps(screen, AppConfig.ScreenRecordFps);
            return fps < AppConfig.ScreenRecordFps
                ? string.Format(Lang.ScreenRecordSetting_FpsLimitedDescription, $"{screen.Width}×{screen.Height}", fps)
                : Lang.ScreenRecordSetting_FpsDescription;
        }
    }


    /// <summary>画质选项的序号，与 <see cref="RecordingQuality"/> 的数值一致。</summary>
    public int QualityIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1，不能存进设置
            if (value >= 0 && SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordQuality = (RecordingQuality)value;
                OnPropertyChanged(nameof(QualityDescription));
                OnPropertyChanged(nameof(ReplayLengthDescription));
            }
        }
    } = (int)(Enum.IsDefined(AppConfig.ScreenRecordQuality) ? AppConfig.ScreenRecordQuality : RecordingQuality.Standard);


    /// <summary>按主显示器的分辨率、当前帧率和画质估算每分钟录像的大小。</summary>
    public string QualityDescription
    {
        get
        {
            SizeInt32 screen = GetPrimaryScreenSize();
            int fps = WindowRecorder.GetActualFps(screen, AppConfig.ScreenRecordFps);
            long size = (WindowRecorder.EstimateBitrate(screen, fps, (RecordingQuality)QualityIndex) / 8L + WindowRecorder.AudioBytesPerSecond) * 60;
            return string.Format(Lang.ScreenRecordSetting_VideoQualityDescription, $"{screen.Width}×{screen.Height}", fps, FormatEstimatedSize(size));
        }
    }


    private static SizeInt32 GetPrimaryScreenSize()
    {
        RectInt32 screen = DisplayArea.Primary.OuterBounds;
        return new SizeInt32(screen.Width, screen.Height);
    }


    /// <summary>估算出的大小只取大概：1 GB 以下精确到 10 MB，以上保留一位小数。</summary>
    /// <param name="size">字节数。</param>
    private static string FormatEstimatedSize(double size)
    {
        return size >= 1 << 30 ? $"{size / (1 << 30):F1} GB" : $"{Math.Round(size / (1 << 20) / 10) * 10:F0} MB";
    }


    public bool RecordCursor
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordCursor = value;
            }
        }
    } = AppConfig.ScreenRecordCursor;


    public bool RecordAudio
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordAudio = value;
            }
        }
    } = AppConfig.ScreenRecordAudio;


    public bool RecordMicrophone
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordMicrophone = value;
            }
        }
    } = AppConfig.ScreenRecordMicrophone;


    public bool ShowIndicator
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.ScreenRecordShowIndicator = value;
            }
        }
    } = AppConfig.ScreenRecordShowIndicator;


    /// <summary>即时回放，同时启用或停用它的快捷键。</summary>
    public bool EnableInstantReplay
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                HotkeyManager.SetEnabled(HotkeyManager.InstantReplay.Id, value);
                // 切换会注册或注销热键，按最新结果刷新冲突警告
                HotkeyManager.InitializeHotkeyInput(HotkeyInput_InstantReplay);
            }
        }
    } = HotkeyManager.IsEnabled(HotkeyManager.InstantReplay.Id);


    /// <summary>回放时长的选项文本，与 <see cref="InstantReplayService.SecondsOptions"/> 一一对应。</summary>
    public string[] ReplayLengthOptions { get; } = [.. InstantReplayService.SecondsOptions.Select(x => x < 60 ? string.Format(Lang.InstantReplay_Seconds, x) : string.Format(Lang.InstantReplay_Minutes, x / 60))];


    public int ReplayLengthIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1，不能存进设置
            if (value >= 0 && SetProperty(ref field, value))
            {
                AppConfig.InstantReplaySeconds = InstantReplayService.SecondsOptions[value];
                OnPropertyChanged(nameof(ReplayLengthDescription));
            }
        }
    } = Math.Max(0, Array.FindLastIndex(InstantReplayService.SecondsOptions, x => x <= AppConfig.InstantReplaySeconds));


    /// <summary>按主显示器的分辨率、当前帧率和画质估算所选时长占用的内存。</summary>
    public string ReplayLengthDescription
    {
        get
        {
            SizeInt32 screen = GetPrimaryScreenSize();
            int fps = WindowRecorder.GetActualFps(screen, AppConfig.ScreenRecordFps);
            long size = InstantReplayService.EstimateMemory(screen, fps, (RecordingQuality)QualityIndex, InstantReplayService.SecondsOptions[ReplayLengthIndex]);
            return string.Format(Lang.InstantReplay_ReplayLengthDescription, $"{screen.Width}×{screen.Height}", fps, FormatEstimatedSize(size));
        }
    }


    /// <summary>打开保存位置。</summary>
    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        try
        {
            // 还没有截图和录像时默认文件夹不存在
            Directory.CreateDirectory(Folder);
            await Launcher.LaunchFolderPathAsync(Folder);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open recording folder");
        }
    }


}

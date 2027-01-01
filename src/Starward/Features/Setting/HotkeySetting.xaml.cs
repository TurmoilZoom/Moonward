using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Linq;


namespace Starward.Features.Setting;

public sealed partial class HotkeySetting : PageBase
{

    private readonly ILogger<HotkeySetting> _logger = AppConfig.GetLogger<HotkeySetting>();


    /// <summary>每个快捷键一行：按键和启用开关。</summary>
    private readonly (HotkeyInput Input, ToggleSwitch Switch)[] _rows;


    public HotkeySetting()
    {
        InitializeComponent();
        _rows =
        [
            (HotkeyInput_ShowMainWindow, ToggleSwitch_ShowMainWindow),
            (HotkeyInput_ScreenshotCapture, ToggleSwitch_ScreenshotCapture),
            (HotkeyInput_UpdateGachaLog, ToggleSwitch_UpdateGachaLog),
            (HotkeyInput_ScreenRecord, ToggleSwitch_ScreenRecord),
            (HotkeyInput_InstantReplay, ToggleSwitch_InstantReplay),
            (HotkeyInput_PerformanceOverlay, ToggleSwitch_PerformanceOverlay),
        ];
        foreach (var row in _rows)
        {
            RefreshRow(row.Input.HotkeyId);
        }
    }



    /// <summary>
    /// 按当前配置刷新一行的开关和按键（没有启用的调暗，注册失败的显示警告）。
    /// </summary>
    /// <param name="hotkeyId">热键 Id，见 <see cref="HotkeyManager.GetHotkeyInfo"/>。</param>
    private void RefreshRow(int hotkeyId)
    {
        try
        {
            var (input, toggleSwitch) = _rows.First(x => x.Input.HotkeyId == hotkeyId);
            toggleSwitch.IsOn = HotkeyManager.IsEnabled(hotkeyId);
            HotkeyManager.InitializeHotkeyInput(input);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh hotkey {id}", hotkeyId);
        }
    }


    /// <summary>
    /// 切换启用开关：立即注册或注销对应的快捷键，并刷新这一行。
    /// </summary>
    /// <param name="sender">被切换的开关。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void ToggleSwitch_Hotkey_Toggled(object sender, RoutedEventArgs e)
    {
        try
        {
            var (input, toggleSwitch) = _rows.First(x => ReferenceEquals(x.Switch, sender));
            if (toggleSwitch.IsOn == HotkeyManager.IsEnabled(input.HotkeyId))
            {
                // 打开页面时给开关赋初值也会触发
                return;
            }
            HotkeyManager.SetEnabled(input.HotkeyId, toggleSwitch.IsOn);
            RefreshRow(input.HotkeyId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toggle hotkey");
        }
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
            HotkeyManager.DeleteHotkey(e.HotkeyId);
        }
        catch { }
    }



    private void HotkeyInput_HotkeyEditFinished(object sender, HotkeyEditFinishedEventArg e)
    {
        try
        {
            HotkeyManager.ApplyEditedHotkey((HotkeyInput)sender, e);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hotkey edit finished");
            InAppToast.MainWindow?.Error(ex, Lang.HotkeySetting_FailedToRegisterTheShortcutKeys);
        }
    }




}

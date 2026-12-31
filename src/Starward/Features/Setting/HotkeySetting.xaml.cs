using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Controls;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Linq;


namespace Starward.Features.Setting;

public sealed partial class HotkeySetting : PageBase
{

    private readonly ILogger<HotkeySetting> _logger = AppConfig.GetLogger<HotkeySetting>();


    /// <summary>每个快捷键一行：按键输入框、启用开关和所在的卡片。</summary>
    private readonly (HotkeyInput Input, ToggleSwitch Switch, SettingCard Card)[] _rows;


    public HotkeySetting()
    {
        InitializeComponent();
        _rows =
        [
            (HotkeyInput_ShowMainWindow, ToggleSwitch_ShowMainWindow, SettingCard_ShowMainWindow),
            (HotkeyInput_ScreenshotCapture, ToggleSwitch_ScreenshotCapture, SettingCard_ScreenshotCapture),
            (HotkeyInput_UpdateGachaLog, ToggleSwitch_UpdateGachaLog, SettingCard_UpdateGachaLog),
            (HotkeyInput_ScreenRecord, ToggleSwitch_ScreenRecord, SettingCard_ScreenRecord),
            (HotkeyInput_InstantReplay, ToggleSwitch_InstantReplay, SettingCard_InstantReplay),
            (HotkeyInput_PerformanceOverlay, ToggleSwitch_PerformanceOverlay, SettingCard_PerformanceOverlay),
        ];
        CheckBox_ShowMainWindowGameRunningOnly.IsChecked = HotkeyManager.IsGameRunningOnly(HotkeyInput_ShowMainWindow.HotkeyId);
        foreach (var row in _rows)
        {
            RefreshRow(row.Input.HotkeyId);
        }
    }



    protected override void OnLoaded()
    {
        // 本页开着时也可能在托盘菜单里切换
        WeakReferenceMessenger.Default.Register<HotkeyEnabledChangedMessage>(this, (_, message) => RefreshRow(message.HotkeyId));
    }


    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }



    /// <summary>
    /// 按当前配置刷新一行的开关、按键（含冲突警告）和说明。
    /// </summary>
    /// <param name="hotkeyId">热键 Id，见 <see cref="HotkeyManager.GetHotkeyInfo"/>。</param>
    private void RefreshRow(int hotkeyId)
    {
        try
        {
            var (input, toggleSwitch, card) = _rows.First(x => x.Input.HotkeyId == hotkeyId);
            // 与配置一致时赋值不会触发 Toggled；触发了 SetEnabled 也会因状态相同直接返回
            toggleSwitch.IsOn = HotkeyManager.IsEnabled(hotkeyId);
            HotkeyManager.InitializeHotkeyInput(input);
            card.Description = GetDescription(hotkeyId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh hotkey {id}", hotkeyId);
        }
    }


    /// <summary>
    /// 一行的说明。即时回放和性能监控的开关控制的是整个功能，始终写明打开后会做什么，免得当成只是启用快捷键而误开。
    /// </summary>
    /// <param name="hotkeyId">热键 Id，见 <see cref="HotkeyManager.GetHotkeyInfo"/>。</param>
    /// <returns>说明文本；不需要说明时返回 null。</returns>
    private static string? GetDescription(int hotkeyId)
    {
        if (hotkeyId == HotkeyManager.InstantReplay.Id)
        {
            return Lang.InstantReplay_Description;
        }
        if (hotkeyId == HotkeyManager.PerformanceOverlay.Id)
        {
            return Lang.PerformanceOverlay_EnableDescription;
        }
        if (!HotkeyManager.IsEnabled(hotkeyId))
        {
            return Lang.Common_Disabled;
        }
        // 「打开主窗口」是否仅游戏运行时生效由旁边的复选框表示
        return hotkeyId == HotkeyManager.ShowMainWindow.Id ? null : Lang.HotkeySetting_GameRunningOnly;
    }


    /// <summary>
    /// 切换启用开关：立即注册或注销对应的快捷键，这一行随 <see cref="HotkeyEnabledChangedMessage"/> 刷新。
    /// </summary>
    /// <param name="sender">被切换的开关。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void ToggleSwitch_Hotkey_Toggled(object sender, RoutedEventArgs e)
    {
        try
        {
            var (input, toggleSwitch, _) = _rows.First(x => ReferenceEquals(x.Switch, sender));
            HotkeyManager.SetEnabled(input.HotkeyId, toggleSwitch.IsOn);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toggle hotkey");
        }
    }


    /// <summary>
    /// 勾选/取消「仅游戏运行时生效」。用 Click 而非 Checked：初始化时给 IsChecked 赋值不会触发它。
    /// </summary>
    /// <param name="sender">被点击的复选框。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void CheckBox_GameRunningOnly_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            HotkeyManager.SetGameRunningOnly(HotkeyInput_ShowMainWindow.HotkeyId, CheckBox_ShowMainWindowGameRunningOnly.IsChecked is true);
            // 切换会注册或注销热键，按最新结果刷新冲突警告
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_ShowMainWindow);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Set hotkey game running only");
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




}

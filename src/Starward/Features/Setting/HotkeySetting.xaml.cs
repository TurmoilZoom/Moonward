using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Frameworks;
using Starward.Helpers;
using System;


namespace Starward.Features.Setting;

public sealed partial class HotkeySetting : PageBase
{

    private readonly ILogger<HotkeySetting> _logger = AppConfig.GetLogger<HotkeySetting>();


    public HotkeySetting()
    {
        InitializeComponent();
        InitializeHotkeyInput();
    }




    private void InitializeHotkeyInput()
    {
        try
        {
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_ShowMainWindow);
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_ScreenshotCapture);
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_UpdateGachaLog);
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_ScreenRecord);
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_InstantReplay);
            HotkeyManager.InitializeHotkeyInput(HotkeyInput_PerformanceOverlay);
            SettingCard_InstantReplay.Description = HotkeyManager.IsEnabled(HotkeyInput_InstantReplay.HotkeyId) ? Lang.HotkeySetting_GameRunningOnly : Lang.Common_Disabled;
            SettingCard_PerformanceOverlay.Description = HotkeyManager.IsEnabled(HotkeyInput_PerformanceOverlay.HotkeyId) ? Lang.HotkeySetting_GameRunningOnly : Lang.Common_Disabled;
            CheckBox_ShowMainWindowGameRunningOnly.IsChecked = HotkeyManager.IsGameRunningOnly(HotkeyInput_ShowMainWindow.HotkeyId);
        }
        catch { }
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

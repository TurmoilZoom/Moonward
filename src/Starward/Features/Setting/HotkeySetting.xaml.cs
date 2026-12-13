using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using Vanara.PInvoke;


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
            CheckBox_ShowMainWindowGameRunningOnly.IsChecked = HotkeyManager.IsGameRunningOnly(HotkeyInput_ShowMainWindow.HotkeyId);
            CheckBox_ScreenshotCaptureGameRunningOnly.IsChecked = HotkeyManager.IsGameRunningOnly(HotkeyInput_ScreenshotCapture.HotkeyId);
            CheckBox_UpdateGachaLogGameRunningOnly.IsChecked = HotkeyManager.IsGameRunningOnly(HotkeyInput_UpdateGachaLog.HotkeyId);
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
            HotkeyInput input = sender switch
            {
                _ when ReferenceEquals(sender, CheckBox_ShowMainWindowGameRunningOnly) => HotkeyInput_ShowMainWindow,
                _ when ReferenceEquals(sender, CheckBox_UpdateGachaLogGameRunningOnly) => HotkeyInput_UpdateGachaLog,
                _ => HotkeyInput_ScreenshotCapture,
            };
            HotkeyManager.SetGameRunningOnly(input.HotkeyId, ((CheckBox)sender).IsChecked is true);
            // 切换会注册或注销热键，按最新结果刷新冲突警告
            HotkeyManager.InitializeHotkeyInput(input);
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
            if (e.HotkeyAvaliable)
            {
                Win32Error error = HotkeyManager.RegisterHotkey(e.HotkeyId, (User32.HotKeyModifiers)e.fsModifiers, (User32.VK)e.Key);
                if (error.Succeeded && e.HotkeyChanged)
                {
                    ((HotkeyInput)sender).State = HoykeyInputState.Success;
                }
                else
                {
                    if (e.HotkeyChanged)
                    {
                        string? hotkey = HotkeyInput.GetHotkeyText(e.fsModifiers, (uint)e.Key);
                        if (error == Win32Error.ERROR_HOTKEY_ALREADY_REGISTERED)
                        {
                            InAppToast.MainWindow?.Warning(null, string.Format(Lang.HotkeyManager_TheShortcutKeys0IsAlreadyInUse, hotkey));
                        }
                        else
                        {
                            InAppToast.MainWindow?.Warning(null, string.Format(Lang.HotkeyManager_FailedToRegisterTheShortcutKeys0, hotkey));
                        }
                        ((HotkeyInput)sender).State = HoykeyInputState.Warning;
                    }
                    else
                    {
                        var info = HotkeyManager.GetHotkeyInfo(e.HotkeyId);
                        if (info?.Error.Failed ?? false)
                        {
                            ((HotkeyInput)sender).State = HoykeyInputState.Warning;
                        }
                    }

                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hotkey edit finished");
            InAppToast.MainWindow?.Error(ex, Lang.HotkeySetting_FailedToRegisterTheShortcutKeys);
        }
    }




}

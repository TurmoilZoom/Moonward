using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Serilog;
using Starward.Helpers;
using Starward.Language;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Windows.UI.Notifications;

namespace Starward.Features.Notification;

/// <summary>用户开启提醒或主动测试时的通知检查。后台发送不弹应用内提示。</summary>
internal static class SystemNotificationFeedback
{

    /// <summary>Windows 系统通知设置页。</summary>
    private static readonly Uri SettingsUri = new("ms-settings:notifications");

    private static WeakReference<InfoBar>? _lastWarning;

    // 各入口共用同一个测试通知 Tag，较早的 Failed 回调不能覆盖新一次检查的结果。
    private static int _checkVersion;


    /// <summary>从铃铛菜单检查通知，仅在发现问题时收起卡片，方便用户点击设置链接。</summary>
    /// <param name="owner">当前菜单或所属卡片。</param>
    /// <param name="sendTest">是否由用户明确请求发送测试通知。</param>
    public static void CheckFromMenu(FlyoutBase owner, bool sendTest = false)
    {
        Check(sendTest, warning =>
        {
            if (_lastWarning?.TryGetTarget(out var previous) == true)
            {
                previous.IsOpen = false;
            }
            if (warning is null)
            {
                return;
            }
            owner.Hide();
            var settings = new HyperlinkButton { Content = Lang.DailyNoteNotify_OpenSystemSettings };
            var bar = new InfoBar
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Severity = InfoBarSeverity.Warning,
                Message = warning,
                ActionButton = settings,
            };
            settings.Click += async (_, _) =>
            {
                if (await TryOpenSettingsAsync())
                {
                    bar.IsOpen = false;
                }
                else if (bar.IsOpen)
                {
                    bar.Message = Lang.SystemNotificationSetting_OpenFailed;
                }
            };
            _lastWarning = new(bar);
            InAppToast.MainWindow?.Show(bar, duration: 10000);
        });
    }


    /// <summary>显式打开 Windows 通知设置，系统启动器拒绝请求时再通过桌面 Shell 打开。</summary>
    /// <returns>是否成功向系统提交了打开设置的请求。</returns>
    public static async Task<bool> TryOpenSettingsAsync()
    {
        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(SettingsUri))
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Launch Windows notification settings");
        }

        try
        {
            // Shell 激活已有的设置窗口时可能没有新进程，不能按返回值是否为空判断成败。
            using var process = Process.Start(new ProcessStartInfo(SettingsUri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Open Windows notification settings via Shell");
            return false;
        }
    }


    /// <summary>在 UI 线程检查通知状态。仅手动测试会发通知，点击该通知打开主窗口。</summary>
    /// <param name="sendTest">是否发送测试通知。</param>
    /// <param name="report">在 UI 线程接收警告，空表示清除旧提示。Windows 异步报告失败时会再次调用。</param>
    public static void Check(bool sendTest, Action<string?> report)
    {
        int version = ++_checkVersion;
        string? warning = GetWarning(out bool firstUse);
        if (warning is not null || !sendTest)
        {
            report(warning);
            return;
        }

        var queue = DispatcherQueue.GetForCurrentThread();
        bool sent = SystemNotificationService.Show(new SystemNotification
        {
            Title = SystemNotificationService.DisplayName,
            Lines = [Lang.SystemNotificationSetting_TestMessage],
            LaunchUri = NotificationActivation.BuildOpenUri(null, 0),
            Tag = "test",
        }, () => queue.TryEnqueue(() =>
        {
            if (version == _checkVersion && warning is null)
            {
                report(GetWarning(out _) ?? Lang.SystemNotificationSetting_SendFailed);
            }
        }));

        // 新身份可能要等第一次 Show 后才能读到开关。Show 成功只说明已提交给 Windows。
        if (firstUse || !sent)
        {
            warning = GetWarning(out _) ?? (sent ? null : Lang.SystemNotificationSetting_SendFailed);
        }
        report(warning);
    }


    /// <summary>区分系统总开关、应用开关及通知服务不可用，避免首次使用时误报。</summary>
    /// <param name="firstUse">Windows 是否尚未为该通知身份创建设置项。</param>
    /// <returns>需要向用户显示的警告，没有发现问题时为空。</returns>
    private static string? GetWarning(out bool firstUse)
    {
        bool success = SystemNotificationService.TryGetSetting(out var setting);
        firstUse = success && setting is null;
        if (!success)
        {
            return Lang.SystemNotificationSetting_Unavailable;
        }
        return setting switch
        {
            null or NotificationSetting.Enabled => null,
            NotificationSetting.DisabledForApplication => Lang.DailyNoteNotify_SystemDisabled,
            NotificationSetting.DisabledForUser => Lang.SystemNotificationSetting_DisabledForUser,
            NotificationSetting.DisabledByGroupPolicy => Lang.SystemNotificationSetting_DisabledByPolicy,
            _ => Lang.SystemNotificationSetting_Unavailable,
        };
    }

}

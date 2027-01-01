using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Starward.Features.GameRecord.SignIn;
using Starward.Features.GameRecord.DailyNote.Notify;
using Starward.Features.CloudGame;
using Starward.Features.Gacha;
using Starward.Features.Gacha.ZZZGachaToolbox;
using Starward.Features.LanTransfer;
using Starward.Features.Overlay;
using Starward.Features.PerformanceOverlay;
using Starward.Features.RedeemCode;
using Starward.Features.ScreenRecord;
using Starward.Features.Screenshot;
using Starward.Features.Setting;
using Starward.Features.Startup;
using Starward.Features.Update;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Velopack;
using Windows.Foundation;
using Windows.Graphics;


namespace Starward.Features.ViewHost;

/// <summary>
/// 系统托盘窗口。除了托盘图标与右键菜单，它还是**常驻实例的宿主**：
/// 全局热键注册在本窗口上、<c>WM_HOTKEY</c> 由本窗口分发，快捷方式启动游戏的跨进程通知也由此接收。
/// <para>
/// 选它而不是主窗口，是因为它是常驻实例中唯一必然存在（<see cref="App.EnsureMainWindow"/> 与
/// <see cref="App.EnsureSystemTray"/> 两条路径都会创建）且永不销毁（<c>AppWindow.Closing</c> 恒取消）的窗口。
/// 挂在主窗口上会导致仅托盘驻留或快捷方式启动时热键完全缺席，见 issue #10。
/// </para>
/// </summary>
public sealed partial class SystemTrayWindow : WindowEx
{


    private readonly ILogger<SystemTrayWindow> _logger = AppConfig.GetLogger<SystemTrayWindow>();


    public SystemTrayWindow()
    {
        this.InitializeComponent();
        InitializeWindow();
        SetTrayIcon();
        WeakReferenceMessenger.Default.Register<LanguageChangedMessage>(this, (_, _) => this.Bindings.Update());
        // 常驻实例的对外通道与后台职责：先开 IPC 监听（快捷方式进程要靠它找到本实例），再拉起热键/手柄等
        ResidentInstanceMessenger.StartListening();
        ResidentHost.Start(WindowHandle, DispatcherQueue);
    }




    private unsafe void InitializeWindow()
    {
        bool acrylic = new SystemBackdropHelper(this, SystemBackdropProperty.AcrylicDefault with
        {
            TintColorLight = 0xFFE7E7E7,
            TintColorDark = 0xFF404040
        }).TrySetAcrylic(true);
        if (!acrylic)
        {
            Border_SolidBackground.Visibility = Visibility.Visible;
        }

        HideFromSwitchers();
        AppWindow.Closing += (s, e) => e.Cancel = true;
        this.Activated += SystemTrayWindow_Activated;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        var flag = User32.GetWindowLongPtr(WindowHandle, User32.WindowLongFlags.GWL_STYLE);
        flag &= ~(nint)User32.WindowStyles.WS_CAPTION;
        flag &= ~(nint)User32.WindowStyles.WS_BORDER;
        User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE, flag);
        // 上面的 IsAlwaysOnTop 实测没有落到窗口上（菜单弹出时 ex 里始终没有 WS_EX_TOPMOST），
        // 而 Win11 的托盘溢出面板是 topmost 窗口，普通窗口在 z 序上永远压不过它 —— 图标收在
        // 「隐藏的图标」里时右键，菜单会沉到面板下面。这里补一次真正的置顶，此后 Hide/Show 不会再丢。
        User32.SetWindowPos(WindowHandle,
                            HWND.HWND_TOPMOST,
                            0, 0, 0, 0,
                            User32.SetWindowPosFlags.SWP_NOMOVE
                            | User32.SetWindowPosFlags.SWP_NOSIZE
                            | User32.SetWindowPosFlags.SWP_NOACTIVATE);
        var corner = DwmApi.DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND;
        DwmApi.DwmSetWindowAttribute(WindowHandle, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, (nint)(&corner), sizeof(DwmApi.DWM_WINDOW_CORNER_PREFERENCE));

        Show();
        Hide();
    }



    private void SetTrayIcon()
    {
        try
        {
            nint hInstance = Kernel32.GetModuleHandle(null).DangerousGetHandle();
            nint hIcon = User32.LoadIcon(hInstance, "#32512").DangerousGetHandle();
            trayIcon.Icon = System.Drawing.Icon.FromHandle(hIcon);
        }
        catch { }
    }




    private void SystemTrayWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState is WindowActivationState.Deactivated)
        {
            Hide();
        }
    }



    [RelayCommand]
    public override void Show()
    {
        RefreshMenu();
        RootGrid.RequestedTheme = ShouldSystemUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        User32.GetCursorPos(out POINT point);
        PlaceMenu(point);
        base.Show();
        RaiseMenuEvents(true);
    }


    /// <summary>
    /// 刷新会变化的内容：各行的快捷键，以及录屏一行是开始还是停止。
    /// 改键、启用和录屏状态变化都不会通知托盘，所以每次弹出时重读。
    /// </summary>
    private void RefreshMenu()
    {
        Button_ShowMainWindow.HotkeyText = GetUsableHotkeyText(HotkeyManager.ShowMainWindow);
        Button_Screenshot.HotkeyText = GetUsableHotkeyText(HotkeyManager.ScreenshotCapture);
        Button_UpdateGachaLog.HotkeyText = GetUsableHotkeyText(HotkeyManager.UpdateGachaLog);
        Button_ScreenRecord.HotkeyText = GetUsableHotkeyText(HotkeyManager.ScreenRecord);
        Button_InstantReplay.HotkeyText = GetUsableHotkeyText(HotkeyManager.InstantReplay);

        bool recording = ScreenRecordService.IsRecording;
        Button_ScreenRecord.Glyph = recording ? "\uE71A" : "\uE714";
        Button_ScreenRecord.Text = recording ? Lang.ScreenRecord_StopRecording : Lang.ScreenRecord_GameRecording;
    }


    /// <summary>
    /// 取行尾显示的快捷键。
    /// </summary>
    /// <param name="hotkey">热键。</param>
    /// <returns>按键文本；已禁用、没有设置或被其他程序占用时按了没有用，返回 null。</returns>
    private static string? GetUsableHotkeyText(HotkeyManager.HotkeyInfo hotkey)
    {
        return HotkeyManager.IsEnabled(hotkey.Id) && hotkey.Key != 0 && hotkey.Error.Succeeded ? HotkeyManager.GetHotkeyText(hotkey.Id) : null;
    }


    /// <summary>
    /// 把菜单放到指定位置旁边，窗口大小与内容相同。
    /// </summary>
    /// <param name="point">弹出位置的屏幕坐标，一般是光标处。</param>
    private void PlaceMenu(POINT point)
    {
        double scale = GetScaleForPoint(point);
        RootGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        SIZE size = new()
        {
            Width = (int)Math.Ceiling(RootGrid.DesiredSize.Width * scale),
            Height = (int)Math.Ceiling(RootGrid.DesiredSize.Height * scale)
        };
        User32.CalculatePopupWindowPosition(point, size, User32.TrackPopupMenuFlags.TPM_RIGHTALIGN | User32.TrackPopupMenuFlags.TPM_BOTTOMALIGN | User32.TrackPopupMenuFlags.TPM_WORKAREA, null, out RECT rect);
        GameOverlayWindowHelper.MoveAndResize(AppWindow, new RectInt32(rect.Left, rect.Top, rect.Width, rect.Height));
    }


    /// <summary>
    /// 取指定位置所在屏幕的缩放。不用 <see cref="WindowEx.UIScale"/>：窗口隐藏时可能还停在另一块缩放不同的屏幕上。
    /// </summary>
    /// <param name="point">屏幕坐标。</param>
    /// <returns>缩放比例，100% 为 1；取不到时用本窗口的缩放。</returns>
    private double GetScaleForPoint(POINT point)
    {
        HMONITOR monitor = User32.MonitorFromPoint(point, User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
        return GetDpiForMonitor(monitor.DangerousGetHandle(), 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96d : UIScale;
    }


    [LibraryImport("Shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);



    [RelayCommand]
    public override void Hide()
    {
        RaiseMenuEvents(false);
        base.Hide();
    }


    private bool _menuEventsRaised;

    private const uint EVENT_SYSTEM_MENUSTART = 0x0004;
    private const uint EVENT_SYSTEM_MENUEND = 0x0005;
    private const uint EVENT_SYSTEM_MENUPOPUPSTART = 0x0006;
    private const uint EVENT_SYSTEM_MENUPOPUPEND = 0x0007;
    private const int OBJID_WINDOW = 0;
    private const int OBJID_CLIENT = -4;
    private const int CHILDID_SELF = 0;


    /// <summary>
    /// 按 <c>TrackPopupMenu</c> 弹出 #32768 菜单时的顺序广播「菜单开始 / 结束」事件：
    /// MENUSTART 落在登记托盘图标的窗口（H.NotifyIcon 的消息窗口）上，MENUPOPUPSTART 落在菜单窗口上，结束时反序。
    /// <para>
    /// 图标收在「隐藏的图标」溢出面板里时，explorer 靠这组事件判断图标的右键菜单还开着：收到开始事件后面板一直开着，
    /// 收到结束事件才恢复「鼠标离开就收起」。不发的话，鼠标一移进菜单约 0.5 s 面板就收起，菜单还在、面板先没了
    /// （实测与谁拿着前台无关）。自绘菜单本也应这样通知读屏等辅助技术。
    /// </para>
    /// </summary>
    /// <param name="start"><see langword="true"/> 广播开始事件，<see langword="false"/> 广播结束事件（仅当之前广播过开始）。</param>
    private void RaiseMenuEvents(bool start)
    {
        nint iconWindow = trayIcon?.TrayIcon?.WindowHandle ?? 0;
        // 托盘图标尚未创建时（如构造时 Show()/Hide() 闪一下那次）没有可落的窗口，不广播
        if (start == _menuEventsRaised || (start && iconWindow == 0))
        {
            return;
        }
        _menuEventsRaised = start;
        if (start)
        {
            NotifyWinEvent(EVENT_SYSTEM_MENUSTART, iconWindow, OBJID_WINDOW, CHILDID_SELF);
            NotifyWinEvent(EVENT_SYSTEM_MENUPOPUPSTART, WindowHandle, OBJID_CLIENT, CHILDID_SELF);
        }
        else
        {
            NotifyWinEvent(EVENT_SYSTEM_MENUPOPUPEND, WindowHandle, OBJID_CLIENT, CHILDID_SELF);
            NotifyWinEvent(EVENT_SYSTEM_MENUEND, iconWindow, OBJID_WINDOW, CHILDID_SELF);
        }
    }


    [LibraryImport("user32.dll", EntryPoint = "NotifyWinEvent")]
    private static partial void NotifyWinEvent(uint winEvent, nint hwnd, int idObject, int idChild);



    [RelayCommand]
    public void ShowMainWindow()
    {
        App.Current.EnsureMainWindow();
    }


    /// <summary>
    /// 手动检查更新：有新版本弹更新窗口（已开着就激活它），否则用托盘提示窗告知结果。
    /// 是否包含预览版由 <see cref="AppConfig.EnablePreviewRelease"/> 决定，见 <c>UpdateService.GetManager</c>，此处不用判断。
    /// </summary>
    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        // 先取菜单矩形：检查是异步的，结果回来时菜单多半已因失焦收起，届时再取位置就不准了
        RectInt32 anchor = GetMenuRect();
        try
        {
            UpdateService service = AppConfig.GetService<UpdateService>();
            UpdateInfo? release = await service.GetLatestVersionAsync();
            if (release is not null)
            {
                // 与关于页/首页自动检查可能复用同一次网络请求并同时走到这里，已有窗口就不再开第二个。
                // 不显式 Hide()：更新窗口抢到焦点后托盘会因失焦自动收起，先 Hide 反而可能让新窗口拿不到前台。
                if (!UpdateWindow.TryActivateExisting())
                {
                    new UpdateWindow { NewVersion = release }.Activate();
                }
            }
            else if (service.IsUpdaterAvailable)
            {
                Hide();
                UpdateTipWindow.Show(Lang.AboutSetting_UpdatedToTheLatestVersion, AppConfig.AppVersion, false, anchor);
            }
            else
            {
                // 非 Velopack 部署（开发态/裸发布目录），无法检查更新
                Hide();
                UpdateTipWindow.Show(Lang.UpdateService_CannotUpdateAutomatically, null, true, anchor);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check update from system tray");
            Hide();
            UpdateTipWindow.Show(UpdateService.GetDisplayErrorMessage(ex), null, true, anchor);
        }
    }


    /// <summary>
    /// 取托盘菜单窗口的屏幕矩形，供检查更新的结果提示窗贴着菜单原位弹出。
    /// </summary>
    /// <returns>菜单的屏幕矩形（物理像素）。</returns>
    private RectInt32 GetMenuRect()
    {
        User32.GetWindowRect(WindowHandle, out RECT rect);
        return new RectInt32(rect.X, rect.Y, rect.Width, rect.Height);
    }


    /// <summary>
    /// 截图。按快捷键时游戏多半就在眼前，从菜单点则未必，截不了要说明原因。
    /// </summary>
    [RelayCommand]
    private void CaptureScreenshot()
    {
        // 这几项都先收起菜单，焦点回到游戏后再执行：提示窗按游戏是否在前台决定位置
        Hide();
        if (!TryGetRunningGame(Lang.ScreenCaptureInfoWindow_ScreenshotFailed, out RunningGame? game))
        {
            return;
        }
        if (User32.IsIconic(game.WindowHandle))
        {
            ScreenRecordService.ShowState(game.WindowHandle, HotkeyInfoState.Error, Lang.ScreenCaptureInfoWindow_ScreenshotFailed, Lang.ScreenRecord_GameWindowIsMinimized);
            return;
        }
        ScreenCaptureService.Capture();
    }


    /// <summary>更新抽卡记录，没有游戏在运行时由服务提示。</summary>
    [RelayCommand]
    private void UpdateGachaLog()
    {
        Hide();
        GachaLogHotkeyService.Update();
    }


    /// <summary>开始或停止录屏，没有游戏在运行时由服务提示。</summary>
    [RelayCommand]
    private void ToggleScreenRecord()
    {
        Hide();
        ScreenRecordService.Toggle();
    }


    /// <summary>把即时回放缓冲的画面保存为录像，功能没有开启时由服务提示。</summary>
    [RelayCommand]
    private void SaveInstantReplay()
    {
        Hide();
        // 开启后没有游戏时服务只会说「后台还没有录到画面」，看不出原因
        if (HotkeyManager.IsEnabled(HotkeyManager.InstantReplay.Id) && !TryGetRunningGame(Lang.InstantReplay_InstantReplay, out _))
        {
            return;
        }
        InstantReplayService.Save();
    }


    /// <summary>
    /// 取最近在前台的游戏，没有游戏在运行时弹出提示。
    /// </summary>
    /// <param name="title">提示的标题。</param>
    /// <param name="game">正在运行的游戏。</param>
    /// <returns>有游戏在运行时返回 <see langword="true"/>。</returns>
    private static bool TryGetRunningGame(string title, [NotNullWhen(true)] out RunningGame? game)
    {
        game = RunningGameService.GetLatestActiveGame();
        if (game is null)
        {
            ScreenRecordService.ShowState(0, HotkeyInfoState.Error, title, Lang.GachaLogHotkey_NoRunningGame);
        }
        return game is not null;
    }


    [RelayCommand]
    private async Task ExitAsync()
    {
        if (await LanTransferWindow.ConfirmExitAsync())
        {
            App.Current.Exit();
        }
    }


    private void WindowEx_Closed(object sender, WindowEventArgs args)
    {
        ResidentInstanceMessenger.StopListening();
        trayIcon?.Dispose();
    }



    /// <summary>
    /// 全局热键分发。热键注册在本窗口上（见 <see cref="HotkeyManager.OwnerHandle"/>），
    /// 故 <c>WM_HOTKEY</c> 也投递到这里，而不是主窗口 —— 主窗口可能压根没创建。
    /// </summary>
    protected override unsafe IntPtr WindowSubclassProc(HWND hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == (uint)User32.WindowMessage.WM_HOTKEY)
        {
            if (wParam == 44444)
            {
                // 全局热键：打开游戏内覆盖层，失败则显示主窗口
                if (!RunningGameService.OpenOverlayWindow())
                {
                    App.Current.EnsureMainWindow();
                }
            }
            else if (wParam == 44445)
            {
                // 截图
                ScreenCaptureService.Capture();
            }
            else if (wParam == 44446)
            {
                // 更新抽卡记录：后台进行，结果显示在游戏画面上，不打开主窗口
                GachaLogHotkeyService.Update();
            }
            else if (wParam == 44447)
            {
                // 开始或停止录屏
                ScreenRecordService.Toggle();
            }
            else if (wParam == 44448)
            {
                // 保存刚才这段画面
                InstantReplayService.Save();
            }
            else if (wParam == 44449)
            {
                // 显示或隐藏性能监控面板
                PerformanceOverlayService.Toggle();
            }
        }
        else if (uMsg == (uint)User32.WindowMessage.WM_POWERBROADCAST)
        {
            // 广播给所有顶层窗口，无需 RegisterPowerSettingNotification。不吞消息。
            var power = (User32.PowerBroadcastType)(int)wParam;
            if (power is User32.PowerBroadcastType.PBT_APMRESUMESUSPEND
                or User32.PowerBroadcastType.PBT_APMRESUMEAUTOMATIC
                or User32.PowerBroadcastType.PBT_APMRESUMECRITICAL)
            {
                AppConfig.GetService<AutoSignInService>().NotifySystemResumed();
                AppConfig.GetService<AutoCloudGameFreeTimeService>().NotifySystemResumed();
                AppConfig.GetService<ZZZGachaMetadataAutoPublishService>().NotifySystemResumed();
                AppConfig.GetService<DailyNoteNotifyService>().NotifySystemResumed();
                AppConfig.GetService<RedeemCodeNotifyService>().NotifySystemResumed();
            }
            else if (power is User32.PowerBroadcastType.PBT_APMSUSPEND)
            {
                ScreenRecordService.OnSystemSuspending();
                InstantReplayService.OnSystemSuspending();
            }
        }
        return base.WindowSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
    }


}

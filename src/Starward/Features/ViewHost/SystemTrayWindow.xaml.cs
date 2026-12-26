using CommunityToolkit.Mvvm.ComponentModel;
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
[INotifyPropertyChanged]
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




    /// <summary>
    /// 窗口始终是展开「全局快捷键」后的大小，菜单以外的部分透明，见 <see cref="ToggleHotkeyGroup"/>。
    /// </summary>
    private readonly RoundedMaskBackdrop _menuBackdrop = new();


    private unsafe void InitializeWindow()
    {
        SystemBackdrop = _menuBackdrop;
        bool acrylic = new SystemBackdropHelper(this, SystemBackdropProperty.AcrylicDefault with
        {
            TintColorLight = 0xFFE7E7E7,
            TintColorDark = 0xFF404040
        }).TrySetAcrylic(true, _menuBackdrop.MaterialTarget);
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
            presenter.SetBorderAndTitleBar(false, false);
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
        // 系统的圆角、描边和阴影都按整个窗口画，收起时会在透明部分的外沿露出一圈，全部关掉，由 Border_Menu 自己画
        var corner = DwmApi.DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND;
        DwmApi.DwmSetWindowAttribute(WindowHandle, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, (nint)(&corner), sizeof(DwmApi.DWM_WINDOW_CORNER_PREFERENCE));
        uint borderColor = 0xFFFFFFFE; // DWMWA_COLOR_NONE
        DwmApi.DwmSetWindowAttribute(WindowHandle, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, (nint)(&borderColor), sizeof(uint));
        var ncRendering = DwmApi.DWMNCRENDERINGPOLICY.DWMNCRP_DISABLED;
        DwmApi.DwmSetWindowAttribute(WindowHandle, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_NCRENDERING_POLICY, (nint)(&ncRendering), sizeof(DwmApi.DWMNCRENDERINGPOLICY));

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
        // 设置页改键/删键不会通知托盘，每次弹出时兜底重读一遍
        RefreshHotkeyStates();
        RootGrid.RequestedTheme = ShouldSystemUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        User32.GetCursorPos(out POINT point);
        PlaceMenu(point);
        base.Show();
        RaiseMenuEvents(true);
    }


    /// <summary>「全局快捷键」分组当前是否展开。</summary>
    private bool _hotkeyGroupExpanded;

    /// <summary>窗口的屏幕矩形（物理像素），即展开后菜单的位置，弹出期间不变。</summary>
    private RECT _expandedMenuRect;

    /// <summary>收起时菜单的屏幕矩形（物理像素），在 <see cref="_expandedMenuRect"/> 之内。</summary>
    private RECT _collapsedMenuRect;

    /// <summary>菜单所在屏幕的缩放。</summary>
    private double _menuScale = 1;


    /// <summary>
    /// 以收起状态把菜单放到指定位置旁边，窗口按展开后的大小预留。
    /// </summary>
    /// <param name="point">弹出位置的屏幕坐标，一般是光标处。</param>
    private void PlaceMenu(POINT point)
    {
        _menuScale = GetScaleForPoint(point);
        // 每次弹出都从收起开始。宽度取展开时的：快捷键行比其他行宽，按收起时量的话，展开那一下菜单会突然变宽
        Size expanded = MeasureMenu(true);
        Size collapsed = MeasureMenu(false);
        SIZE collapsedSize = new()
        {
            Width = (int)Math.Ceiling(expanded.Width * _menuScale),
            Height = (int)Math.Ceiling(collapsed.Height * _menuScale)
        };
        User32.CalculatePopupWindowPosition(point, collapsedSize, User32.TrackPopupMenuFlags.TPM_RIGHTALIGN | User32.TrackPopupMenuFlags.TPM_BOTTOMALIGN | User32.TrackPopupMenuFlags.TPM_WORKAREA, null, out _collapsedMenuRect);

        // 展开时底边不动、向上长；上方放不下时（任务栏在屏幕顶部）顶边停在工作区上沿，改为向下长
        int height = (int)Math.Ceiling(expanded.Height * _menuScale);
        int workAreaTop = DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Nearest).WorkArea.Y;
        int top = Math.Max(_collapsedMenuRect.Bottom - height, Math.Min(workAreaTop, _collapsedMenuRect.Top));
        _expandedMenuRect = new RECT(_collapsedMenuRect.Left, top, _collapsedMenuRect.Right, top + height);

        SetHotkeyGroupExpanded(false);
        UpdateMenuBackdrop();
        ClipWindow(true);
        RectInt32 rect = new(_expandedMenuRect.Left, _expandedMenuRect.Top, _expandedMenuRect.Width, _expandedMenuRect.Height);
        GameOverlayWindowHelper.MoveAndResize(AppWindow, rect);
    }


    /// <summary>
    /// 展开或收起「全局快捷键」分组，菜单底边不动。
    /// <para>
    /// 窗口尺寸不随之变化。向上长时窗口顶边会移动，而内容按窗口左上角定位，两者不在同一帧生效，
    /// 整个菜单会先跳上去再落回来，看着就是闪一下（<c>DwmFlush</c>、<c>UpdateLayout()</c> 都消不掉）。
    /// 所以窗口一直是展开后的大小，切换时只改内容和背景的显示范围。
    /// </para>
    /// <para>
    /// 内容和背景分属两个合成器，也不保证同一帧生效，所以总是让背景盖住内容：展开时先扩背景，收起时后缩背景。
    /// 顺序反了会有一帧文字没有底色。
    /// </para>
    /// </summary>
    [RelayCommand]
    private void ToggleHotkeyGroup()
    {
        // 裁窗口会同步触发窗口消息，不能在点击事件里和布局改动一起做，推到本轮布局之后
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            // 排队期间菜单可能已因失焦收起，下次 Show() 会重新排
            if (!AppWindow.IsVisible)
            {
                return;
            }
            if (_hotkeyGroupExpanded)
            {
                SetHotkeyGroupExpanded(false);
                ShrinkToCollapsedMenuLater();
            }
            else
            {
                SetHotkeyGroupExpanded(true);
                UpdateMenuBackdrop();
                ClipWindow(false);
            }
        });
    }


    /// <summary>
    /// 切换快捷键列表的显示与标题行箭头，并把菜单放到窗口里对应的范围，不含背景。
    /// </summary>
    /// <param name="expanded">是否展开。</param>
    private void SetHotkeyGroupExpanded(bool expanded)
    {
        _hotkeyGroupExpanded = expanded;
        StackPanel_Hotkeys.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        FontIcon_HotkeyGroupChevron.Glyph = expanded ? "\uE70D" : "\uE70E";

        RECT menu = GetVisibleMenuRect();
        int top = menu.Top - _expandedMenuRect.Top;
        int bottom = _expandedMenuRect.Bottom - menu.Bottom;
        Thickness margin = new(0, top / _menuScale, 0, bottom / _menuScale);
        Border_Menu.Margin = margin;
        StackPanel_Menu.Margin = margin;
    }


    /// <summary>
    /// 取菜单当前看得见的范围。
    /// </summary>
    /// <returns>屏幕矩形（物理像素）。</returns>
    private RECT GetVisibleMenuRect() => _hotkeyGroupExpanded ? _expandedMenuRect : _collapsedMenuRect;


    /// <summary>
    /// 让亚克力背景只显示在菜单当前的范围内。
    /// </summary>
    private void UpdateMenuBackdrop()
    {
        RECT menu = GetVisibleMenuRect();
        _menuBackdrop.SetMask(new Size(_expandedMenuRect.Width, _expandedMenuRect.Height),
                              new Rect(0, menu.Top - _expandedMenuRect.Top, menu.Width, menu.Height),
                              Border_Menu.CornerRadius.TopLeft * _menuScale);
    }


    /// <summary>
    /// 把窗口裁到只剩收起时的菜单，或恢复完整。透明的部分看不见，但不裁掉会挡住下面窗口的点击。
    /// </summary>
    /// <param name="collapsed">true 只留收起时的菜单，false 恢复完整窗口。</param>
    private void ClipWindow(bool collapsed)
    {
        HRGN region = default;
        if (collapsed)
        {
            // 设置后归系统所有，不能再释放
            region = Gdi32.CreateRectRgn(0,
                                         _collapsedMenuRect.Top - _expandedMenuRect.Top,
                                         _collapsedMenuRect.Width,
                                         _collapsedMenuRect.Bottom - _expandedMenuRect.Top).ReleaseOwnership();
        }
        User32.SetWindowRgn(WindowHandle, region, false);
    }


    /// <summary>
    /// 等收起后的内容显示出来，再把背景和窗口缩到收起时的菜单。
    /// </summary>
    private void ShrinkToCollapsedMenuLater()
    {
        int frames = 0;
        void OnRendering(object? sender, object e)
        {
            if (++frames < 3)
            {
                return;
            }
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
            // 等待期间可能又展开了
            if (!_hotkeyGroupExpanded)
            {
                UpdateMenuBackdrop();
                ClipWindow(true);
            }
        }
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnRendering;
    }


    /// <summary>
    /// 量菜单在指定状态下的尺寸。会改动内容的显示状态，量完要用 <see cref="SetHotkeyGroupExpanded"/> 归位。
    /// </summary>
    /// <param name="expanded">是否按展开状态量。</param>
    /// <returns>内容需要的尺寸（逻辑像素）。</returns>
    private Size MeasureMenu(bool expanded)
    {
        StackPanel_Hotkeys.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Border_Menu.Margin = default;
        StackPanel_Menu.Margin = default;
        RootGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return RootGrid.DesiredSize;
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
    /// 取托盘菜单当前看得见的屏幕矩形，供检查更新的结果提示窗贴着菜单原位弹出。
    /// </summary>
    /// <returns>菜单的屏幕矩形（物理像素）。</returns>
    private RectInt32 GetMenuRect()
    {
        RECT rect = GetVisibleMenuRect();
        return new RectInt32(rect.X, rect.Y, rect.Width, rect.Height);
    }


    /// <summary>
    /// 「显示主窗口」热键当前是否启用。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool ShowMainWindowHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.ShowMainWindow.Id);


    /// <summary>
    /// 「游戏截图」热键当前是否启用。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool ScreenshotHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.ScreenshotCapture.Id);


    /// <summary>
    /// 「更新抽卡记录」热键当前是否启用。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool UpdateGachaLogHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.UpdateGachaLog.Id);


    /// <summary>
    /// 「游戏录屏」热键当前是否启用。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool ScreenRecordHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.ScreenRecord.Id);


    /// <summary>
    /// 「即时回放」是否开启。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool InstantReplayHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.InstantReplay.Id);


    /// <summary>
    /// 「性能监控」是否开启。托盘菜单里以绿/红状态灯显示。
    /// </summary>
    public bool PerformanceOverlayHotkeyEnabled { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.IsEnabled(HotkeyManager.PerformanceOverlay.Id);


    /// <summary>「显示主窗口」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string ShowMainWindowHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.ShowMainWindow.Id);


    /// <summary>「游戏截图」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string ScreenshotHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.ScreenshotCapture.Id);


    /// <summary>「更新抽卡记录」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string UpdateGachaLogHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.UpdateGachaLog.Id);


    /// <summary>「游戏录屏」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string ScreenRecordHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.ScreenRecord.Id);


    /// <summary>「即时回放」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string InstantReplayHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.InstantReplay.Id);


    /// <summary>「性能监控」当前按键的可读文本，显示在行尾键帽里。</summary>
    public string PerformanceOverlayHotkeyText { get; private set => SetProperty(ref field, value); }
        = HotkeyManager.GetHotkeyText(HotkeyManager.PerformanceOverlay.Id);


    /// <summary>
    /// 供 x:Bind 函数绑定用的 bool→Visibility 映射。
    /// 不用 <c>BoolToVisibilityConverter</c>：Window 根上的 x:Bind 取不到 StaticResource 转换器。
    /// 也不能声明成 <c>static</c> —— x:Bind 生成的代码用实例引用调用它（CS0176）。
    /// </summary>
    private Visibility ToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;


    /// <inheritdoc cref="ToVisibility"/>
    private Visibility ToVisibilityReversed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;


    /// <summary>关闭状态下把键帽淡化，与状态灯一起表达「这个键当前不生效」。</summary>
    private double ToOpacity(bool enabled) => enabled ? 1 : 0.4;


    /// <summary>检查更新期间把静态图标淡出、转圈淡入。用 Opacity 而非 Visibility，两者始终占位，托盘窗口尺寸才不会变。</summary>
    private double ToOpacityHiddenWhen(bool value) => value ? 0 : 1;


    /// <inheritdoc cref="ToOpacityHiddenWhen"/>
    private double ToOpacityVisibleWhen(bool value) => value ? 1 : 0;


    /// <summary>
    /// 从 <see cref="HotkeyManager"/> 重新读取各热键的启用状态与按键文本。
    /// 每次弹出菜单时调用：用户可能刚在设置页改过键，托盘收不到通知，靠这里兜底刷新。
    /// </summary>
    private void RefreshHotkeyStates()
    {
        ShowMainWindowHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.ShowMainWindow.Id);
        ScreenshotHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.ScreenshotCapture.Id);
        ShowMainWindowHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.ShowMainWindow.Id);
        ScreenshotHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.ScreenshotCapture.Id);
        UpdateGachaLogHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.UpdateGachaLog.Id);
        UpdateGachaLogHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.UpdateGachaLog.Id);
        ScreenRecordHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.ScreenRecord.Id);
        ScreenRecordHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.ScreenRecord.Id);
        InstantReplayHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.InstantReplay.Id);
        InstantReplayHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.InstantReplay.Id);
        PerformanceOverlayHotkeyEnabled = HotkeyManager.IsEnabled(HotkeyManager.PerformanceOverlay.Id);
        PerformanceOverlayHotkeyText = HotkeyManager.GetHotkeyText(HotkeyManager.PerformanceOverlay.Id);
    }


    /// <summary>
    /// 切换「显示主窗口」热键：立即注册/注销并持久化，无需重启。
    /// </summary>
    [RelayCommand]
    private void ToggleShowMainWindowHotkey()
    {
        int id = HotkeyManager.ShowMainWindow.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
    }


    /// <summary>
    /// 切换「游戏截图」热键：立即注册/注销并持久化，无需重启。
    /// </summary>
    [RelayCommand]
    private void ToggleScreenshotHotkey()
    {
        int id = HotkeyManager.ScreenshotCapture.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
    }


    /// <summary>
    /// 切换「更新抽卡记录」热键：立即注册/注销并持久化，无需重启。
    /// </summary>
    [RelayCommand]
    private void ToggleUpdateGachaLogHotkey()
    {
        int id = HotkeyManager.UpdateGachaLog.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
    }


    /// <summary>
    /// 切换「游戏录屏」热键：立即注册/注销并持久化，无需重启。
    /// </summary>
    [RelayCommand]
    private void ToggleScreenRecordHotkey()
    {
        int id = HotkeyManager.ScreenRecord.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
    }


    /// <summary>
    /// 切换「即时回放」：注册/注销热键并持久化，游戏正在运行时立即开始或停止后台录制。
    /// </summary>
    [RelayCommand]
    private void ToggleInstantReplayHotkey()
    {
        int id = HotkeyManager.InstantReplay.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
    }


    /// <summary>
    /// 切换「性能监控」：注册/注销热键并持久化，游戏正在运行时面板立即出现或消失。
    /// </summary>
    [RelayCommand]
    private void TogglePerformanceOverlayHotkey()
    {
        int id = HotkeyManager.PerformanceOverlay.Id;
        HotkeyManager.SetEnabled(id, !HotkeyManager.IsEnabled(id));
        RefreshHotkeyStates();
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

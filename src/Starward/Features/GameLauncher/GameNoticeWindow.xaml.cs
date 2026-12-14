using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Starward.Core;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Timers;
using Vanara.PInvoke;
using Windows.Graphics;
using Windows.System;


namespace Starward.Features.GameLauncher;

public sealed partial class GameNoticeWindow : WindowEx
{


    private Timer timer;


    private readonly ILogger<GameNoticeWindow> _logger = AppConfig.GetLogger<GameNoticeWindow>();


    private readonly GameNoticeService _gameNoticeService = AppConfig.GetService<GameNoticeService>();


    public GameBiz CurrentGameBiz { get; set; }


    public long CurrentUid { get; set; }


    public nint ParentWindowHandle { get; set; }



    private bool _webviewClosed;


    public GameNoticeWindow()
    {
        this.InitializeComponent();
        SystemBackdrop = new TransparentBackdrop();
        InitializeWindow();
        Closed += GameNoticeWindow_Closed;
    }


    private void GameNoticeWindow_Closed(object sender, WindowEventArgs args)
    {
        _webviewClosed = true;
        try
        {
            timer?.Stop();
            timer?.Dispose();
        }
        catch { }
        WebView2Helper.Close(webview);
        WeakReferenceMessenger.Default.Send(new GameNoticeWindowClosedMessage());
    }




    private void InitializeWindow()
    {
        try
        {
            Title = "Moonward";
            AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            AppWindow.TitleBar.IconShowOptions = IconShowOptions.ShowIconAndSystemMenu;
            AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            // 窗口没有标题栏（SetBorderAndTitleBar），非客户区拖动区不起作用；拖动由顶部的 XAML 拖动条处理
            AppWindow.TitleBar.SetDragRectangles([new RectInt32(0, 0, 0, 0)]);
            AdaptTitleBarButtonColorToActuallTheme();
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsMaximizable = false;
                presenter.IsResizable = false;
                presenter.SetBorderAndTitleBar(false, false);
            }
            User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE, User32.GetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE) & ~(nint)User32.WindowStyles.WS_DLGFRAME);
        }
        catch { }
    }





    public new void Activate()
    {
        try
        {
            if (!AlignToParentWindow())
            {
                Close();
                return;
            }
            User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_HWNDPARENT, ParentWindowHandle);
        }
        catch { }
        base.Activate();
    }



    /// <summary>
    /// 按主窗口当前的位置和大小摆放公告窗口：顶边对齐，左右和底边各让出 8 DIP 的边框。
    /// </summary>
    /// <returns>主窗口已不存在时返回 <see langword="false"/>。</returns>
    private bool AlignToParentWindow()
    {
        AppWindow? appWindow = AppWindow.GetFromWindowId(new WindowId((ulong)ParentWindowHandle));
        if (appWindow is null)
        {
            return false;
        }
        var pos = appWindow.Position;
        var size = appWindow.Size;
        // 按主窗口所在屏幕的缩放算边框：公告窗口刚创建时可能还停在另一块屏上
        int edge = (int)(8 * User32.GetDpiForWindow(ParentWindowHandle) / 96d);
        var rect = new RectInt32(pos.X + edge, pos.Y, size.Width - 2 * edge, size.Height - edge);
        AppWindow.MoveAndResize(rect);
        // 挪到缩放不同的屏幕时，系统按新 DPI 把窗口等比放大（WM_DPICHANGED），会伸出主窗口；再设一次才是要的大小
        AppWindow.MoveAndResize(rect);
        return true;
    }



    /// <summary>
    /// 是否正在拖动顶部拖动条。
    /// </summary>
    private bool _isDragging;

    /// <summary>
    /// 开始拖动时指针的屏幕坐标（物理像素）。
    /// </summary>
    private PointInt32 _dragStartPointer;

    /// <summary>
    /// 开始拖动时公告窗口、主窗口的左上角。
    /// </summary>
    private PointInt32 _dragStartNotice, _dragStartParent;

    /// <summary>
    /// 按最近一次指针位置算出的公告窗口、主窗口目标位置，由 <see cref="ApplyDragMove"/> 取用。
    /// </summary>
    private PointInt32 _dragTargetNotice, _dragTargetParent;

    /// <summary>
    /// 是否已排队一次 <see cref="ApplyDragMove"/>，指针移动得快时合并成一次。
    /// </summary>
    private bool _isDragMoveQueued;



    /// <summary>
    /// 在顶部拖动条上按下时开始拖动：记下指针和两个窗口的起始位置，并捕获指针。
    /// </summary>
    /// <remarks>
    /// 不用 <c>WM_SYSCOMMAND</c> 的 <c>SC_MOVE</c> 交给系统移动循环：实测循环收不到指针的移动和松开，
    /// 松手后仍挂在移动状态、窗口跟着光标走。公告窗口没有标题栏，非客户区拖动区也不起作用。
    /// </remarks>
    private void Border_TitleBarDragArea_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var element = (UIElement)sender;
        if (!e.GetCurrentPoint(element).Properties.IsLeftButtonPressed
            || !User32.GetWindowRect(WindowHandle, out RECT notice)
            || !User32.GetWindowRect(ParentWindowHandle, out RECT parent)
            || !element.CapturePointer(e.Pointer))
        {
            return;
        }
        _isDragging = true;
        _dragStartPointer = GetPointerScreenPosition(e, notice);
        _dragStartNotice = new PointInt32(notice.left, notice.top);
        _dragStartParent = new PointInt32(parent.left, parent.top);
        e.Handled = true;
    }



    /// <summary>
    /// 拖动中按指针位移算出两个窗口的目标位置，排队移动。
    /// </summary>
    private void Border_TitleBarDragArea_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || !User32.GetWindowRect(WindowHandle, out RECT notice))
        {
            return;
        }
        PointInt32 pointer = GetPointerScreenPosition(e, notice);
        int dx = pointer.X - _dragStartPointer.X;
        int dy = pointer.Y - _dragStartPointer.Y;
        _dragTargetNotice = new PointInt32(_dragStartNotice.X + dx, _dragStartNotice.Y + dy);
        _dragTargetParent = new PointInt32(_dragStartParent.X + dx, _dragStartParent.Y + dy);
        e.Handled = true;
        // 推到这次指针事件处理完之后再移动窗口：拖到缩放不同的屏幕时，移动窗口会同步触发 DPI 变化和重新布局
        if (!_isDragMoveQueued)
        {
            _isDragMoveQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, ApplyDragMove);
        }
    }



    /// <summary>
    /// 松开时释放捕获，收尾在 <see cref="Border_TitleBarDragArea_PointerCaptureLost"/> 里做。
    /// </summary>
    private void Border_TitleBarDragArea_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isDragging)
        {
            ((UIElement)sender).ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        }
    }



    /// <summary>
    /// 拖动结束（松开或捕获被系统收回）：按主窗口重新对齐公告窗口。
    /// </summary>
    private void Border_TitleBarDragArea_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }
        _isDragging = false;
        // 拖过缩放不同的屏幕后，两个窗口各自按新 DPI 缩放过，边框宽度和相对位置可能对不上
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (!_webviewClosed)
                {
                    AlignToParentWindow();
                }
            }
            catch { }
        });
    }



    /// <summary>
    /// 指针在屏幕上的位置（物理像素），只用来算位移。
    /// </summary>
    /// <param name="e">指针事件。</param>
    /// <param name="windowRect">公告窗口当前的窗口矩形。</param>
    /// <returns>屏幕坐标。</returns>
    private PointInt32 GetPointerScreenPosition(PointerRoutedEventArgs e, RECT windowRect)
    {
        // 鼠标直接取光标位置：拖到缩放不同的屏幕的那一刻，窗口已经换屏而 XamlRoot 的缩放还没更新，按缩放换算会跳一帧
        if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse && User32.GetCursorPos(out POINT cursor))
        {
            return new PointInt32(cursor.X, cursor.Y);
        }
        // 触摸、笔：按窗口位置换算。公告窗口没有边框，客户区左上角就是窗口左上角
        var position = e.GetCurrentPoint(null).Position;
        double scale = Content.XamlRoot.RasterizationScale;
        return new PointInt32(windowRect.left + (int)Math.Round(position.X * scale), windowRect.top + (int)Math.Round(position.Y * scale));
    }



    /// <summary>
    /// 把主窗口和公告窗口移到拖动目标位置。两个窗口在同一次 DeferWindowPos 里移动，不会一前一后错开。
    /// </summary>
    private void ApplyDragMove()
    {
        _isDragMoveQueued = false;
        if (_webviewClosed)
        {
            return;
        }
        try
        {
            const User32.SetWindowPosFlags flags = User32.SetWindowPosFlags.SWP_NOSIZE
                                                   | User32.SetWindowPosFlags.SWP_NOZORDER
                                                   | User32.SetWindowPosFlags.SWP_NOOWNERZORDER
                                                   | User32.SetWindowPosFlags.SWP_NOACTIVATE;
            HDWP hdwp = User32.BeginDeferWindowPos(2);
            hdwp = User32.DeferWindowPos(hdwp, ParentWindowHandle, HWND.NULL, _dragTargetParent.X, _dragTargetParent.Y, 0, 0, flags);
            hdwp = User32.DeferWindowPos(hdwp, WindowHandle, HWND.NULL, _dragTargetNotice.X, _dragTargetNotice.Y, 0, 0, flags);
            User32.EndDeferWindowPos(hdwp);
        }
        catch { }
    }






    protected override nint InputSiteSubclassProc(HWND hWnd, uint uMsg, nint wParam, nint lParam, nuint uIdSubclass, nint dwRefData)
    {
        if (uMsg == (uint)User32.WindowMessage.WM_KEYDOWN)
        {

            var key = (VirtualKey)wParam;
            if (key == VirtualKey.Escape)
            {
                Close();
                return 0;
            }
        }
        return base.InputSiteSubclassProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData);
    }



    private async void Grid_Loaded(object sender, RoutedEventArgs e)
    {
        if (ParentWindowHandle is 0)
        {
            Close();
            return;
        }
        timer = new Timer(10000);
        timer.AutoReset = false;
        timer.Elapsed += (_, _) => DispatcherQueue.TryEnqueue(Close);
        timer.Start();
        await InitializeWebViewAsync();
    }



    private async Task InitializeWebViewAsync()
    {
        try
        {
            string lang = CultureInfo.CurrentUICulture.Name;
            string url = _gameNoticeService.GetGameNoticeUrl(CurrentGameBiz);
            try
            {
                await webview.EnsureCoreWebView2Async();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Initialize WebView2 failed.");
                Close();
                return;
            }
            if (WebView2Helper.CloseIfRequested(webview, _webviewClosed)) return;
            webview.CoreWebView2.ProcessFailed += (_, _) => Close();
            webview.CoreWebView2.NavigationCompleted += (_, e) => { if (!e.IsSuccess) Close(); };
            webview.CoreWebView2.DOMContentLoaded += CoreWebView2_DOMContentLoaded;
            webview.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            webview.Source = new Uri(url);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize game notices");
            Close();
        }
    }



    private async void CoreWebView2_DOMContentLoaded(CoreWebView2 sender, CoreWebView2DOMContentLoadedEventArgs args)
    {
        try
        {
            await webview.EnsureCoreWebView2Async();
            if (WebView2Helper.CloseIfRequested(webview, _webviewClosed)) return;
            string script = $$"""
                document.onkeydown = (e) => {if(e.key === "Escape") chrome.webview.postMessage({ "action": "close" });}
                miHoYoGameJSSDK.closeWebview = () => chrome.webview.postMessage({ "action": "close" });
                miHoYoGameJSSDK.openInBrowser = (url) => chrome.webview.postMessage({ "action": "url", "param": url });
                miHoYoGameJSSDK.openInWebview = (url) => chrome.webview.postMessage({ "action": "url", "param": url });
                
                function RemoveBg() {
                    let root = document.getElementById("root");
                    if (root === null) {
                        window.setTimeout(RemoveBg, 100);
                    } else {
                        root.style.background = "transparent";
                        let home = document.getElementsByClassName("home");
                        let mask = document.getElementsByClassName("home__mask");
                        if (mask.length > 0) {
                            mask[0].remove();
                        } else if (home.length > 0) {
                            home[0].style.background = "transparent";
                        } else {
                            window.setTimeout(RemoveBg, 100);
                        }
                    }
                }

                function modifyAllFontFaces() {
                    for (let sheet of document.styleSheets) {
                        try {
                            for (let i = sheet.cssRules.length - 1; i >= 0; i--) {
                                const rule = sheet.cssRules[i];
                                if (rule instanceof CSSFontFaceRule) {
                                    if (rule.style.fontFamily.includes("bh3")) {
                                        let src = rule.style.getPropertyValue("src").replace("http://127.0.0.1:1221/font", "https://webstatic.mihoyo.com/bh3/upload/announcement/font");
                                        rule.style.setProperty("src", src);
                                    } else if (rule.style.fontFamily.includes("ys")) {
                                        let src = rule.style.getPropertyValue("src").replace("http://127.0.0.1:1221/font", "https://sdk.mihoyo.com/hk4e/fonts");
                                        rule.style.setProperty("src", src);
                                    } else if (rule.style.fontFamily.includes("rpg")) {
                                        let src = rule.style.getPropertyValue("src").replace("http://127.0.0.1:1221/font", "https://sdk.mihoyo.com/hkrpg/fonts");
                                        rule.style.setProperty("src", src);
                                    }
                                }
                            }
                        } catch (e) { }
                    }
                }

                RemoveBg();
                modifyAllFontFaces();
                """;
            await webview.CoreWebView2.ExecuteScriptAsync(script);
            webview.Visibility = Visibility.Visible;
            timer.Stop();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add js sdk");
            Close();
        }
    }



    private async void CoreWebView2_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var node = JsonNode.Parse(args.WebMessageAsJson);
            string? action = node?["action"]?.ToString();
            string? param = node?["param"]?.ToString();
            if (action is "close")
            {
                Close();
            }
            if (action is "url")
            {
                if (Uri.TryCreate(param, UriKind.RelativeOrAbsolute, out var uri))
                {
                    await Launcher.LaunchUriAsync(uri);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "web message received");
            Close();
        }
    }



    private new void Close()
    {
        AppWindow?.Hide();
        base.Close();
    }



}

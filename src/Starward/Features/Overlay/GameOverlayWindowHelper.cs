using Microsoft.UI.Windowing;
using Starward.Frameworks;
using System.Runtime.InteropServices;
using Vanara.PInvoke;
using Windows.Graphics;

namespace Starward.Features.Overlay;

/// <summary>
/// 贴在游戏画面上、鼠标可以穿过的小窗口（录制中标识、性能监控面板）共用的窗口设置与定位。
/// </summary>
internal static partial class GameOverlayWindowHelper
{

    /// <summary>
    /// 去掉边框和标题栏，设为置顶、不抢焦点、鼠标可穿透。在窗口构造时调用一次。
    /// </summary>
    /// <param name="window">要设置的窗口。</param>
    public static void Initialize(WindowEx window)
    {
        AppWindow appWindow = window.AppWindow;
        appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        appWindow.IsShownInSwitchers = false;
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
        }
        User32.WindowStyles style = (User32.WindowStyles)User32.GetWindowLong(window.WindowHandle, User32.WindowLongFlags.GWL_STYLE);
        style &= ~User32.WindowStyles.WS_DLGFRAME;
        User32.SetWindowLong(window.WindowHandle, User32.WindowLongFlags.GWL_STYLE, (nint)style);
        // LAYERED + TRANSPARENT 才能让鼠标穿到别的进程的窗口上，只有 TRANSPARENT 不行
        User32.WindowStylesEx styleEx = (User32.WindowStylesEx)User32.GetWindowLong(window.WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE);
        styleEx |= User32.WindowStylesEx.WS_EX_TOPMOST | User32.WindowStylesEx.WS_EX_LAYERED | User32.WindowStylesEx.WS_EX_TRANSPARENT | User32.WindowStylesEx.WS_EX_NOACTIVATE;
        User32.SetWindowLong(window.WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE, (nint)styleEx);
    }


    /// <summary>
    /// 取游戏画面（窗口客户区）在屏幕上的位置和所在屏幕的缩放比例。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    /// <param name="client">游戏画面的位置，物理像素。</param>
    /// <param name="scale">所在屏幕的缩放比例，100% 为 1。</param>
    /// <returns>取不到游戏画面的位置时为 false。</returns>
    public static bool TryGetClientArea(nint gameWindow, out RectInt32 client, out double scale)
    {
        client = default;
        scale = 1;
        POINT topLeft = default;
        if (!User32.GetClientRect(gameWindow, out RECT rect) || !User32.ClientToScreen(gameWindow, ref topLeft))
        {
            return false;
        }
        client = new RectInt32(topLeft.x, topLeft.y, rect.Width, rect.Height);
        // 按屏幕 DPI 而不是游戏窗口 DPI 算尺寸：不感知 DPI 的游戏窗口报 96，按它算会比内容小一圈
        HMONITOR monitor = User32.MonitorFromWindow(gameWindow, User32.MonitorFlags.MONITOR_DEFAULTTOPRIMARY);
        if (GetDpiForMonitor(monitor.DangerousGetHandle(), 0, out uint dpi, out _) == 0 && dpi > 0)
        {
            scale = dpi / 96.0;
        }
        return true;
    }


    /// <summary>
    /// 移动窗口并改变大小。
    /// </summary>
    /// <param name="appWindow">要移动的窗口。</param>
    /// <param name="rect">目标位置，物理像素。</param>
    public static void MoveAndResize(AppWindow appWindow, RectInt32 rect)
    {
        appWindow.MoveAndResize(rect);
        // 挪到缩放不同的屏幕时，系统按新 DPI 把窗口等比放大，再设一次才是要的大小
        appWindow.MoveAndResize(rect);
    }


    /// <summary>
    /// 把窗口放到紧贴游戏窗口上面的位置：能看到游戏的地方就能看到它，挡住游戏的窗口也会挡住它。
    /// 游戏不在前台时用，置顶的话会挡住别的窗口。
    /// </summary>
    /// <param name="window">要设置的窗口。</param>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    public static void PlaceAbove(nint window, nint gameWindow)
    {
        HWND previous = User32.GetWindow(gameWindow, User32.GetWindowCmd.GW_HWNDPREV);
        if (previous != window)
        {
            SetZOrder(window, previous.IsNull ? HWND.HWND_TOPMOST : previous);
        }
    }


    /// <summary>重新置顶，用在 <see cref="PlaceAbove"/> 之后。</summary>
    /// <param name="window">要设置的窗口。</param>
    public static void PlaceTopmost(nint window) => SetZOrder(window, HWND.HWND_TOPMOST);


    private static void SetZOrder(nint window, HWND insertAfter)
    {
        const User32.SetWindowPosFlags flags = User32.SetWindowPosFlags.SWP_NOMOVE
                                               | User32.SetWindowPosFlags.SWP_NOSIZE
                                               | User32.SetWindowPosFlags.SWP_NOOWNERZORDER
                                               | User32.SetWindowPosFlags.SWP_NOACTIVATE;
        User32.SetWindowPos(window, insertAfter, 0, 0, 0, 0, flags);
    }


    [LibraryImport("Shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

}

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

    /// <summary><see cref="PlaceAbove"/> 最多往上找多少个窗口。找的过程中窗口次序可能改变，免得来回绕圈。</summary>
    private const int MaxWindowCount = 1000;


    /// <summary>
    /// 去掉边框和标题栏，设为置顶、不抢焦点、鼠标可穿透。在窗口构造时调用一次。
    /// </summary>
    /// <param name="window">要设置的窗口。</param>
    public static void Initialize(WindowEx window)
    {
        AppWindow appWindow = window.AppWindow;
        appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        window.HideFromSwitchers();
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
    /// 只移动窗口，不改变大小。
    /// </summary>
    /// <param name="window">要移动的窗口。</param>
    /// <param name="rect">目标位置，物理像素；宽高须是窗口现在的大小。</param>
    /// <returns>目标位置的缩放与窗口现在的不同时不移动，返回 false：移过去系统会改变窗口的大小。</returns>
    public static bool TryMove(nint window, RectInt32 rect)
    {
        HMONITOR monitor = User32.MonitorFromRect(new RECT(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height), User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
        if (GetDpiForMonitor(monitor.DangerousGetHandle(), 0, out uint dpi, out _) != 0 || dpi != User32.GetDpiForWindow(window))
        {
            return false;
        }
        const User32.SetWindowPosFlags flags = User32.SetWindowPosFlags.SWP_NOSIZE
                                               | User32.SetWindowPosFlags.SWP_NOZORDER
                                               | User32.SetWindowPosFlags.SWP_NOOWNERZORDER
                                               | User32.SetWindowPosFlags.SWP_NOACTIVATE;
        return User32.SetWindowPos(window, HWND.NULL, rect.X, rect.Y, 0, 0, flags);
    }


    /// <summary>
    /// 游戏上面有没有别的窗口挡住指定的区域。游戏自己的窗口和鼠标能穿过的窗口不算。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    /// <param name="rect">要检查的区域，物理像素。</param>
    public static bool IsCovered(nint gameWindow, RectInt32 rect)
    {
        User32.GetWindowThreadProcessId(gameWindow, out uint gamePid);
        HWND above = gameWindow;
        for (int i = 0; i < MaxWindowCount; i++)
        {
            above = User32.GetWindow(above, User32.GetWindowCmd.GW_HWNDPREV);
            if (above.IsNull)
            {
                return false;
            }
            if (IsCovering(above, rect))
            {
                User32.GetWindowThreadProcessId(above, out uint pid);
                if (pid != gamePid)
                {
                    return true;
                }
            }
        }
        return true;
    }


    /// <summary>
    /// 把窗口放到紧贴游戏窗口上面的位置：能看到游戏的地方就能看到它，挡住游戏的窗口也会挡住它。
    /// 游戏不在前台、而且 <see cref="IsCovered"/> 时用，置顶的话会挡住别的窗口。
    /// </summary>
    /// <remarks>
    /// 本软件没有管理员权限时，系统不允许把窗口放到管理员权限的窗口后面（拒绝访问）。
    /// 游戏一般以管理员权限运行，紧挨在它上面的又是它自己的隐藏窗口（输入法），所以要继续往上找能放的位置。
    /// </remarks>
    /// <param name="window">要设置的窗口。</param>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    /// <param name="rect"><paramref name="window"/> 在屏幕上的位置，物理像素。</param>
    /// <returns>只能放到某个管理员权限的窗口上面、会挡住它时为 false，这时应该隐藏。</returns>
    public static bool PlaceAbove(nint window, nint gameWindow, RectInt32 rect)
    {
        User32.GetWindowThreadProcessId(gameWindow, out uint gamePid);
        HWND above = gameWindow;
        for (int i = 0; i < MaxWindowCount; i++)
        {
            above = User32.GetWindow(above, User32.GetWindowCmd.GW_HWNDPREV);
            if (above.IsNull)
            {
                PlaceTopmost(window);
                return true;
            }
            if (above == window || SetZOrder(window, above))
            {
                return true;
            }
            User32.GetWindowThreadProcessId(above, out uint pid);
            if (pid != gamePid && IsCovering(above, rect))
            {
                return false;
            }
        }
        return true;
    }


    /// <summary>窗口是否看得见，而且与指定的区域重叠。</summary>
    private static bool IsCovering(HWND window, RectInt32 rect)
    {
        // 鼠标能穿过的是其他软件叠加在画面上的窗口，盖住整个屏幕但基本是透明的，放在它上面也没关系
        const User32.WindowStylesEx overlay = User32.WindowStylesEx.WS_EX_LAYERED | User32.WindowStylesEx.WS_EX_TRANSPARENT;
        return User32.IsWindowVisible(window) && !User32.IsIconic(window) && !IsCloaked(window)
            && ((User32.WindowStylesEx)User32.GetWindowLong(window, User32.WindowLongFlags.GWL_EXSTYLE) & overlay) != overlay
            && TryGetVisibleArea(window, out RECT area)
            && area.left < rect.X + rect.Width && area.right > rect.X && area.top < rect.Y + rect.Height && area.bottom > rect.Y;
    }


    /// <summary>
    /// 取窗口看得见的范围，物理像素。
    /// 不能直接用窗口的位置：它包含四周看不见的边框，最大化时会伸出屏幕几个像素，落到旁边的屏幕上。
    /// </summary>
    private static bool TryGetVisibleArea(HWND window, out RECT area)
    {
        return DwmApi.DwmGetWindowAttribute(window, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, out area).Succeeded || User32.GetWindowRect(window, out area);
    }


    /// <summary>窗口是否在别的虚拟桌面上，此时它仍然算可见。</summary>
    /// <param name="window">窗口句柄。</param>
    public static bool IsCloaked(nint window) => IsCloaked((HWND)window);


    private static bool IsCloaked(HWND window)
    {
        return DwmApi.DwmGetWindowAttribute(window, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, out DwmApi.DWM_CLOAKED cloaked).Succeeded && cloaked != 0;
    }


    /// <summary>重新置顶，用在 <see cref="PlaceAbove"/> 之后。</summary>
    /// <param name="window">要设置的窗口。</param>
    public static void PlaceTopmost(nint window) => SetZOrder(window, HWND.HWND_TOPMOST);


    /// <returns>系统不允许放到 <paramref name="insertAfter"/> 后面时为 false。</returns>
    private static bool SetZOrder(nint window, HWND insertAfter)
    {
        const User32.SetWindowPosFlags flags = User32.SetWindowPosFlags.SWP_NOMOVE
                                               | User32.SetWindowPosFlags.SWP_NOSIZE
                                               | User32.SetWindowPosFlags.SWP_NOOWNERZORDER
                                               | User32.SetWindowPosFlags.SWP_NOACTIVATE;
        return User32.SetWindowPos(window, insertAfter, 0, 0, 0, 0, flags);
    }


    [LibraryImport("Shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

}

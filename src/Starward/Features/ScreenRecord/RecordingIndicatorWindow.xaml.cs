using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Runtime.InteropServices;
using Vanara.PInvoke;
using Windows.Graphics;


namespace Starward.Features.ScreenRecord;


/// <summary>
/// 录制中标识：贴着游戏画面顶部中间，显示已录制的时长，提醒用户还在录。
/// 鼠标可以穿过它点到游戏；录制的只有游戏窗口，它不会出现在录像里。
/// </summary>
public sealed partial class RecordingIndicatorWindow : WindowEx
{

    // 比内容宽，时长变长、出现麦克风图标时不用改窗口大小
    private const int WindowWidth = 140;

    private const int WindowHeight = 24;

    private const int TopMargin = 6;

    private readonly ILogger<RecordingIndicatorWindow> _logger = AppConfig.GetLogger<RecordingIndicatorWindow>();

    private RectInt32 _rect;

    private bool _isShown;


    public RecordingIndicatorWindow()
    {
        InitializeComponent();
        SystemBackdrop = new TransparentBackdrop();
        InitializeWindow();
    }


    private void InitializeWindow()
    {
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
        }
        User32.WindowStyles style = (User32.WindowStyles)User32.GetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE);
        style &= ~User32.WindowStyles.WS_DLGFRAME;
        User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE, (nint)style);
        // LAYERED + TRANSPARENT 才能让鼠标穿到别的进程的窗口上，只有 TRANSPARENT 不行
        User32.WindowStylesEx styleEx = (User32.WindowStylesEx)User32.GetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE);
        styleEx |= User32.WindowStylesEx.WS_EX_TOPMOST | User32.WindowStylesEx.WS_EX_LAYERED | User32.WindowStylesEx.WS_EX_TRANSPARENT | User32.WindowStylesEx.WS_EX_NOACTIVATE;
        User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE, (nint)styleEx);
    }


    /// <summary>
    /// 更新时长并跟随游戏窗口；游戏不在前台时隐藏，免得挡住别的软件。录制期间定时调用。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    /// <param name="time">已录制的时长。</param>
    /// <param name="microphone">是否正在录制麦克风。</param>
    internal void Update(nint gameWindow, string time, bool microphone)
    {
        try
        {
            if (User32.GetForegroundWindow() != gameWindow || User32.IsIconic(gameWindow) || GetTargetRect(gameWindow) is not RectInt32 rect)
            {
                HideIndicator();
                return;
            }
            TextBlock_Time.Text = time;
            FontIcon_Microphone.Visibility = microphone ? Visibility.Visible : Visibility.Collapsed;
            if (rect != _rect)
            {
                _rect = rect;
                AppWindow.MoveAndResize(rect);
                // 挪到缩放不同的屏幕时，系统按新 DPI 把窗口等比放大，再设一次才是要的大小
                AppWindow.MoveAndResize(rect);
            }
            if (!_isShown)
            {
                // 不激活：焦点要留在游戏里
                AppWindow.Show(false);
                _isShown = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update recording indicator.");
        }
    }


    /// <summary>隐藏标识，窗口留着下次复用。</summary>
    internal void HideIndicator()
    {
        if (_isShown)
        {
            AppWindow?.Hide();
            _isShown = false;
        }
    }


    [LibraryImport("Shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);


    /// <summary>计算标识在屏幕上的位置（物理像素）。</summary>
    /// <returns>取不到游戏画面的位置时为 null。</returns>
    private static RectInt32? GetTargetRect(nint gameWindow)
    {
        POINT topLeft = default;
        if (!User32.GetClientRect(gameWindow, out RECT client) || !User32.ClientToScreen(gameWindow, ref topLeft))
        {
            return null;
        }
        // 按屏幕 DPI 而不是游戏窗口 DPI 算尺寸：不感知 DPI 的游戏窗口报 96，按它算会比内容小一圈
        HMONITOR monitor = User32.MonitorFromWindow(gameWindow, User32.MonitorFlags.MONITOR_DEFAULTTOPRIMARY);
        uint dpi = GetDpiForMonitor(monitor.DangerousGetHandle(), 0, out uint dpiX, out _) == 0 && dpiX > 0 ? dpiX : 96;
        double scale = dpi / 96.0;
        int width = (int)(WindowWidth * scale);
        return new RectInt32(topLeft.x + (client.Width - width) / 2, topLeft.y + (int)(TopMargin * scale), width, (int)(WindowHeight * scale));
    }


}

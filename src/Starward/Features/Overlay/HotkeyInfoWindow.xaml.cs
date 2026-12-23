using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Graphics;


namespace Starward.Features.Overlay;


/// <summary>
/// 提示窗的状态：进行中不自动隐藏，其余显示一会儿后滑出。
/// </summary>
internal enum HotkeyInfoState
{
    Working,
    Recording,
    Success,
    Error,
}


/// <summary>
/// 快捷键操作的游戏内提示窗（更新抽卡记录、游戏录屏）：置顶、不抢焦点，从游戏画面右侧滑入，样式同截图提示。
/// </summary>
public sealed partial class HotkeyInfoWindow : WindowEx
{

    private const int WindowWidth = 340;

    private const int WindowHeight = 96;

    private readonly ILogger<HotkeyInfoWindow> _logger = AppConfig.GetLogger<HotkeyInfoWindow>();

    private CancellationTokenSource? _hideCancellationTokenSource;

    private bool _isShown;

    // 已开始滑出、还没隐藏：这时来了新状态要重新滑入，否则内容停在窗口外
    private bool _isSlidingOut;

    private Action? _openAction;


    public HotkeyInfoWindow()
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
            User32.WindowStyles style = (User32.WindowStyles)User32.GetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE);
            style &= ~User32.WindowStyles.WS_DLGFRAME;
            User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_STYLE, (nint)style);
            User32.WindowStylesEx styleEx = (User32.WindowStylesEx)User32.GetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE);
            styleEx |= User32.WindowStylesEx.WS_EX_TOPMOST;
            User32.SetWindowLong(WindowHandle, User32.WindowLongFlags.GWL_EXSTYLE, (nint)styleEx);
        }
    }



    /// <summary>
    /// 显示一种状态；窗口已在显示时只换内容，不重放滑入动画。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄，提示窗贴着它的画面右边缘；为 0 或游戏不在前台时改贴所在屏幕右边缘。</param>
    /// <param name="state">状态，决定图标与是否自动隐藏。</param>
    /// <param name="title">标题行。</param>
    /// <param name="message">说明文字，最多三行，可为空。</param>
    /// <param name="openAction">点「打开」时执行的操作，为空时不显示按钮。</param>
    internal void ShowState(nint gameWindow, HotkeyInfoState state, string title, string? message, Action? openAction = null)
    {
        try
        {
            ProgressRing_Working.Visibility = state is HotkeyInfoState.Working ? Visibility.Visible : Visibility.Collapsed;
            Grid_Recording.Visibility = state is HotkeyInfoState.Recording ? Visibility.Visible : Visibility.Collapsed;
            FontIcon_Success.Visibility = state is HotkeyInfoState.Success ? Visibility.Visible : Visibility.Collapsed;
            Image_Error.Visibility = state is HotkeyInfoState.Error ? Visibility.Visible : Visibility.Collapsed;
            TextBlock_Title.Text = title;
            TextBlock_Message.Text = message ?? "";
            TextBlock_Message.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;

            _openAction = openAction;
            TextBlock_Open.Text = Lang.Common_Open;
            Button_Open.Visibility = openAction is null ? Visibility.Collapsed : Visibility.Visible;

            _hideCancellationTokenSource?.Cancel();
            _hideCancellationTokenSource = null;
            ShowWindow(gameWindow);
            if (state is not HotkeyInfoState.Working)
            {
                _hideCancellationTokenSource = new CancellationTokenSource();
                // 失败的说明更长，有按钮时要留出去点的时间
                _ = HideAfterDelayAsync(state is HotkeyInfoState.Error || openAction is not null ? 5000 : 3000, _hideCancellationTokenSource.Token);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to show hotkey info window.");
        }
    }



    private void Button_Open_Click(object sender, RoutedEventArgs e)
    {
        _openAction?.Invoke();
        _hideCancellationTokenSource?.Cancel();
        _hideCancellationTokenSource = new CancellationTokenSource();
        _ = HideAfterDelayAsync(0, _hideCancellationTokenSource.Token);
    }



    /// <summary>
    /// 进行中时更新说明文字（拉取进度）。可从任意线程调用。
    /// </summary>
    /// <param name="message">说明文字。</param>
    internal void UpdateMessage(string message)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(() => UpdateMessage(message));
            return;
        }
        try
        {
            TextBlock_Message.Text = message;
            TextBlock_Message.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update hotkey info message.");
        }
    }



    /// <summary>
    /// 窗口已滑出隐藏时再次亮出（上一次更新还没完成又按了快捷键）。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    internal void Reveal(nint gameWindow)
    {
        try
        {
            ShowWindow(gameWindow);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reveal hotkey info window.");
        }
    }



    /// <summary>
    /// 隐藏时摆好位置、不激活地显示并滑入；已显示时什么都不做，正在滑出时重新滑入。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    private void ShowWindow(nint gameWindow)
    {
        if (_isShown && !_isSlidingOut)
        {
            return;
        }
        if (!_isShown)
        {
            RectInt32 rect = GetTargetRect(gameWindow);
            AppWindow.MoveAndResize(rect);
            // 挪到缩放不同的屏幕时，系统按新 DPI 把窗口等比放大（WM_DPICHANGED），会伸到相邻屏幕上；再设一次才是要的大小
            AppWindow.MoveAndResize(rect);
            // 不激活：焦点要留在游戏里
            AppWindow.Show(false);
            _isShown = true;
        }
        _isSlidingOut = false;
        StartAnimation(-WindowWidth);
    }



    /// <summary>
    /// 等待一段时间后滑出并隐藏；期间来了新状态会被取消。
    /// </summary>
    /// <param name="delay">停留毫秒数。</param>
    /// <param name="cancellationToken">新状态到来时取消。</param>
    private async Task HideAfterDelayAsync(int delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
            _isSlidingOut = true;
            StartAnimation(0);
            await Task.Delay(600, cancellationToken);
            AppWindow?.Hide();
            _isShown = false;
            _isSlidingOut = false;
        }
        catch (TaskCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to hide hotkey info window.");
        }
    }



    [LibraryImport("Shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);


    /// <summary>
    /// 计算提示窗位置：游戏在前台且放得下时贴着游戏画面右边缘、高度 25% 处，否则贴所在屏幕右边缘。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄，可为 0。</param>
    /// <returns>屏幕物理像素坐标下的窗口矩形。</returns>
    private static RectInt32 GetTargetRect(nint gameWindow)
    {
        nint foreground = (nint)User32.GetForegroundWindow();
        bool hasGameWindow = gameWindow != 0 && User32.IsWindow(gameWindow);
        HMONITOR monitor = User32.MonitorFromWindow(hasGameWindow ? gameWindow : foreground, User32.MonitorFlags.MONITOR_DEFAULTTOPRIMARY);
        User32.MONITORINFOEX monitorInfo = new() { cbSize = (uint)Marshal.SizeOf<User32.MONITORINFOEX>() };
        User32.GetMonitorInfo(monitor, ref monitorInfo);
        var rcMonitor = monitorInfo.rcMonitor;

        // 按屏幕 DPI 而不是游戏窗口 DPI 算尺寸：不感知 DPI 的游戏窗口报 96，按它算会比内容小一圈，把文字裁掉
        uint dpi = GetDpiForMonitor(monitor.DangerousGetHandle(), 0, out uint dpiX, out _) == 0 && dpiX > 0 ? dpiX : 96;
        float dpiScale = dpi / 96f;
        int width = (int)(WindowWidth * dpiScale);
        int height = (int)(WindowHeight * dpiScale);

        if (hasGameWindow && foreground == gameWindow
            && User32.GetClientRect(gameWindow, out var clientRect))
        {
            POINT clientTopLeft = new() { x = 0, y = 0 };
            if (User32.ClientToScreen(gameWindow, ref clientTopLeft))
            {
                int clientWidth = clientRect.right - clientRect.left;
                int clientHeight = clientRect.bottom - clientRect.top;
                int x = clientTopLeft.x + clientWidth - width;
                int y = clientTopLeft.y + (int)(clientHeight * 0.25) - height / 2;
                bool insideClient = x >= clientTopLeft.x && y >= clientTopLeft.y && y + height <= clientTopLeft.y + clientHeight;
                bool insideScreen = x >= rcMonitor.left && x + width <= rcMonitor.right && y >= rcMonitor.top && y + height <= rcMonitor.bottom;
                if (insideClient && insideScreen)
                {
                    return new RectInt32(x, y, width, height);
                }
            }
        }
        return new RectInt32(rcMonitor.right - width, rcMonitor.top + (int)(rcMonitor.Height * 0.25) - height / 2, width, height);
    }



    private Visual? _contentVisual;


    /// <summary>
    /// 把内容平移到指定横向偏移：-窗口宽度为滑入，0 为滑出（内容初始 Translation 在窗口外）。
    /// </summary>
    /// <param name="offsetX">目标横向偏移。</param>
    private void StartAnimation(float offsetX)
    {
        _contentVisual ??= ElementCompositionPreview.GetElementVisual(RootGrid);
        Vector3KeyFrameAnimation animation = _contentVisual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(1.0f, new Vector3(offsetX, 0, 0));
        animation.Duration = TimeSpan.FromSeconds(0.6);
        _contentVisual.StartAnimation(nameof(_contentVisual.Offset), animation);
    }


}

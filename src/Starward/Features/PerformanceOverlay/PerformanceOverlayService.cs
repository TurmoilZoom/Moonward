using Microsoft.Extensions.Logging;
using Starward.Features.Overlay;
using Starward.Features.Setting;
using System;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Graphics;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 「性能监控」：开启后，游戏在前台时在画面上显示电脑的实时状态。默认关闭。
/// 面板是独立的窗口，不注入、不读写游戏进程；数据都来自 Windows 自带的接口，不需要管理员权限。
/// 设置页可以把面板预览在本软件的窗口上，与是否开启、有没有游戏在运行无关。
/// 设置页打开时，切到本软件后面板仍留在游戏上，改动马上能在游戏画面里看到。
/// </summary>
internal sealed class PerformanceOverlayService
{

    /// <summary>多久检查一次游戏窗口的位置和前后台状态（毫秒）。</summary>
    private const int FollowInterval = 250;

    /// <summary>预览或在设置页里调整时多久检查一次（毫秒），面板要跟着变。</summary>
    private const int AdjustInterval = 50;

    /// <summary>多久采样一次（毫秒）。</summary>
    private const int SampleInterval = 1000;

    /// <summary>刚开始采样时第二次采样的间隔（毫秒），有两次采样才算得出占用，早点显示出来。</summary>
    private const int FirstSampleInterval = 500;

    /// <summary>采样出错后隔多久再试（毫秒）。</summary>
    private const int RetryDelay = 30_000;

    /// <summary>游戏启动时可能先出现很小的启动画面，不显示。</summary>
    private const int MinWindowSize = 320;

    private static readonly ILogger<PerformanceOverlayService> _logger = AppConfig.GetLogger<PerformanceOverlayService>();

    // 下面几个字段只在 UI 线程读写
    private static DispatcherQueueTimer? _timer;

    private static PerformanceOverlayWindow? _window;

    private static PerformanceSampler? _sampler;

    private static PerformanceSnapshot? _snapshot;

    private static readonly GpuThrottleFilter _throttleFilter = new();

    private static bool _isSampling;

    private static long _nextSampleTime;

    /// <summary>正在预览的窗口，没有预览时为 0。</summary>
    private static nint _previewWindow;

    /// <summary>打开着的「性能监控」设置页，没有打开时为 null。</summary>
    private static object? _settingPage;


    private PerformanceOverlayService() { }


    /// <summary>正在编辑、还没保存的样式，面板先按它显示；没有在编辑时为 null。内容改了要换一个新的对象。须在 UI 线程读写。</summary>
    public static PerformanceOverlayStyle? EditingStyle { get; set; }


    /// <summary>功能已开启、没有被快捷键隐藏，而且有游戏在运行。</summary>
    private static bool ShouldShowInGame => IsEnabled && AppConfig.ShowPerformanceOverlay && RunningGameService.GetRunningGameCount() > 0;


    /// <summary>功能是否开启，与快捷键的启用状态是同一项。</summary>
    private static bool IsEnabled => HotkeyManager.IsEnabled(HotkeyManager.PerformanceOverlay.Id);


    /// <summary>
    /// 开关变化、有游戏启动或全部退出后调用，按最新状态开始或停止。须在 UI 线程调用。
    /// </summary>
    public static void Update()
    {
        if (_previewWindow == 0 && !ShouldShowInGame)
        {
            Stop();
            return;
        }
        if (_timer is null)
        {
            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Tick += (_, _) => Check();
        }
        UpdateInterval(false);
        if (!_timer.IsRunning)
        {
            _nextSampleTime = 0;
            _timer.Start();
            _logger.LogInformation("Performance overlay started.");
        }
    }


    /// <param name="isAdjusting">面板正显示在后台的游戏上，设置页里的改动要马上看到。</param>
    private static void UpdateInterval(bool isAdjusting)
    {
        TimeSpan interval = TimeSpan.FromMilliseconds(_previewWindow != 0 || isAdjusting ? AdjustInterval : FollowInterval);
        if (_timer is not null && _timer.Interval != interval)
        {
            _timer.Interval = interval;
        }
    }


    /// <summary>快捷键和手柄按键的入口：临时显示或隐藏面板，状态会记住。须在 UI 线程调用。</summary>
    public static void Toggle()
    {
        // 手柄按键在功能关闭、没有游戏时也会触发，那时看不到变化，不能悄悄改掉状态
        if (!IsEnabled || RunningGameService.GetRunningGameCount() == 0)
        {
            return;
        }
        AppConfig.ShowPerformanceOverlay = !AppConfig.ShowPerformanceOverlay;
        Update();
    }


    /// <summary>开始在一个窗口上预览面板，该窗口在前台时才显示。须在 UI 线程调用。</summary>
    /// <param name="window">窗口句柄。</param>
    public static void StartPreview(nint window)
    {
        _previewWindow = window;
        Update();
    }


    /// <summary>结束预览；此时有游戏在运行的话，面板继续按设置显示。须在 UI 线程调用。</summary>
    public static void StopPreview()
    {
        _previewWindow = 0;
        Update();
    }


    /// <summary>「性能监控」设置页打开后调用，此后切到本软件时面板仍留在游戏上。须在 UI 线程调用。</summary>
    /// <param name="page">设置页。</param>
    public static void OnSettingPageOpened(object page)
    {
        _settingPage = page;
    }


    /// <summary>「性能监控」设置页关闭后调用。须在 UI 线程调用。</summary>
    /// <param name="page">设置页。</param>
    public static void OnSettingPageClosed(object page)
    {
        // 重新打开本页时，新的页面先加载，旧的页面后卸载
        if (_settingPage == page)
        {
            _settingPage = null;
            EditingStyle = null;
        }
    }


    /// <summary>本软件退出前停止采样。须在 UI 线程调用。</summary>
    public static void StopOnExit()
    {
        _previewWindow = 0;
        Stop();
    }


    private static void Stop()
    {
        if (_timer?.IsRunning is not true)
        {
            return;
        }
        _timer.Stop();
        _window?.HideOverlay();
        _snapshot = null;
        if (_sampler is PerformanceSampler sampler)
        {
            _sampler = null;
            // 正在采样时要等它结束，不能占着 UI 线程
            Task.Run(sampler.Dispose);
        }
        _logger.LogInformation("Performance overlay stopped.");
    }


    /// <summary>跟随游戏或预览的窗口，到时间就采样；窗口不在前台时隐藏面板并暂停采样。</summary>
    private static void Check()
    {
        try
        {
            bool isVisible = TryGetTargetArea(out RectInt32 client, out double scale, out nint backgroundGame);
            UpdateInterval(isVisible && backgroundGame != 0);
            if (!isVisible)
            {
                _window?.HideOverlay();
                // 回到游戏时不显示切出去之前的旧数值
                _snapshot = null;
                return;
            }
            if (!_isSampling && Environment.TickCount64 >= _nextSampleTime)
            {
                _ = SampleAsync();
            }
            if (_snapshot is not null)
            {
                if (_window?.AppWindow is null)
                {
                    _window = new PerformanceOverlayWindow();
                }
                _window.Update(_snapshot, client, scale, backgroundGame);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check performance overlay");
            _nextSampleTime = Environment.TickCount64 + RetryDelay;
            _snapshot = null;
        }
    }


    /// <summary>取要显示面板的游戏或预览窗口的画面位置。</summary>
    /// <param name="client">画面在屏幕上的位置，物理像素。</param>
    /// <param name="scale">所在屏幕的缩放比例。</param>
    /// <param name="backgroundGame">正在设置页里调整、游戏不在前台时，为游戏的窗口，否则为 0。</param>
    /// <returns>两者都不该显示、已最小化或窗口太小时为 false。</returns>
    private static bool TryGetTargetArea(out RectInt32 client, out double scale, out nint backgroundGame)
    {
        client = default;
        scale = 1;
        backgroundGame = 0;
        HWND foreground = User32.GetForegroundWindow();
        nint hwnd = 0;
        if (_previewWindow != 0 && foreground == _previewWindow)
        {
            hwnd = _previewWindow;
        }
        else if (ShouldShowInGame && RunningGameService.GetLatestActiveGame() is RunningGame game)
        {
            // 先比较进程再取窗口句柄：游戏还没有窗口时，取句柄要遍历一遍所有窗口
            User32.GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == game.Pid)
            {
                hwnd = game.WindowHandle;
            }
            else if (_settingPage is not null && pid == Environment.ProcessId)
            {
                hwnd = backgroundGame = game.WindowHandle;
                if (!User32.IsWindowVisible(hwnd) || IsCloaked(hwnd))
                {
                    return false;
                }
            }
        }
        return hwnd != 0 && !User32.IsIconic(hwnd)
            && GameOverlayWindowHelper.TryGetClientArea(hwnd, out client, out scale)
            && client.Width >= MinWindowSize && client.Height >= MinWindowSize;
    }


    /// <summary>窗口是否在别的虚拟桌面上，此时它仍然算可见。</summary>
    private static bool IsCloaked(nint window)
    {
        return DwmApi.DwmGetWindowAttribute(window, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, out DwmApi.DWM_CLOAKED cloaked).Succeeded && cloaked != 0;
    }


    private static async Task SampleAsync()
    {
        _isSampling = true;
        PerformanceSampler sampler = _sampler ??= new PerformanceSampler();
        long startTime = Environment.TickCount64;
        try
        {
            PerformanceSnapshot? snapshot = await Task.Run(sampler.Sample);
            // 采样期间可能已经停止，或停止后又重新开始
            if (sampler == _sampler)
            {
                // 中断过采样时没有结果，降频原因也重新开始计
                GpuThrottle? throttle = _throttleFilter.Add(snapshot?.GpuThrottle);
                _snapshot = snapshot is null ? null : snapshot with { GpuThrottle = throttle };
                _nextSampleTime = startTime + (snapshot is null ? FirstSampleInterval : SampleInterval);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sample performance");
            _snapshot = null;
            _nextSampleTime = Environment.TickCount64 + RetryDelay;
        }
        finally
        {
            _isSampling = false;
        }
    }

}

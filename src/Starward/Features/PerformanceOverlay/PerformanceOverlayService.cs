using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Starward.Features.Overlay;
using Starward.Features.Setting;
using System;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Graphics;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 「性能监控」：开启后，在游戏画面上显示电脑的实时状态。默认关闭。
/// 切到别的窗口时，只要还看得到游戏，面板就留在游戏上，例如在另一块屏幕上操作时。
/// 面板是独立的窗口，不注入、不读写游戏进程；数据都来自 Windows 自带的接口，不需要管理员权限；帧率要先授权一次，见 <see cref="FrameRateAccess"/>。
/// 设置页可以把面板预览在本软件的窗口上，与是否开启、有没有游戏在运行无关。
/// 在设置页里调整时跟得更快，改动马上能在游戏画面里看到。
/// </summary>
internal sealed class PerformanceOverlayService
{

    /// <summary>多久检查一次游戏窗口的位置和前后台状态（毫秒）。</summary>
    private const int FollowInterval = 250;

    /// <summary>预览或在设置页里调整时多久检查一次（毫秒），面板要跟着变。预览的窗口移动时另外立刻跟上。</summary>
    private const int AdjustInterval = 50;

    /// <summary>多久采样一次（毫秒）。</summary>
    private const int SampleInterval = 1000;

    /// <summary>刚开始采样时第二次采样的间隔（毫秒），有两次采样才算得出占用，早点显示出来。</summary>
    private const int FirstSampleInterval = 500;

    /// <summary>采样或检查窗口出错后隔多久再试（毫秒）。检查每秒有好几次，一直出错时不能每次都写日志。</summary>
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

    private static readonly PerformanceMissingItems _missingItems = new();

    private static bool _isSampling;

    private static long _nextSampleTime;

    private static long _nextCheckTime;

    /// <summary>正在预览的窗口，没有预览时为 0。</summary>
    private static nint _previewWindow;

    /// <summary>用来得知预览的窗口移动了，没有预览时为 null。</summary>
    private static AppWindow? _previewAppWindow;

    /// <summary>上一次检查时面板是不是用来预览的。</summary>
    private static bool _wasPreviewing;

    private static bool _isCheckQueued;

    /// <summary>监听前台窗口的变化，只在定时器运行时有。</summary>
    private static User32.HWINEVENTHOOK _foregroundHook;

    /// <summary>要一直留着，被回收后系统再回调会崩溃。</summary>
    private static readonly User32.WinEventProc _foregroundHookProc = OnForegroundChanged;

    /// <summary>打开着的「性能监控」设置页，没有打开时为 null。</summary>
    private static object? _settingPage;


    private PerformanceOverlayService() { }


    /// <summary>正在编辑、还没保存的样式，面板先按它显示；没有在编辑时为 null。内容改了要换一个新的对象。须在 UI 线程读写。</summary>
    public static PerformanceOverlayStyle? EditingStyle { get; set; }


    /// <summary>功能已开启、没有被快捷键隐藏，而且有游戏在运行。</summary>
    private static bool ShouldShowInGame => IsEnabled && AppConfig.ShowPerformanceOverlay && RunningGameService.GetRunningGameCount() > 0;


    /// <summary>预览的窗口在前台，面板现在显示在它上面，而不是游戏上。</summary>
    private static bool IsPreviewing => _previewWindow != 0 && User32.GetForegroundWindow() == _previewWindow;


    /// <summary>功能是否开启，与快捷键的启用状态是同一项。</summary>
    private static bool IsEnabled => HotkeyManager.IsEnabled(HotkeyManager.PerformanceOverlay.Id);


    /// <summary>功能已开启，但面板被快捷键或手柄按键隐藏了。这个状态会一直保留，下次启动游戏也不显示。</summary>
    public static bool IsHidden => IsEnabled && !AppConfig.ShowPerformanceOverlay;


    /// <summary>
    /// 开关变化、有游戏启动或全部退出后调用，按最新状态开始或停止。须在 UI 线程调用。
    /// </summary>
    public static void Update()
    {
        WeakReferenceMessenger.Default.Send(new PerformanceOverlayStateChangedMessage());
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
            _nextCheckTime = 0;
            _missingItems.Reset();
            _timer.Start();
            _foregroundHook = User32.SetWinEventHook(User32.EventConstant.EVENT_SYSTEM_FOREGROUND, User32.EventConstant.EVENT_SYSTEM_FOREGROUND, HINSTANCE.NULL, _foregroundHookProc, 0, 0, User32.WINEVENT.WINEVENT_OUTOFCONTEXT);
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


    /// <summary>快捷键和手柄按键的入口：显示或隐藏面板，状态会记住。须在 UI 线程调用。</summary>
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


    /// <summary>重新显示被隐藏的面板，没有游戏在运行时也可以。须在 UI 线程调用。</summary>
    public static void Show()
    {
        AppConfig.ShowPerformanceOverlay = true;
        Update();
    }


    /// <summary>开始在一个窗口上预览面板，该窗口在前台时才显示。须在 UI 线程调用。</summary>
    /// <param name="window">窗口句柄。</param>
    public static void StartPreview(nint window)
    {
        SetPreviewWindow(window);
        Update();
    }


    /// <summary>结束预览；此时有游戏在运行的话，面板继续按设置显示。须在 UI 线程调用。</summary>
    public static void StopPreview()
    {
        SetPreviewWindow(0);
        Update();
    }


    private static void SetPreviewWindow(nint window)
    {
        if (_previewAppWindow is not null)
        {
            _previewAppWindow.Changed -= OnPreviewWindowChanged;
        }
        _previewWindow = window;
        _previewAppWindow = window == 0 ? null : AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(window));
        if (_previewAppWindow is not null)
        {
            _previewAppWindow.Changed += OnPreviewWindowChanged;
        }
    }


    /// <summary>预览的窗口移动后面板立刻跟上。只靠定时检查的话，拖动时看得出面板落在后面。</summary>
    private static void OnPreviewWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!(args.DidPositionChange || args.DidSizeChange) || _window?.AppWindow is null || !TryGetTargetArea(out RectInt32 client, out double scale, out _))
        {
            return;
        }
        if (_window.TryFollow(client, scale) || _isCheckQueued)
        {
            return;
        }
        // 面板的大小也要变。这时还在处理窗口移动的消息，重新布局可能重入 XAML 而崩溃，要等它处理完
        _isCheckQueued = DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.High, () =>
        {
            _isCheckQueued = false;
            if (_previewWindow != 0)
            {
                Check();
            }
        });
    }


    /// <summary>「性能监控」设置页打开后调用，此后在本软件里的改动马上能在游戏画面里看到。须在 UI 线程调用。</summary>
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
        SetPreviewWindow(0);
        Stop();
        // 上面在后台收尾，进程可能先结束，而事件跟踪不会随进程停止
        FrameRateReader.StopOnExit();
    }


    private static void Stop()
    {
        if (_timer?.IsRunning is not true)
        {
            return;
        }
        _timer.Stop();
        User32.UnhookWinEvent(_foregroundHook);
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


    /// <summary>
    /// 前台窗口变了，立刻调整面板的前后次序。只靠定时检查的话，切回游戏后面板会被游戏盖住一会儿，
    /// 切到挡住面板的窗口时，面板也会在那个窗口上多留一会儿。
    /// </summary>
    private static void OnForegroundChanged(User32.HWINEVENTHOOK hWinEventHook, User32.EventConstant winEvent, HWND hwnd, User32.ObjectIdentifier idObject, int idChild, uint idEventThread, uint dwmsEventTime)
    {
        try
        {
            // 可能是在处理别的消息途中回调的，重新布局可能重入 XAML 而崩溃，所以只调整次序，其余的等定时检查
            if (_window?.AppWindow is not null && TryGetTargetArea(out _, out _, out nint backgroundGame))
            {
                _window.UpdateZOrder(backgroundGame);
            }
        }
        catch (Exception ex)
        {
            // 从系统回调里抛出去，进程会直接退出
            _logger.LogWarning(ex, "Update performance overlay z-order");
        }
    }


    /// <summary>跟随游戏或预览的窗口，到时间就采样；看不到窗口时隐藏面板并暂停采样。</summary>
    private static void Check()
    {
        if (Environment.TickCount64 < _nextCheckTime)
        {
            return;
        }
        try
        {
            bool isVisible = TryGetTargetArea(out RectInt32 client, out double scale, out nint backgroundGame);
            UpdateInterval(isVisible && backgroundGame != 0 && _settingPage is not null && GetForegroundProcessId() == Environment.ProcessId);
            if (!isVisible)
            {
                _window?.HideOverlay();
                // 重新显示时不用隐藏之前的旧数值
                _snapshot = null;
                return;
            }
            if (!_isSampling && Environment.TickCount64 >= _nextSampleTime)
            {
                _ = SampleAsync();
            }
            bool isPreviewing = IsPreviewing;
            if (isPreviewing != _wasPreviewing)
            {
                _wasPreviewing = isPreviewing;
                // 曲线里可能有预览用的示例帧率，不能带到游戏上
                _window?.HideOverlay();
            }
            if (_snapshot is PerformanceSnapshot snapshot)
            {
                if (isPreviewing)
                {
                    // 帧率要从游戏读取，预览时一般没有游戏在运行。不补上的话，只勾选了帧率时预览什么都不显示
                    snapshot = snapshot with
                    {
                        FrameRate = snapshot.FrameRate ?? PerformanceOverlaySample.Snapshot.FrameRate,
                        FrameRateLow = snapshot.FrameRateLow ?? PerformanceOverlaySample.Snapshot.FrameRateLow,
                    };
                }
                if (_window?.AppWindow is null)
                {
                    _window = new PerformanceOverlayWindow();
                }
                _window.Update(snapshot, client, scale, backgroundGame);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check performance overlay");
            _nextCheckTime = Environment.TickCount64 + RetryDelay;
            _snapshot = null;
        }
    }


    /// <summary>取要显示面板的游戏或预览窗口的画面位置。</summary>
    /// <param name="client">画面在屏幕上的位置，物理像素。</param>
    /// <param name="scale">所在屏幕的缩放比例。</param>
    /// <param name="backgroundGame">游戏不在前台时是它的窗口，否则为 0。</param>
    /// <returns>两者都不该显示、看不到游戏或窗口太小时为 false。</returns>
    private static bool TryGetTargetArea(out RectInt32 client, out double scale, out nint backgroundGame)
    {
        client = default;
        scale = 1;
        backgroundGame = 0;
        nint hwnd = 0;
        if (IsPreviewing)
        {
            hwnd = _previewWindow;
        }
        else if (ShouldShowInGame && RunningGameService.GetLatestActiveGame() is RunningGame game)
        {
            hwnd = game.WindowHandle;
            if (GetForegroundProcessId() != game.Pid)
            {
                backgroundGame = hwnd;
                if (!User32.IsWindowVisible(hwnd) || GameOverlayWindowHelper.IsCloaked(hwnd))
                {
                    return false;
                }
            }
        }
        return hwnd != 0 && !User32.IsIconic(hwnd)
            && GameOverlayWindowHelper.TryGetClientArea(hwnd, out client, out scale)
            && client.Width >= MinWindowSize && client.Height >= MinWindowSize;
    }


    /// <summary>前台窗口所属的进程，没有前台窗口（如锁屏）时为 0。</summary>
    private static uint GetForegroundProcessId()
    {
        User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out uint pid);
        return pid;
    }


    private static async Task SampleAsync()
    {
        _isSampling = true;
        PerformanceSampler sampler = _sampler ??= new PerformanceSampler();
        long startTime = Environment.TickCount64;
        PerformanceOverlayItems items = AppConfig.PerformanceOverlayItems;
        int gamePid = (items & PerformanceOverlayPresets.FrameRates) == 0 ? 0 : RunningGameService.GetLatestActiveGame()?.Pid ?? 0;
        if (gamePid == 0)
        {
            // 预览时没有游戏，不算读不到
            items &= ~PerformanceOverlayPresets.FrameRates;
        }
        try
        {
            PerformanceSnapshot? snapshot = await Task.Run(() => sampler.Sample(gamePid));
            // 采样期间可能已经停止，或停止后又重新开始
            if (sampler == _sampler)
            {
                // 中断过采样时没有结果，降频原因也重新开始计
                GpuThrottle? throttle = _throttleFilter.Add(snapshot?.GpuThrottle);
                _snapshot = snapshot is null ? null : snapshot with { GpuThrottle = throttle };
                _nextSampleTime = startTime + (snapshot is null ? FirstSampleInterval : SampleInterval);
                LogMissingItems(snapshot, items);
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


    /// <summary>勾选了却读不到的项目写进日志，每次开始显示后每一项只写一次。</summary>
    private static void LogMissingItems(PerformanceSnapshot? snapshot, PerformanceOverlayItems items)
    {
        if (snapshot is null)
        {
            return;
        }
        PerformanceOverlayItems missing = _missingItems.Add(snapshot, items);
        if (missing != PerformanceOverlayItems.None)
        {
            // 多半是本机的硬件或驱动不支持，不算错误
            _logger.LogInformation("Performance items not available: {items}", missing);
        }
    }

}

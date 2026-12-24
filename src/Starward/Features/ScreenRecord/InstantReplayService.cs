using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Starward.Features.GamepadControl;
using Starward.Features.Overlay;
using Starward.Features.Screenshot;
using Starward.Features.Setting;
using System;
using System.IO;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Graphics;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;


namespace Starward.Features.ScreenRecord;


/// <summary>
/// 「即时回放」：开启后，游戏运行期间一直在后台录制，只在内存里保留最近一段，按下快捷键才保存为文件。
/// 默认关闭，因为要持续占用显卡编码器和内存。与手动录屏互不影响，可以同时进行。
/// </summary>
internal sealed class InstantReplayService
{

    /// <summary>
    /// 可选的时长（秒），见 <see cref="AppConfig.InstantReplaySeconds"/>。
    /// 内容全部放在内存里，再长的话高分辨率下要占好几 GB。
    /// </summary>
    public static readonly int[] SecondsOptions = [15, 30, 60, 120, 300];

    /// <summary>录制器无法启动或中途出错后，隔多久再试。</summary>
    private const int RetryDelay = 30_000;

    /// <summary>游戏启动时可能先出现很小的启动画面，不录。</summary>
    private const int MinWindowSize = 320;

    private static readonly ILogger<InstantReplayService> _logger = AppConfig.GetLogger<InstantReplayService>();

    // 下面几个字段只在 UI 线程读写
    private static Session? _session;

    private static DispatcherQueueTimer? _timer;

    private static bool _isChecking;

    private static long _retryTime;

    private static Task? _saveTask;


    private InstantReplayService() { }


    /// <summary>一次后台录制。</summary>
    private sealed class Session
    {

        /// <summary>录制器，为 null 表示已停止（游戏最小化等），此时 <see cref="Buffer"/> 里的内容仍可保存。</summary>
        public WindowRecorder? Recorder { get; set; }

        public required ReplayBuffer Buffer { get; init; }

        public required RunningGame Game { get; init; }

        public required nint GameWindow { get; init; }

        /// <summary>开始时的画面大小。</summary>
        public required SIZE ClientSize { get; init; }

        /// <summary>开始时的录制设置。</summary>
        public required (int, RecordingQuality, bool, bool) Settings { get; init; }

    }


    /// <summary>功能是否开启，与快捷键的启用状态是同一项。</summary>
    private static bool IsEnabled => HotkeyManager.IsEnabled(HotkeyManager.InstantReplay.Id);


    /// <summary>有没有办法保存。快捷键被用户删掉、手柄上也没有设置时，录了也没用。</summary>
    private static bool CanSave => HotkeyManager.InstantReplay.Key != 0 || GamepadController.IsActionMapped(GamepadButtonAction.InstantReplay);


    /// <summary>录制用到的设置，改动后要重新开始才生效。关掉麦克风尤其要立即生效。</summary>
    private static (int, RecordingQuality, bool, bool) CurrentSettings => (AppConfig.ScreenRecordFps, AppConfig.ScreenRecordQuality, AppConfig.ScreenRecordAudio, AppConfig.ScreenRecordMicrophone);


    /// <summary>要保留的时长。改动后不用重新开始，已缓冲的内容继续有效。</summary>
    private static TimeSpan ReplayLength => TimeSpan.FromSeconds(Math.Clamp(AppConfig.InstantReplaySeconds, SecondsOptions[0], SecondsOptions[^1]));


    /// <summary>估算即时回放占用的内存：缓冲的录像，加上录制和编码本身固定占用的部分。</summary>
    /// <param name="size">画面大小（像素）。</param>
    /// <param name="fps">帧率。</param>
    /// <param name="quality">画质。</param>
    /// <param name="seconds">保留多少秒。</param>
    /// <returns>字节数。</returns>
    public static long EstimateMemory(SizeInt32 size, int fps, RecordingQuality quality, int seconds)
    {
        const long recorder = 110L << 20;
        return WindowRecorder.EstimateBitrate(size, fps, quality) / 8L * seconds + recorder;
    }


    /// <summary>
    /// 开关变化、有游戏启动或全部退出后调用，按最新状态开始或停止后台录制。须在 UI 线程调用。
    /// </summary>
    public static void Update()
    {
        bool active = IsEnabled && RunningGameService.GetRunningGameCount() > 0;
        if (active)
        {
            if (_timer is null)
            {
                _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                _timer.Interval = TimeSpan.FromSeconds(1);
                _timer.Tick += (_, _) => Check();
            }
            if (!_timer.IsRunning)
            {
                _retryTime = 0;
                _timer.Start();
            }
        }
        else if (_timer?.IsRunning is true)
        {
            // 计时器由 Check 在收尾后停掉
            Check();
        }
    }


    /// <summary>
    /// 系统即将睡眠时停止录制，醒来后自动重新开始。须在 UI 线程调用。
    /// </summary>
    public static async void OnSystemSuspending()
    {
        // 睡着之前计时器还会触发几次，不能马上又开始
        _retryTime = Environment.TickCount64 + 10_000;
        await StopRecorderAsync("system suspend");
    }


    /// <summary>本软件退出前停止录制（最多等 5 秒），正在保存时等它写完（最多 30 秒）。须在 UI 线程调用。</summary>
    public static void StopOnExit()
    {
        try
        {
            _timer?.Stop();
            Task save = _saveTask ?? Task.CompletedTask;
            Task stop = _session?.Recorder is WindowRecorder recorder ? Task.Run(recorder.Dispose) : Task.CompletedTask;
            // 时长设得长时文件有几百 MB 到几 GB，机械硬盘要写十几秒，写到一半退出会留下坏文件
            save.Wait(TimeSpan.FromSeconds(30));
            stop.Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stop instant replay on exit");
        }
    }


    /// <summary>
    /// 每秒检查一次，让录制状态跟上游戏：窗口出现就开始，最小化、换了窗口、改了分辨率或出错就停止，合适时再重新开始。
    /// </summary>
    private static async void Check()
    {
        if (_isChecking)
        {
            return;
        }
        _isChecking = true;
        try
        {
            if (!IsEnabled || RunningGameService.GetRunningGameCount() == 0)
            {
                _timer?.Stop();
                await StopRecorderAsync("disabled or game exit");
                _session?.Buffer.Dispose();
                _session = null;
                return;
            }

            _session?.Buffer.Duration = ReplayLength;

            RunningGame? game = RunningGameService.GetLatestActiveGame();
            nint hwnd = game?.WindowHandle ?? 0;
            SIZE size = CanSave ? GetClientSize(hwnd) : default;
            if (_session?.Recorder is WindowRecorder recorder)
            {
                if (recorder.Error is Exception error)
                {
                    _logger.LogError(error, "Instant replay is interrupted.");
                    _retryTime = Environment.TickCount64 + RetryDelay;
                    await StopRecorderAsync("error");
                }
                else if (hwnd != _session.GameWindow || size.cx == 0)
                {
                    // 游戏最小化后没有新画面，再录下去只有声音，会把有用的画面挤掉
                    await StopRecorderAsync("window lost or minimized");
                }
                else if (size != _session.ClientSize)
                {
                    // 输出尺寸在开始时定下，不重新开始的话会一直带着黑边
                    await StopRecorderAsync("window resized");
                }
                else if (CurrentSettings != _session.Settings)
                {
                    await StopRecorderAsync("settings changed");
                }
                else
                {
                    // 可以直接切换，不用重新开始，已缓冲的内容得以保留
                    recorder.CaptureCursor = AppConfig.ScreenRecordCursor;
                    ScreenRecordService.UpdateHdrDisplay(recorder, _session.Game, hwnd);
                }
                return;
            }
            if (game is not null && size.cx >= MinWindowSize && size.cy >= MinWindowSize && Environment.TickCount64 >= _retryTime)
            {
                await StartRecorderAsync(game, hwnd, size);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check instant replay");
        }
        finally
        {
            _isChecking = false;
        }
    }


    private static async Task StartRecorderAsync(RunningGame game, nint hwnd, SIZE size)
    {
        var buffer = new ReplayBuffer(ReplayLength);
        (int, RecordingQuality, bool, bool) settings = CurrentSettings;
        WindowRecorder recorder;
        try
        {
            WindowRecorderOptions options = ScreenRecordService.CreateOptions(game, hwnd);
            recorder = await Task.Run(() =>
            {
                var recorder = new WindowRecorder(ScreenCaptureHelper.CreateGraphicsCaptureItemForWindow(hwnd), buffer, options);
                recorder.Start();
                return recorder;
            });
        }
        catch (Exception ex)
        {
            buffer.Dispose();
            _retryTime = Environment.TickCount64 + RetryDelay;
            _logger.LogError(ex, "Start instant replay of {Name}", game.Name);
            return;
        }
        _session?.Buffer.Dispose();
        _session = new Session { Recorder = recorder, Buffer = buffer, Game = game, GameWindow = hwnd, ClientSize = size, Settings = settings };
        _logger.LogInformation("Instant replay started: {Name}, {Width}x{Height} @ {Fps}, {Bitrate} bps, encoder {Encoder} (hardware: {Hardware}), game audio {Audio}, microphone {Microphone}, {Hdr}",
            game.Name, recorder.OutputWidth, recorder.OutputHeight, recorder.Fps, recorder.Bitrate, recorder.EncoderName, recorder.IsHardwareEncoder, recorder.HasGameAudio, recorder.HasMicrophone, recorder.Hdr?.ToString() ?? "SDR display");
        if (recorder.HdrError is Exception hdrError)
        {
            _logger.LogWarning(hdrError, "Cannot convert HDR to SDR.");
        }
    }


    /// <summary>停止录制，已缓冲的内容保留。</summary>
    /// <param name="reason">停止原因，只用于日志。</param>
    private static async Task StopRecorderAsync(string reason)
    {
        if (_session?.Recorder is not WindowRecorder recorder)
        {
            return;
        }
        _session.Recorder = null;
        try
        {
            await Task.Run(() =>
            {
                // 正常停止，编码器里剩下的最后零点几秒才会进入缓冲
                using (recorder)
                {
                    recorder.Stop();
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Stop instant replay");
        }
        _logger.LogInformation("Instant replay stopped by {Reason}", reason);
    }


    /// <summary>
    /// 快捷键与手柄按键入口：把缓冲的内容保存为文件。须在 UI 线程调用；上一次还没保存完时忽略。
    /// </summary>
    public static async void Save()
    {
        if (_saveTask is not null)
        {
            return;
        }
        nint gameWindow = _session?.GameWindow ?? RunningGameService.GetLatestActiveGame()?.WindowHandle ?? 0;
        try
        {
            if (!IsEnabled)
            {
                // 关闭时快捷键已注销，只有手柄按键会走到这里
                _logger.LogInformation("Instant replay is requested but it is turned off.");
                ScreenRecordService.ShowState(gameWindow, HotkeyInfoState.Error, Lang.InstantReplay_InstantReplay, Lang.InstantReplay_TurnedOff);
                return;
            }
            if (_session is not Session session)
            {
                _logger.LogInformation("Instant replay is requested but nothing is buffered.");
                ScreenRecordService.ShowState(gameWindow, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.InstantReplay_NothingToSave);
                return;
            }
            string filePath = ScreenRecordService.CreateFilePath(session.Game);
            using IDisposable writing = ScreenRecordService.MarkAsWriting(filePath);
            WindowRecorder? recorder = session.Recorder;
            Task<TimeSpan> task = Task.Run(() => SaveToFile(session.Buffer, recorder, filePath));
            _saveTask = task;
            if (await Task.WhenAny(task, Task.Delay(1000)) != task)
            {
                // 时长设得长时要写一会儿，没有反应会让人以为没按到
                ScreenRecordService.ShowState(gameWindow, HotkeyInfoState.Working, Lang.InstantReplay_InstantReplay, Lang.InstantReplay_Saving);
            }
            TimeSpan duration = await task;
            if (duration == TimeSpan.Zero)
            {
                ScreenRecordService.ShowState(gameWindow, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.InstantReplay_NothingToSave);
                return;
            }
            _logger.LogInformation("Instant replay saved: {File}, {Duration:F2} s", filePath, duration.TotalSeconds);
            writing.Dispose();
            ScreenRecordService.ShowSaved(gameWindow, filePath, duration);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save instant replay");
            ScreenRecordService.ShowState(gameWindow, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenCaptureInfoWindow_CheckTheLogForMoreInformation);
        }
        finally
        {
            _saveTask = null;
        }
    }


    /// <summary>写出文件，失败或没有内容时不留下空文件。</summary>
    /// <returns>录像时长，没有内容时为零。</returns>
    private static TimeSpan SaveToFile(ReplayBuffer buffer, WindowRecorder? recorder, string filePath)
    {
        if (recorder is not null)
        {
            // 等按下快捷键那一刻的画面进入缓冲，否则最精彩的最后一下会缺掉
            buffer.WaitForVideoTime(recorder.GetStatistics().Duration, TimeSpan.FromSeconds(3));
        }
        TimeSpan duration = TimeSpan.Zero;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            using FileStream stream = File.Create(filePath);
            duration = buffer.Save(stream);
        }
        finally
        {
            if (duration == TimeSpan.Zero)
            {
                ScreenRecordService.DeleteFile(filePath);
            }
        }
        return duration;
    }


    /// <summary>窗口客户区大小；窗口不存在或已最小化时为 0。</summary>
    private static SIZE GetClientSize(nint hwnd)
    {
        if (hwnd == 0 || User32.IsIconic(hwnd) || !User32.GetClientRect(hwnd, out RECT rect))
        {
            return default;
        }
        return new SIZE(rect.Width, rect.Height);
    }


}

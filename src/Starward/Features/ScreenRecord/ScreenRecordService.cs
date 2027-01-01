using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Display;
using Microsoft.UI.Dispatching;
using Starward.Core;
using Starward.Features.GameSelector;
using Starward.Features.GameSetting;
using Starward.Features.Overlay;
using Starward.Features.Screenshot;
using Starward.Features.Setting;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Storage;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;


namespace Starward.Features.ScreenRecord;


/// <summary>
/// 「游戏录屏」快捷键：第一次按下开始录制最近在前台的游戏，再按一次停止并保存。
/// 游戏退出、录制出错、系统睡眠或本软件退出时自动停止。
/// </summary>
internal sealed class ScreenRecordService
{

    private static readonly ILogger<ScreenRecordService> _logger = AppConfig.GetLogger<ScreenRecordService>();

    private static HotkeyInfoWindow? _infoWindow;

    private static RecordingIndicatorWindow? _indicatorWindow;

    /// <summary>还没写完的录像，截图页据此跳过它们。</summary>
    private static readonly ConcurrentDictionary<string, bool> _writingFiles = new(StringComparer.OrdinalIgnoreCase);

    // 下面几个字段只在 UI 线程读写：热键消息、计时器和各个 await 的续体都在托盘窗口所在的 UI 线程
    private static Recording? _recording;

    private static bool _isBusy;

    // 正在写完文件的后台任务，退出软件时要等它
    private static Task? _finishTask;

    private static DispatcherQueueTimer? _watchTimer;


    private ScreenRecordService() { }


    /// <summary>正在进行的录制。</summary>
    /// <param name="Recorder">录制器。</param>
    /// <param name="GameWindow">游戏窗口。</param>
    /// <param name="FilePath">输出文件。</param>
    /// <param name="StartTimestamp">开始录制的时刻，<see cref="Stopwatch.GetTimestamp"/> 的值。</param>
    /// <param name="Writing">释放后表示文件已写完。</param>
    private sealed record Recording(WindowRecorder Recorder, RunningGame Game, nint GameWindow, string FilePath, long StartTimestamp, IDisposable Writing);


    /// <summary>新录像的路径：与截图同一个文件夹，按游戏进程名分目录，时间格式也相同。</summary>
    public static string CreateFilePath(RunningGame game)
    {
        return Path.GetFullPath(Path.Join(ScreenshotHelper.GetScreenshotFolder(), game.Name, $"{game.Name}_{DateTime.Now:yyyyMMdd_HHmmssff}.mp4"));
    }


    /// <summary>按当前设置生成录制参数。</summary>
    /// <param name="game">游戏。</param>
    /// <param name="hwnd">游戏窗口句柄。</param>
    public static WindowRecorderOptions CreateOptions(RunningGame game, nint hwnd)
    {
        return new WindowRecorderOptions
        {
            Fps = AppConfig.ScreenRecordFps,
            Quality = AppConfig.ScreenRecordQuality,
            AudioProcessId = AppConfig.ScreenRecordAudio ? (uint)game.Pid : null,
            Microphone = AppConfig.ScreenRecordMicrophone,
            CaptureCursor = AppConfig.ScreenRecordCursor,
            SourceRectProvider = size => GetClientArea(hwnd, size),
            Hdr = GetHdrDisplay(game, hwnd),
        };
    }


    /// <summary>窗口所在显示器的 HDR 参数，没有开 HDR 时返回 null。须在 UI 线程调用。</summary>
    /// <param name="game">游戏。</param>
    /// <param name="hwnd">游戏窗口句柄。</param>
    /// <param name="fallback">取不到时返回的值。</param>
    private static HdrDisplay? GetHdrDisplay(RunningGame game, nint hwnd, HdrDisplay? fallback = null)
    {
        // 与截图一致，Windows 10 上只按 8 位捕获
        if (ScreenCaptureHelper.IsWin10)
        {
            return null;
        }
        try
        {
            using DisplayInformation displayInfo = ScreenCaptureService.GetDisplayInformationFromWindowHandle(hwnd);
            DisplayAdvancedColorInfo colorInfo = displayInfo.GetAdvancedColorInfo();
            if (colorInfo.CurrentAdvancedColorKind is not DisplayAdvancedColorKind.HighDynamicRange)
            {
                return null;
            }
            float sdrWhite = Math.Max(80, (float)colorInfo.SdrWhiteLevelInNits);
            // 原神可以自己设置画面亮度，其他游戏按 HDR 制作通用的 203 尼特；用户把 SDR 白色调得更亮时跟随用户
            float referenceWhite = game.GameBiz.Game is GameBiz.hk4e
                ? GameSettingService.GetGenshinHDRLuminance(game.GameBiz).SceneLuminance
                : Math.Max(203, sdrWhite);
            return new HdrDisplay(sdrWhite, referenceWhite);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cannot get the HDR state of the display.");
            return fallback;
        }
    }


    /// <summary>录制期间定时调用，跟上 HDR 的开关和窗口所在显示器的变化。须在 UI 线程调用。</summary>
    /// <param name="recorder">正在录制的录制器。</param>
    /// <param name="game">游戏。</param>
    /// <param name="hwnd">游戏窗口句柄。</param>
    public static void UpdateHdrDisplay(WindowRecorder recorder, RunningGame game, nint hwnd)
    {
        recorder.Hdr = GetHdrDisplay(game, hwnd, recorder.Hdr);
    }


    /// <summary>是否正在录制，不包括即时回放的后台录制。</summary>
    public static bool IsRecording => _recording is not null;


    /// <summary>这个文件是否是正在写入的录像。可在任意线程调用。</summary>
    public static bool IsWriting(string filePath) => _writingFiles.ContainsKey(filePath);


    /// <summary>标记录像正在写入。</summary>
    /// <returns>写完后释放。</returns>
    public static IDisposable MarkAsWriting(string filePath)
    {
        _writingFiles[filePath] = true;
        return new WritingMark(filePath);
    }


    private sealed class WritingMark(string filePath) : IDisposable
    {
        public void Dispose() => _writingFiles.TryRemove(filePath, out _);
    }


    /// <summary>
    /// 快捷键、手柄按键和托盘菜单的入口：没在录制就开始，正在录制就停止。须在 UI 线程调用；开始或停止尚未完成时忽略。
    /// </summary>
    /// <param name="byGamepad">是否由手柄按键触发，决定开始时提示怎么停止。</param>
    public static async void Toggle(bool byGamepad = false)
    {
        if (_isBusy)
        {
            return;
        }
        _isBusy = true;
        try
        {
            if (_recording is null)
            {
                await StartAsync(byGamepad);
            }
            else
            {
                await StopAsync(byGamepad ? "gamepad" : "hotkey or tray menu");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toggle screen recording");
            ShowState(0, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenCaptureInfoWindow_CheckTheLogForMoreInformation);
        }
        finally
        {
            _isBusy = false;
        }
    }


    /// <summary>
    /// 系统即将睡眠时停止录制：睡眠期间没有画面，接着录只会得到一段几小时的静止画面。须在 UI 线程调用。
    /// </summary>
    public static void OnSystemSuspending() => StopIfRecording("system suspend");


    /// <summary>
    /// 本软件退出前写完文件，会等待写入结束（最多 5 秒）。须在 UI 线程调用。
    /// </summary>
    public static void StopOnExit()
    {
        try
        {
            if (_recording is Recording recording)
            {
                _recording = null;
                StopWatching();
                _logger.LogInformation("Screen recording stopped by app exit: {File}", recording.FilePath);
                _finishTask = Task.Run(() =>
                {
                    using WindowRecorder recorder = recording.Recorder;
                    recorder.Stop();
                });
            }
            // 限时：写入卡住也不能让软件退不掉，分段式 MP4 没写完同样能播放
            _finishTask?.Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stop screen recording on exit");
        }
    }


    private static async Task StartAsync(bool byGamepad)
    {
        RunningGame? game = RunningGameService.GetLatestActiveGame();
        nint hwnd = game?.WindowHandle ?? 0;
        if (game is null || hwnd == 0)
        {
            _logger.LogInformation("Screen recording is requested but no running game window is found.");
            ShowState(0, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.GachaLogHotkey_NoRunningGame);
            return;
        }
        if (User32.IsIconic(hwnd))
        {
            _logger.LogInformation("Cannot record a minimized window of {Name}.", game.Name);
            ShowState(hwnd, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenRecord_GameWindowIsMinimized);
            return;
        }
        if (!GraphicsCaptureSession.IsSupported())
        {
            _logger.LogWarning("Graphics capture is not supported.");
            ShowState(hwnd, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenRecord_NotSupportedOnThisSystem);
            return;
        }

        string filePath = CreateFilePath(game);
        WindowRecorderOptions options = CreateOptions(game, hwnd);
        IDisposable writing = MarkAsWriting(filePath);
        WindowRecorder recorder;
        try
        {
            // 初始化显卡和编码器约需半秒，不能卡住 UI 线程
            recorder = await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                var recorder = new WindowRecorder(ScreenCaptureHelper.CreateGraphicsCaptureItemForWindow(hwnd), filePath, options);
                recorder.Start();
                return recorder;
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start screen recording of {Name}", game.Name);
            DeleteFile(filePath);
            writing.Dispose();
            ShowState(hwnd, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenCaptureInfoWindow_CheckTheLogForMoreInformation);
            return;
        }
        _recording = new Recording(recorder, game, hwnd, filePath, Stopwatch.GetTimestamp(), writing);
        _logger.LogInformation("Screen recording started: {File}, {Width}x{Height} @ {Fps}, {Bitrate} bps, encoder {Encoder} (hardware: {Hardware}), game audio {Audio} (game only: {GameOnly}), microphone {Microphone}, {Hdr}",
            filePath, recorder.OutputWidth, recorder.OutputHeight, recorder.Fps, recorder.Bitrate, recorder.EncoderName, recorder.IsHardwareEncoder, recorder.HasGameAudio, recorder.IsProcessAudio, recorder.HasMicrophone, recorder.Hdr?.ToString() ?? "SDR display");
        if (recorder.HdrError is Exception hdrError)
        {
            _logger.LogWarning(hdrError, "Cannot convert HDR to SDR.");
        }
        if (recorder.GameAudioError is Exception audioError)
        {
            _logger.LogWarning(audioError, "Cannot capture the sound of {Name} only.", game.Name);
        }
        if (recorder.MicrophoneError is Exception microphoneError)
        {
            _logger.LogWarning(microphoneError, "Cannot capture the microphone.");
        }
        StartWatching();
        ShowState(hwnd, HotkeyInfoState.Recording, Lang.ScreenRecord_RecordingStarted, GetStartedMessage(recorder, byGamepad));
    }


    /// <summary>
    /// 开始录制的说明：怎么停止，以及声音与设置不符时的提醒。录到系统全部声音时必须说明，里面可能有语音聊天。
    /// </summary>
    /// <param name="recorder">录制器。</param>
    /// <param name="byGamepad">是否由手柄按键触发。</param>
    private static string GetStartedMessage(WindowRecorder recorder, bool byGamepad)
    {
        string message;
        if (byGamepad)
        {
            message = Lang.ScreenRecord_RepeatOnControllerToStop;
        }
        else if (HotkeyManager.ScreenRecord.IsRegistered)
        {
            message = string.Format(Lang.ScreenRecord_Press0ToStop, HotkeyManager.GetHotkeyText(HotkeyManager.ScreenRecord.Id));
        }
        else
        {
            // 快捷键用不了时，只会是从托盘菜单开始的
            message = Lang.ScreenRecord_StopInTrayMenu;
        }
        if (AppConfig.ScreenRecordAudio && !recorder.HasGameAudio)
        {
            message += $"\n{Lang.ScreenRecord_SoundIsNotRecorded}";
        }
        else if (AppConfig.ScreenRecordAudio && !recorder.IsProcessAudio)
        {
            message += $"\n{Lang.ScreenRecord_AllSystemSoundsAreRecorded}";
        }
        if (AppConfig.ScreenRecordMicrophone && !recorder.HasMicrophone)
        {
            message += $"\n{Lang.ScreenRecord_MicrophoneIsNotRecorded}";
        }
        return message;
    }


    /// <summary>停止录制，写完文件并提示结果。</summary>
    /// <param name="reason">停止原因，只用于日志。</param>
    private static async Task StopAsync(string reason)
    {
        if (_recording is not Recording recording)
        {
            return;
        }
        _recording = null;
        StopWatching();
        WindowRecorder recorder = recording.Recorder;
        WindowRecorderStatistics statistics = default;
        Exception? error = null;
        _finishTask = Task.Run(() =>
        {
            try
            {
                statistics = recorder.Stop();
            }
            catch (Exception ex)
            {
                error = ex;
                statistics = recorder.GetStatistics();
            }
            finally
            {
                recorder.Dispose();
            }
        });
        await _finishTask;
        recording.Writing.Dispose();
        error = recorder.Error ?? error;
        _logger.LogInformation("Screen recording stopped by {Reason}: {File}, {Duration:F2} s, written {Written} of {Arrived} frames, dropped {Dropped}, max frame gap {Gap:F0} ms",
            reason, recording.FilePath, statistics.Duration.TotalSeconds, statistics.FramesWritten, statistics.FramesArrived, statistics.FramesDropped, statistics.MaxFrameGapMs);

        if (statistics.FramesWritten == 0)
        {
            _logger.LogError(error, "Screen recording has no frame.");
            DeleteFile(recording.FilePath);
            ShowState(recording.GameWindow, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenCaptureInfoWindow_CheckTheLogForMoreInformation);
        }
        else if (error is not null)
        {
            _logger.LogError(error, "Screen recording is interrupted.");
            ShowState(recording.GameWindow, HotkeyInfoState.Error, Lang.ScreenRecord_RecordingFailed, Lang.ScreenRecord_RecordedPartIsKept, () => OpenInFolder(recording.FilePath));
            WeakReferenceMessenger.Default.Send(new ScreenRecordSavedMessage(recording.FilePath));
        }
        else
        {
            ShowSaved(recording.GameWindow, recording.FilePath, statistics.Duration);
        }
    }


    /// <summary>提示录像已保存，并通知截图页。</summary>
    /// <param name="gameWindow">游戏窗口。</param>
    /// <param name="filePath">录像文件。</param>
    /// <param name="duration">时长。</param>
    public static void ShowSaved(nint gameWindow, string filePath, TimeSpan duration)
    {
        string message = $"{FormatDuration(duration)}  ·  {InstalledGameItem.FormatSize(new FileInfo(filePath).Length)}";
        ShowState(gameWindow, HotkeyInfoState.Success, Lang.ScreenRecord_RecordingSaved, message, () => OpenInFolder(filePath));
        WeakReferenceMessenger.Default.Send(new ScreenRecordSavedMessage(filePath));
    }


    private static async void StopIfRecording(string reason)
    {
        if (_recording is null || _isBusy)
        {
            return;
        }
        _isBusy = true;
        try
        {
            await StopAsync(reason);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stop screen recording by {Reason}", reason);
        }
        finally
        {
            _isBusy = false;
        }
    }


    /// <summary>录制期间定时检查：窗口没了或写入出错就停止，不等用户按快捷键；同时更新录制中标识。</summary>
    private static void StartWatching()
    {
        if (_watchTimer is null)
        {
            _watchTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            // 一秒两次，标识上的秒数才不会偶尔跳过一秒
            _watchTimer.Interval = TimeSpan.FromSeconds(0.5);
            _watchTimer.Tick += (_, _) =>
            {
                if (_recording?.Recorder.Error is not null)
                {
                    StopIfRecording("error");
                }
                else if (_recording is not null && !User32.IsWindow(_recording.GameWindow))
                {
                    StopIfRecording("game exit");
                }
                else
                {
                    if (_recording is not null)
                    {
                        UpdateHdrDisplay(_recording.Recorder, _recording.Game, _recording.GameWindow);
                    }
                    UpdateIndicator();
                }
            };
        }
        _watchTimer.Start();
        UpdateIndicator();
    }


    private static void StopWatching()
    {
        _watchTimer?.Stop();
        _indicatorWindow?.HideIndicator();
    }


    private static void UpdateIndicator()
    {
        if (_recording is not Recording recording)
        {
            return;
        }
        if (!AppConfig.ScreenRecordShowIndicator)
        {
            // 录制中途关掉设置时也要立即消失
            _indicatorWindow?.HideIndicator();
            return;
        }
        if (_indicatorWindow?.AppWindow is null)
        {
            _indicatorWindow = new RecordingIndicatorWindow();
        }
        _indicatorWindow.Update(recording.GameWindow, FormatDuration(Stopwatch.GetElapsedTime(recording.StartTimestamp)), recording.Recorder.HasMicrophone);
    }


    /// <summary>去掉窗口边框和标题栏，只录客户区；全屏时返回 null 表示整幅画面。</summary>
    private static RectInt32? GetClientArea(nint hwnd, SizeInt32 contentSize)
    {
        return ScreenCaptureService.TryClipClient(hwnd, contentSize, out Rect rect)
            ? new RectInt32((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height)
            : null;
    }


    public static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1 ? $"{(int)duration.TotalHours}:{duration:mm\\:ss}" : $"{duration:mm\\:ss}";
    }


    public static void DeleteFile(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Delete empty recording {File}", filePath);
        }
    }


    /// <summary>打开所在文件夹并选中录像。</summary>
    public static async void OpenInFolder(string filePath)
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(filePath);
            var options = new FolderLauncherOptions();
            options.ItemsToSelect.Add(file);
            await Launcher.LaunchFolderAsync(await file.GetParentAsync(), options);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Open recording {File}", filePath);
        }
    }


    /// <summary>
    /// 显示提示窗；窗口滑出隐藏后不关闭，下次直接复用。只录游戏窗口，提示窗不会出现在录像里。
    /// </summary>
    public static void ShowState(nint gameWindow, HotkeyInfoState state, string title, string? message, Action? openAction = null)
    {
        if (_infoWindow?.AppWindow is null)
        {
            _infoWindow = new HotkeyInfoWindow();
        }
        _infoWindow.ShowState(gameWindow, state, title, message, openAction);
    }


}


/// <summary>录像已写完，可以显示在截图页了。</summary>
/// <param name="FilePath">录像文件。</param>
internal sealed record ScreenRecordSavedMessage(string FilePath);

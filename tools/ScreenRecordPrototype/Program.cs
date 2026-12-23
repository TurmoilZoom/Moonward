using Starward.Features.ScreenRecord;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.UI;

// 录屏原型的命令行入口，用法见 PrintUsage。

Console.OutputEncoding = System.Text.Encoding.UTF8;

string? processName = null, output = null;
nint hwnd = 0;
int fps = 60, seconds = 30;
uint bitrate = 0;
bool captureOnly = false, noAudio = false, systemAudio = false, microphone = false;
int replaySeconds = 0;
TimeSpan? captureInterval = TimeSpan.FromMilliseconds(1);

for (int i = 0; i < args.Length; i++)
{
    string Next() => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} 缺少参数值");
    switch (args[i])
    {
        case "--process": processName = Path.GetFileNameWithoutExtension(Next()); break;
        case "--hwnd": hwnd = nint.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--fps": fps = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--seconds": seconds = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--bitrate": bitrate = (uint)(double.Parse(Next(), CultureInfo.InvariantCulture) * 1_000_000); break;
        case "--out": output = Path.GetFullPath(Next()); break;
        case "--no-audio": noAudio = true; break;
        case "--system-audio": systemAudio = true; break;
        case "--microphone": microphone = true; break;
        case "--replay": replaySeconds = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--capture-only": captureOnly = true; break;
        case "--capture-interval":
            double ms = double.Parse(Next(), CultureInfo.InvariantCulture);
            captureInterval = ms > 0 ? TimeSpan.FromMilliseconds(ms) : null;
            break;
        default: PrintUsage(); return 1;
    }
}

if (!GraphicsCaptureSession.IsSupported())
{
    Console.WriteLine("当前系统不支持屏幕捕获。");
    return 1;
}

if (hwnd == 0)
{
    (hwnd, string? name) = FindWindow(processName);
    if (hwnd == 0)
    {
        Console.WriteLine(processName is null ? "没有找到正在运行的游戏，请先启动游戏，或用 --process 指定进程名。" : $"没有找到进程 {processName} 的窗口。");
        return 1;
    }
    Console.WriteLine($"录制目标：{name}");
}
if (NativeMethods.IsIconic(hwnd))
{
    Console.WriteLine("窗口已最小化，没有画面可录，请先恢复窗口。");
    return 1;
}

output ??= Path.Combine(AppContext.BaseDirectory, "recordings", $"record_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);

GraphicsCaptureItem item = GraphicsCaptureItem.TryCreateFromWindowId(new WindowId((ulong)hwnd));
using ReplayBuffer? replay = replaySeconds > 0 ? new ReplayBuffer(TimeSpan.FromSeconds(replaySeconds)) : null;
var options = new WindowRecorderOptions
{
    Fps = fps,
    AudioProcessId = noAudio ? null : NativeMethods.GetWindowProcessId(hwnd),
    ForceSystemAudio = systemAudio,
    Microphone = microphone,
    Bitrate = bitrate,
    CaptureOnly = captureOnly,
    MinCaptureInterval = captureInterval,
    SourceRectProvider = size => NativeMethods.GetClientArea(hwnd, size),
};
using WindowRecorder recorder = replay is null ? new(item, output, options) : new(item, replay, options);

using var stop = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };

using Process self = Process.GetCurrentProcess();
long startTime = Stopwatch.GetTimestamp();
try
{
    recorder.Start();
}
catch (Exception ex)
{
    Console.WriteLine(NativeMethods.IsWindow(hwnd) ? $"无法开始录制：{ex}" : "窗口在开始录制前已关闭。");
    return 2;
}
double startMs = Stopwatch.GetElapsedTime(startTime).TotalMilliseconds;
Console.WriteLine(captureOnly
    ? $"只捕获不编码：{recorder.OutputWidth}x{recorder.OutputHeight} @ {fps}"
    : $"编码器：{recorder.EncoderName}（{(recorder.IsHardwareEncoder ? "硬件" : "软件")}），{recorder.OutputWidth}x{recorder.OutputHeight} @ {fps}，{recorder.Bitrate / 1_000_000.0:F1} Mbps");
if (!captureOnly && !noAudio)
{
    Console.WriteLine(recorder.HasGameAudio ? $"声音：{(recorder.IsProcessAudio ? "只录游戏" : "整个系统")}" : $"没有录到声音：{recorder.GameAudioError?.Message}");
}
if (microphone)
{
    Console.WriteLine(recorder.HasMicrophone ? "麦克风：已录制" : $"没有录到麦克风：{recorder.MicrophoneError?.Message}");
}
Console.WriteLine($"录制 {seconds} 秒，按 Ctrl+C 提前结束。");

TimeSpan cpuStart = self.TotalProcessorTime;
long wallStart = Stopwatch.GetTimestamp();
WindowRecorderStatistics last = default;
for (int s = 1; s <= seconds && !stop.IsSet && recorder.Error is null; s++)
{
    stop.Wait(TimeSpan.FromSeconds(1));
    WindowRecorderStatistics now = recorder.GetStatistics();
    Console.WriteLine($"{s,4}s  到达 {now.FramesArrived - last.FramesArrived,4}  写入 {now.FramesWritten - last.FramesWritten,4}  丢弃 {now.FramesDropped - last.FramesDropped,3}"
        + (replay is null ? "" : $"  缓冲 {replay.Size / 1048576.0,6:F1} MB，画面 {(replay.VideoTime - now.Duration).TotalMilliseconds,7:F1} ms"));
    last = now;
    if (!NativeMethods.IsWindow(hwnd))
    {
        Console.WriteLine("窗口已关闭，结束录制。");
        break;
    }
}
self.Refresh();
double wall = Stopwatch.GetElapsedTime(wallStart).TotalSeconds;
double cpu = (self.TotalProcessorTime - cpuStart).TotalSeconds;
double memoryMB = self.PrivateMemorySize64 / 1048576.0;

if (replay is not null)
{
    replay.WaitForVideoTime(recorder.GetStatistics().Duration, TimeSpan.FromSeconds(3));
    long saveStart = Stopwatch.GetTimestamp();
    using FileStream file = File.Create(output);
    TimeSpan saved = replay.Save(file);
    Console.WriteLine($"保存回放 {saved.TotalSeconds:F2} 秒，用时 {Stopwatch.GetElapsedTime(saveStart).TotalMilliseconds:F0} ms");
}

long stopStart = Stopwatch.GetTimestamp();
WindowRecorderStatistics result = recorder.Stop();
double stopMs = Stopwatch.GetElapsedTime(stopStart).TotalMilliseconds;

Console.WriteLine();
if (recorder.Error is not null)
{
    Console.WriteLine($"录制出错：{recorder.Error}");
}
Console.WriteLine($"首末帧间隔 {result.Duration.TotalSeconds:F2} 秒，到达 {result.FramesArrived} 帧，写入 {result.FramesWritten} 帧（平均 {(result.FramesWritten - 1) / Math.Max(result.Duration.TotalSeconds, 0.001):F2} fps），丢弃 {result.FramesDropped} 帧");
Console.WriteLine($"单帧处理 平均 {result.AverageProcessMs:F3} ms，最大 {result.MaxProcessMs:F2} ms；最大帧间隔 {result.MaxFrameGapMs:F1} ms");
Console.WriteLine($"CPU 占用 {cpu / wall * 100:F2}% 单核，私有内存 {memoryMB:F0} MB，启动 {startMs:F0} ms，收尾 {stopMs:F0} ms");
if (!captureOnly && File.Exists(output))
{
    Console.WriteLine($"文件 {new FileInfo(output).Length / 1048576.0:F1} MB：{output}");
}
return recorder.Error is null ? 0 : 2;


static (nint Hwnd, string? Name) FindWindow(string? processName)
{
    // 与 GameLauncherService.GetGameExeName 一致
    string[] names = processName is null ? ["YuanShen", "GenshinImpact", "StarRail", "BH3", "ZenlessZoneZero", "PetitPlanet"] : [processName];
    foreach (Process process in names.SelectMany(Process.GetProcessesByName))
    {
        using (process)
        {
            if (process.MainWindowHandle != 0)
            {
                return (process.MainWindowHandle, process.ProcessName);
            }
        }
    }
    return default;
}


static void PrintUsage()
{
    Console.WriteLine("""
        录屏原型

        不带参数：自动查找正在运行的米哈游游戏并录制 30 秒

          --process <名称>     录制指定进程的主窗口
          --hwnd <句柄>        录制指定窗口（十进制）
          --seconds <秒>       录制时长，默认 30
          --fps <帧率>         默认 60
          --bitrate <Mbps>     默认按分辨率和帧率估算
          --out <文件.mp4>     输出文件
          --no-audio           不录声音
          --system-audio       录制整个系统的声音，而不是只录游戏
          --microphone         同时录制麦克风
          --replay <秒>        录到内存，结束时只保存最后这么多秒
          --capture-only       只捕获不编码，用于对比开销
          --capture-interval <ms>  系统两次送帧的最小间隔，默认 1，0 表示用系统默认值
        """);
}


internal static partial class NativeMethods
{

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    public static uint GetWindowProcessId(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint processId);
        return processId;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint hwnd, out ScreenRecordInterop.RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreen(nint hwnd, ref POINT point);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out ScreenRecordInterop.RECT rect, int size);


    /// <summary>
    /// 客户区在捕获画面中的位置。算法与 <c>ScreenCaptureService.TryClipClient</c> 相同，搬进主项目后直接用那一份。
    /// </summary>
    /// <returns>捕获画面就是客户区、或取不到窗口信息时返回 null。</returns>
    public static RectInt32? GetClientArea(nint hwnd, SizeInt32 contentSize)
    {
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        if (!GetClientRect(hwnd, out var client) || client.Width <= 0 || client.Height <= 0)
        {
            return null;
        }
        if (client.Width == contentSize.Width && client.Height == contentSize.Height)
        {
            return null;
        }
        POINT origin = default;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var window, Marshal.SizeOf<ScreenRecordInterop.RECT>()) != 0 || !ClientToScreen(hwnd, ref origin))
        {
            return null;
        }
        int left = Math.Max(0, origin.X - window.Left);
        int top = Math.Max(0, origin.Y - window.Top);
        return new RectInt32(left, top, Math.Min(contentSize.Width - left, client.Width), Math.Min(contentSize.Height - top, client.Height));
    }

}

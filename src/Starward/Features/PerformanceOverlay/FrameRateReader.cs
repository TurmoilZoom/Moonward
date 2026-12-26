using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using static Starward.Features.PerformanceOverlay.EventTraceInterop;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用 Windows 的事件跟踪（ETW）读取游戏的帧率：游戏每提交一帧，系统的 dxgi.dll 就会写一条事件，不用接触游戏进程。
/// 需要权限，见 <see cref="FrameRateAccess"/>。
/// </summary>
/// <remarks>不是线程安全的，由 <see cref="PerformanceSampler"/> 加锁调用；事件在另外的线程上送达。</remarks>
internal sealed unsafe class FrameRateReader : IDisposable
{

    /// <summary>会话名称的开头，后面是进程号和序号。各实例的名称不同，安装版和调试版同时运行也不会互相停掉。</summary>
    private const string SessionNamePrefix = "Moonward_FrameRate_";

    /// <summary>Microsoft-Windows-DXGI。</summary>
    private static readonly Guid DxgiProvider = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");

    /// <summary>与提交画面有关的事件。</summary>
    private const ulong PresentKeyword = 0x2;

    /// <summary>开始执行 Present。</summary>
    private const ushort PresentStart = 42;

    /// <summary>开始执行 PresentMultiplaneOverlay，数据的开头与 <see cref="PresentStart"/> 相同。</summary>
    private const ushort PresentMultiplaneOverlayStart = 55;

    /// <summary>只是询问窗口能不能显示，没有提交画面。</summary>
    private const uint DXGI_PRESENT_TEST = 1;

    /// <summary>隔多久让系统送出一次事件（毫秒）。系统自己最快一秒送一次，读数会晚一两秒。</summary>
    private const int FlushInterval = 250;

    /// <summary>出错后隔多久再试（毫秒）。</summary>
    private const int RetryDelay = 30_000;

    private const uint ERROR_MORE_DATA = 234;

    private static readonly ILogger<FrameRateReader> _logger = AppConfig.GetLogger<FrameRateReader>();

    /// <summary>本进程正在运行的会话。会话不随进程结束，退出前要全部停掉。</summary>
    private static readonly HashSet<string> _activeSessions = [];

    private static int _sessionCount;

    private static bool _isExiting;

    private readonly Lock _calculatorLock = new();

    private readonly FrameRateCalculator _calculator = new(Stopwatch.Frequency);

    private Session? _session;

    /// <summary>正在读取哪个进程。</summary>
    private volatile int _pid;

    private long _nextStartTime;


    /// <summary>一次事件跟踪。</summary>
    private sealed class Session(string name, ulong id)
    {
        public string Name => name;

        public ulong Id => id;

        /// <summary>已经停止，可能是被别的程序停掉的。</summary>
        public volatile bool IsEnded;

        public Timer? FlushTimer;
    }


    /// <summary>
    /// 读取一个进程的帧率。第一次调用时开始跟踪，过一会儿才有结果。
    /// </summary>
    /// <param name="pid">游戏的进程号，为 0 时停止跟踪。</param>
    /// <returns>平均帧率和 1% Low，还没有结果、没有权限或该进程不提交画面时为 null。</returns>
    public (double? Average, double? Low) Read(int pid)
    {
        if (pid == 0)
        {
            Stop();
            return default;
        }
        if (_session?.IsEnded is true)
        {
            _logger.LogWarning("Frame rate session was stopped unexpectedly.");
            Stop();
            _nextStartTime = Environment.TickCount64 + RetryDelay;
        }
        if (_session is null && !(FrameRateAccess.IsGranted && Environment.TickCount64 >= _nextStartTime && Start()))
        {
            return default;
        }
        if (_pid != pid && !SetProcess(pid))
        {
            return default;
        }
        lock (_calculatorLock)
        {
            return _calculator.Get(Stopwatch.GetTimestamp());
        }
    }


    /// <summary>重新开始统计。中断过采样后，不能把中间那段当成很长的一帧。</summary>
    public void Reset()
    {
        lock (_calculatorLock)
        {
            _calculator.Clear();
        }
    }


    public void Dispose() => Stop();


    private bool Start()
    {
        StopLeftoverSessions();
        string name = $"{SessionNamePrefix}{Environment.ProcessId}_{Interlocked.Increment(ref _sessionCount)}";
        ulong id;
        lock (_activeSessions)
        {
            if (_isExiting)
            {
                return false;
            }
            EVENT_TRACE_PROPERTIES* properties = CreateProperties();
            uint error = StartTrace(out id, name, properties);
            NativeMemory.Free(properties);
            if (error != ERROR_SUCCESS)
            {
                return OnFailed("start session", error);
            }
            _activeSessions.Add(name);
        }
        _session = new Session(name, id);
        if (!StartConsumer(_session))
        {
            return OnFailed("open session", (uint)Marshal.GetLastPInvokeError());
        }
        _session.FlushTimer = new Timer(_ => Control(name, EVENT_TRACE_CONTROL_FLUSH), null, FlushInterval, FlushInterval);
        _logger.LogInformation("Frame rate session started: {name}", name);
        return true;
    }


    private bool OnFailed(string action, uint error)
    {
        _logger.LogWarning("Failed to {action} for frame rate: {error}", action, error);
        Stop();
        _nextStartTime = Environment.TickCount64 + RetryDelay;
        return false;
    }


    /// <summary>只跟踪指定的进程，其他程序不受影响。进程必须已经在运行。</summary>
    private bool SetProcess(int pid)
    {
        _pid = 0;
        Reset();
        ushort* eventIds = stackalloc ushort[4];
        // EVENT_FILTER_EVENT_ID：是否只要列出的事件（BOOLEAN，后面一个字节保留）、数量、事件编号
        eventIds[0] = 1;
        eventIds[1] = 2;
        eventIds[2] = PresentStart;
        eventIds[3] = PresentMultiplaneOverlayStart;
        EVENT_FILTER_DESCRIPTOR* filters = stackalloc EVENT_FILTER_DESCRIPTOR[2];
        filters[0] = new EVENT_FILTER_DESCRIPTOR { Ptr = (ulong)eventIds, Size = 4 * sizeof(ushort), Type = EVENT_FILTER_TYPE_EVENT_ID };
        filters[1] = new EVENT_FILTER_DESCRIPTOR { Ptr = (ulong)&pid, Size = sizeof(int), Type = EVENT_FILTER_TYPE_PID };
        var parameters = new ENABLE_TRACE_PARAMETERS { Version = ENABLE_TRACE_PARAMETERS_VERSION_2, EnableFilterDesc = filters, FilterDescCount = 2 };
        uint error = EnableTraceEx2(_session!.Id, DxgiProvider, EVENT_CONTROL_CODE_ENABLE_PROVIDER, 0, PresentKeyword, 0, 0, &parameters);
        if (error != ERROR_SUCCESS)
        {
            return OnFailed("enable provider", error);
        }
        _pid = pid;
        return true;
    }


    /// <summary>打开会话并在单独的线程上接收事件，会话停止后线程自己结束。</summary>
    private bool StartConsumer(Session session)
    {
        var logfile = (EVENT_TRACE_LOGFILE*)NativeMemory.AllocZeroed((nuint)sizeof(EVENT_TRACE_LOGFILE));
        nint name = Marshal.StringToHGlobalUni(session.Name);
        GCHandle self = GCHandle.Alloc(this);
        logfile->LoggerName = name;
        // 时间戳保持 QueryPerformanceCounter 的原始值，与 Stopwatch 一致
        logfile->ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_RAW_TIMESTAMP | PROCESS_TRACE_MODE_EVENT_RECORD;
        logfile->EventRecordCallback = &OnEvent;
        logfile->Context = GCHandle.ToIntPtr(self);
        ulong handle = OpenTrace(logfile);
        if (handle == INVALID_PROCESSTRACE_HANDLE)
        {
            Free();
            return false;
        }
        new Thread(() =>
        {
            ulong trace = handle;
            ProcessTrace(&trace, 1, 0, 0);
            CloseTrace(trace);
            session.IsEnded = true;
            Free();
        })
        {
            IsBackground = true,
            Name = "Frame rate",
        }.Start();
        return true;

        void Free()
        {
            self.Free();
            Marshal.FreeHGlobal(name);
            NativeMemory.Free(logfile);
        }
    }


    [UnmanagedCallersOnly]
    private static void OnEvent(EVENT_RECORD* record)
    {
        if (record->Id is not (PresentStart or PresentMultiplaneOverlayStart) || GCHandle.FromIntPtr(record->UserContext).Target is not FrameRateReader reader || record->ProcessId != (uint)reader._pid)
        {
            return;
        }
        // 数据依次是交换链的指针、标志、垂直同步间隔，指针的长度取决于游戏是 32 位还是 64 位
        bool is32Bit = (record->Flags & EVENT_HEADER_FLAG_32_BIT_HEADER) != 0;
        int pointerSize = is32Bit ? sizeof(uint) : sizeof(ulong);
        if (record->UserDataLength < pointerSize + sizeof(uint))
        {
            return;
        }
        ulong swapChain = is32Bit ? *(uint*)record->UserData : *(ulong*)record->UserData;
        uint flags = *(uint*)(record->UserData + pointerSize);
        if ((flags & DXGI_PRESENT_TEST) != 0)
        {
            return;
        }
        lock (reader._calculatorLock)
        {
            reader._calculator.Add(swapChain, record->TimeStamp);
        }
    }


    private void Stop()
    {
        _pid = 0;
        if (_session is Session session)
        {
            _session = null;
            session.FlushTimer?.Dispose();
            StopSession(session.Name);
        }
        Reset();
    }


    private static void StopSession(string name)
    {
        lock (_activeSessions)
        {
            if (_activeSessions.Remove(name))
            {
                Control(name, EVENT_TRACE_CONTROL_STOP);
            }
        }
    }


    /// <summary>本软件退出前停掉所有会话，此后不再开始新的。只向系统发出停止命令，很快返回。</summary>
    public static void StopOnExit()
    {
        lock (_activeSessions)
        {
            _isExiting = true;
            foreach (string name in _activeSessions)
            {
                Control(name, EVENT_TRACE_CONTROL_STOP);
            }
            _activeSessions.Clear();
        }
    }


    /// <summary>停掉以前异常退出时留下的会话。系统最多同时有 64 个会话，不能越积越多。</summary>
    private static void StopLeftoverSessions()
    {
        const int maxCount = 64;
        EVENT_TRACE_PROPERTIES** sessions = stackalloc EVENT_TRACE_PROPERTIES*[maxCount];
        for (int i = 0; i < maxCount; i++)
        {
            sessions[i] = CreateProperties();
        }
        try
        {
            if (QueryAllTraces(sessions, maxCount, out uint count) is not (ERROR_SUCCESS or ERROR_MORE_DATA))
            {
                return;
            }
            for (int i = 0; i < Math.Min(count, maxCount); i++)
            {
                string name = new((char*)((byte*)sessions[i] + sessions[i]->LoggerNameOffset));
                if (name.StartsWith(SessionNamePrefix, StringComparison.Ordinal) && int.TryParse(name[SessionNamePrefix.Length..].Split('_')[0], out int pid) && !IsMoonwardRunning(pid))
                {
                    _logger.LogInformation("Stop leftover frame rate session: {name}", name);
                    Control(name, EVENT_TRACE_CONTROL_STOP);
                }
            }
        }
        finally
        {
            for (int i = 0; i < maxCount; i++)
            {
                NativeMemory.Free(sessions[i]);
            }
        }
    }


    /// <summary>进程号可能已经分给了别的程序，所以还要看名称。</summary>
    private static bool IsMoonwardRunning(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            using Process current = Process.GetCurrentProcess();
            return process.ProcessName == current.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }


    private static void Control(string name, uint controlCode)
    {
        EVENT_TRACE_PROPERTIES* properties = CreateProperties();
        ControlTrace(0, name, properties, controlCode);
        NativeMemory.Free(properties);
    }


    /// <summary>会话的参数，后面留出两个名称的位置。用完要释放。</summary>
    private static EVENT_TRACE_PROPERTIES* CreateProperties()
    {
        const int nameSize = 1024 * sizeof(char);
        int size = sizeof(EVENT_TRACE_PROPERTIES) + nameSize * 2;
        var properties = (EVENT_TRACE_PROPERTIES*)NativeMemory.AllocZeroed((nuint)size);
        properties->WnodeBufferSize = (uint)size;
        properties->WnodeClientContext = 1;
        properties->WnodeFlags = WNODE_FLAG_TRACED_GUID;
        properties->BufferSize = 64;
        properties->LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
        properties->FlushTimer = 1;
        properties->LoggerNameOffset = (uint)sizeof(EVENT_TRACE_PROPERTIES);
        properties->LogFileNameOffset = (uint)(sizeof(EVENT_TRACE_PROPERTIES) + nameSize);
        return properties;
    }

}

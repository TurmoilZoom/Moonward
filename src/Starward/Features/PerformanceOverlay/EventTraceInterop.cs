using System;
using System.Runtime.InteropServices;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// Windows 事件跟踪（ETW）的接口声明，只包含 <see cref="FrameRateReader"/> 用到的部分。结构与 evntrace.h、evntcons.h、evntprov.h 一致。
/// </summary>
internal static unsafe partial class EventTraceInterop
{

    public const uint ERROR_SUCCESS = 0;
    public const uint ERROR_ACCESS_DENIED = 5;

    public const uint WNODE_FLAG_TRACED_GUID = 0x00020000;
    public const uint EVENT_TRACE_REAL_TIME_MODE = 0x00000100;

    public const uint EVENT_TRACE_CONTROL_STOP = 1;
    public const uint EVENT_TRACE_CONTROL_FLUSH = 3;

    public const uint EVENT_CONTROL_CODE_ENABLE_PROVIDER = 1;
    public const uint ENABLE_TRACE_PARAMETERS_VERSION_2 = 2;
    public const uint EVENT_FILTER_TYPE_PID = 0x80000004;
    public const uint EVENT_FILTER_TYPE_EVENT_ID = 0x80000200;

    public const uint PROCESS_TRACE_MODE_REAL_TIME = 0x00000100;
    public const uint PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x00001000;
    public const uint PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;

    public const ushort EVENT_HEADER_FLAG_32_BIT_HEADER = 0x0020;

    /// <summary><see cref="OpenTrace"/> 失败时的返回值。</summary>
    public const ulong INVALID_PROCESSTRACE_HANDLE = ulong.MaxValue;


    [LibraryImport("advapi32.dll", EntryPoint = "StartTraceW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint StartTrace(out ulong traceId, string instanceName, EVENT_TRACE_PROPERTIES* properties);

    [LibraryImport("advapi32.dll", EntryPoint = "ControlTraceW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint ControlTrace(ulong traceId, string instanceName, EVENT_TRACE_PROPERTIES* properties, uint controlCode);

    [LibraryImport("advapi32.dll", EntryPoint = "QueryAllTracesW")]
    public static partial uint QueryAllTraces(EVENT_TRACE_PROPERTIES** properties, uint count, out uint loggerCount);

    [LibraryImport("advapi32.dll")]
    public static partial uint EnableTraceEx2(ulong traceId, in Guid providerId, uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, ENABLE_TRACE_PARAMETERS* parameters);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)]
    public static partial ulong OpenTrace(EVENT_TRACE_LOGFILE* logfile);

    [LibraryImport("advapi32.dll")]
    public static partial uint ProcessTrace(ulong* handles, uint count, nint startTime, nint endTime);

    [LibraryImport("advapi32.dll")]
    public static partial uint CloseTrace(ulong handle);


    [StructLayout(LayoutKind.Sequential)]
    public struct EVENT_TRACE_PROPERTIES
    {
        public uint WnodeBufferSize;
        public uint WnodeProviderId;
        public ulong WnodeHistoricalContext;
        public long WnodeTimeStamp;
        public Guid WnodeGuid;
        /// <summary>时间戳的来源，1 为 QueryPerformanceCounter。</summary>
        public uint WnodeClientContext;
        public uint WnodeFlags;
        /// <summary>每个缓冲区的大小（KB）。</summary>
        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        /// <summary>隔多久送出一次没装满的缓冲区（秒），最小为 1。</summary>
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public nint LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct ENABLE_TRACE_PARAMETERS
    {
        public uint Version;
        public uint EnableProperty;
        public uint ControlFlags;
        public Guid SourceId;
        public EVENT_FILTER_DESCRIPTOR* EnableFilterDesc;
        public uint FilterDescCount;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct EVENT_FILTER_DESCRIPTOR
    {
        public ulong Ptr;
        public uint Size;
        public uint Type;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct EVENT_TRACE_LOGFILE
    {
        public nint LogFileName;
        public nint LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public EVENT_TRACE CurrentEvent;
        public TRACE_LOGFILE_HEADER LogfileHeader;
        public nint BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public delegate* unmanaged<EVENT_RECORD*, void> EventRecordCallback;
        public uint IsKernelTrace;
        public nint Context;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct EVENT_TRACE
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public uint Version;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public ulong ProcessorTime;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public nint MofData;
        public uint MofLength;
        public uint ClientContext;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct TRACE_LOGFILE_HEADER
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public Guid LogInstanceGuid;
        public nint LoggerName;
        public nint LogFileName;
        /// <summary>TIME_ZONE_INFORMATION。</summary>
        public fixed byte TimeZone[172];
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }


    [StructLayout(LayoutKind.Sequential)]
    public struct EVENT_RECORD
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort EventProperty;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
        public ulong ProcessorTime;
        public Guid ActivityId;
        public uint BufferContext;
        public ushort ExtendedDataCount;
        public ushort UserDataLength;
        public nint ExtendedData;
        public byte* UserData;
        public nint UserContext;
    }

}

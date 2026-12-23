using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Interop = Starward.Features.ScreenRecord.AudioCaptureInterop;

namespace Starward.Features.ScreenRecord;

/// <summary>声音来源。</summary>
internal enum AudioCaptureSource
{
    /// <summary>某个进程（含子进程）的声音，不会混进聊天软件和音乐；系统不支持时改录整个系统的声音。</summary>
    Process,

    /// <summary>默认播放设备上的全部声音。</summary>
    System,

    /// <summary>默认麦克风。</summary>
    Microphone,
}


/// <summary>
/// 采集一路声音，输出 48 kHz、16 位、双声道 PCM。
/// </summary>
internal sealed unsafe class AudioCapture : IDisposable
{

    public const int SampleRate = 48000;
    public const int Channels = 2;
    public const int BytesPerFrame = Channels * sizeof(short);

    /// <summary>收到一段声音。</summary>
    /// <param name="data">PCM 数据，只在回调期间有效；静音时为空。</param>
    /// <param name="frames">采样帧数。</param>
    /// <param name="time">第一个采样的时间，QPC 时间，与 <c>Direct3D11CaptureFrame.SystemRelativeTime</c> 同一时基。</param>
    public delegate void DataHandler(ReadOnlySpan<byte> data, int frames, TimeSpan time);

    private readonly AudioCaptureSource _source;
    private readonly uint _processId;
    private readonly DataHandler _onData;
    private readonly Action _onIdle;
    private readonly ManualResetEvent _stopEvent = new(false);
    private readonly AutoResetEvent _dataEvent = new(false);
    private readonly ManualResetEventSlim _started = new();

    private Thread? _thread;
    private Exception? _startError;


    /// <summary>录到的是否只有游戏自己的声音；否则是整个系统的声音。</summary>
    public bool IsProcessOnly { get; private set; }

    /// <summary>采集过程中最近一次错误（如拔掉耳机），会自动重试。</summary>
    public Exception? LastError { get; private set; }


    /// <param name="source">声音来源。</param>
    /// <param name="processId">来源为 <see cref="AudioCaptureSource.Process"/> 时的目标进程。</param>
    /// <param name="onData">收到声音时在采集线程上调用。</param>
    /// <param name="onIdle">每处理完一批、或等待超时后在采集线程上调用：没有声音时系统可能什么都不送，调用方借此补静音。</param>
    public AudioCapture(AudioCaptureSource source, uint processId, DataHandler onData, Action onIdle)
    {
        _source = source;
        _processId = processId;
        _onData = onData;
        _onIdle = onIdle;
    }


    /// <summary>开始采集。</summary>
    /// <exception cref="Exception">没有可用的声音来源。</exception>
    public void Start()
    {
        // 高优先级：缓冲只有几十毫秒，游戏占满 CPU 时线程排不上队就会丢声音
        _thread = new Thread(CaptureThread) { IsBackground = true, Name = $"AudioCapture {_source}", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        _started.Wait();
        if (_startError is not null)
        {
            throw _startError;
        }
    }


    /// <summary>停止采集，返回后不再有回调。不能在回调里调用。</summary>
    public void Stop()
    {
        _stopEvent.Set();
        _thread?.Join();
        _thread = null;
    }


    private void CaptureThread()
    {
        nint client = 0, captureClient = 0;
        try
        {
            try
            {
                Open(out client, out captureClient);
            }
            catch (Exception ex)
            {
                _startError = ex;
                return;
            }
            finally
            {
                _started.Set();
            }

            WaitHandle[] handles = [_stopEvent, _dataEvent];
            while (true)
            {
                int index = WaitHandle.WaitAny(handles, client == 0 ? 1000 : 100);
                if (index == 0)
                {
                    break;
                }
                try
                {
                    if (client == 0)
                    {
                        Open(out client, out captureClient);
                    }
                    ReadPackets(captureClient);
                }
                catch (COMException ex)
                {
                    // 设备被拔掉或切换时会失效，隔一秒重新打开，期间由调用方补静音
                    LastError = ex;
                    ScreenRecordInterop.Release(ref captureClient);
                    ScreenRecordInterop.Release(ref client);
                }
                _onIdle();
            }
        }
        finally
        {
            if (client != 0)
            {
                Interop.StopClient(client);
            }
            ScreenRecordInterop.Release(ref captureClient);
            ScreenRecordInterop.Release(ref client);
        }
    }


    private void Open(out nint client, out nint captureClient)
    {
        if (_source is AudioCaptureSource.Process)
        {
            try
            {
                Open(Interop.ActivateProcessLoopback(_processId), out client, out captureClient);
                IsProcessOnly = true;
                return;
            }
            catch (Exception ex) when (ex is COMException or TimeoutException or EntryPointNotFoundException or NotImplementedException or ArgumentException or InvalidCastException)
            {
                LastError = ex;
            }
        }
        IsProcessOnly = false;
        Open(Interop.ActivateDefaultDevice(_source is AudioCaptureSource.Microphone), out client, out captureClient);
    }


    private void Open(nint newClient, out nint client, out nint captureClient)
    {
        client = 0;
        captureClient = 0;
        try
        {
            const ushort WAVE_FORMAT_PCM = 1;
            var format = new Interop.WAVEFORMATEX
            {
                FormatTag = WAVE_FORMAT_PCM,
                Channels = Channels,
                SamplesPerSec = SampleRate,
                BitsPerSample = 16,
                BlockAlign = BytesPerFrame,
                AvgBytesPerSec = SampleRate * BytesPerFrame,
            };
            uint flags = Interop.AUDCLNT_STREAMFLAGS_EVENTCALLBACK | Interop.AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | Interop.AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
            if (_source is not AudioCaptureSource.Microphone)
            {
                flags |= Interop.AUDCLNT_STREAMFLAGS_LOOPBACK;
            }
            ScreenRecordInterop.ThrowIfFailed(Interop.InitializeShared(newClient, flags, TimeSpan.FromMilliseconds(200), in format));
            ScreenRecordInterop.ThrowIfFailed(Interop.SetEventHandle(newClient, _dataEvent.SafeWaitHandle.DangerousGetHandle()));
            ScreenRecordInterop.ThrowIfFailed(Interop.GetCaptureClient(newClient, out captureClient));
            ScreenRecordInterop.ThrowIfFailed(Interop.StartClient(newClient));
            client = newClient;
        }
        catch
        {
            ScreenRecordInterop.Release(ref captureClient);
            ScreenRecordInterop.Release(ref newClient);
            throw;
        }
    }


    private void ReadPackets(nint captureClient)
    {
        while (true)
        {
            ScreenRecordInterop.ThrowIfFailed(Interop.GetNextPacketSize(captureClient, out uint next));
            if (next == 0)
            {
                return;
            }
            ScreenRecordInterop.ThrowIfFailed(Interop.GetCaptureBuffer(captureClient, out nint data, out uint frames, out uint flags, out _, out ulong qpc));
            try
            {
                bool silent = data == 0 || (flags & Interop.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                bool noTime = qpc == 0 || (flags & Interop.AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) != 0;
                TimeSpan time = noTime ? Stopwatch.GetElapsedTime(0) - TimeSpan.FromSeconds((double)frames / SampleRate) : TimeSpan.FromTicks((long)qpc);
                _onData(silent ? default : new ReadOnlySpan<byte>((void*)data, (int)frames * BytesPerFrame), (int)frames, time);
            }
            finally
            {
                Interop.ReleaseCaptureBuffer(captureClient, frames);
            }
        }
    }


    public void Dispose()
    {
        Stop();
        _stopEvent.Dispose();
        _dataEvent.Dispose();
        _started.Dispose();
    }

}

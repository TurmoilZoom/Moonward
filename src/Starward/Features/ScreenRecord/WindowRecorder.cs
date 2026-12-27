using Starward.Features.Codec;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Interop = Starward.Features.ScreenRecord.ScreenRecordInterop;

namespace Starward.Features.ScreenRecord;

/// <summary>录制参数。</summary>
internal sealed class WindowRecorderOptions
{

    /// <summary>目标帧率，画面太大时会降低，实际值见 <see cref="WindowRecorder.Fps"/>。</summary>
    public int Fps { get; init; } = 60;

    /// <summary>画质，决定估算出的码率。</summary>
    public RecordingQuality Quality { get; init; } = RecordingQuality.Standard;

    /// <summary>平均码率（bit/s），0 表示按分辨率、帧率与 <see cref="Quality"/> 估算。</summary>
    public uint Bitrate { get; init; }

    /// <summary>录制这个进程（含子进程）的声音，null 表示不录游戏声音。</summary>
    public uint? AudioProcessId { get; init; }

    /// <summary>不区分进程，录制整个系统的声音；系统不支持按进程录制时会自动这样做。</summary>
    public bool ForceSystemAudio { get; init; }

    /// <summary>同时录制默认麦克风，与游戏声音混在一起。</summary>
    public bool Microphone { get; init; }

    /// <summary>把鼠标指针录进画面，开始后可用 <see cref="WindowRecorder.CaptureCursor"/> 切换。</summary>
    public bool CaptureCursor { get; init; }

    /// <summary>只捕获不编码，用来区分「捕获」与「编码」各占多少开销。</summary>
    public bool CaptureOnly { get; init; }

    /// <summary>窗口所在显示器的 HDR 参数，null 表示没有开 HDR，开始后可用 <see cref="WindowRecorder.Hdr"/> 更新。</summary>
    public HdrDisplay? Hdr { get; init; }

    /// <summary>
    /// 系统两次送帧的最小间隔（Windows 11 24H2 起支持），null 表示用系统默认值。
    /// <para/>
    /// 必须主动设小：默认值在 180Hz 屏上实测只有 55～58 帧/秒，录不满 60；设成目标间隔的一半则变成 11 ms / 22 ms 交替，画面顿挫。
    /// 设 1 ms 让系统送来每一帧、再由 <see cref="FrameRateLimiter"/> 挑选，节奏最均匀，多出的捕获开销很小。
    /// </summary>
    public TimeSpan? MinCaptureInterval { get; init; } = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// 计算要录制的区域（如去掉窗口边框和标题栏），参数是捕获内容的尺寸，返回 null 表示整幅画面。
    /// 每帧都会调用，不能做耗时操作。
    /// </summary>
    public Func<SizeInt32, RectInt32?>? SourceRectProvider { get; init; }

}


/// <summary>一次录制的统计。</summary>
/// <param name="FramesArrived">系统送来的帧数。</param>
/// <param name="FramesWritten">写入编码器的帧数。</param>
/// <param name="FramesDropped">编码器来不及处理而丢弃的帧数。</param>
/// <param name="AverageProcessMs">每个写入帧在处理线程上的平均耗时。</param>
/// <param name="MaxProcessMs">单帧最大耗时。</param>
/// <param name="MaxFrameGapMs">相邻两个写入帧的最大间隔。</param>
internal readonly record struct WindowRecorderStatistics(int FramesArrived, int FramesWritten, int FramesDropped, double AverageProcessMs, double MaxProcessMs, double MaxFrameGapMs, TimeSpan Duration);


/// <summary>
/// 把一个窗口的画面和声音录成 MP4（H.264 + AAC），写到文件，或写到内存供 <see cref="ReplayBuffer"/> 保留最近一段。
/// <para/>
/// 画面全程留在显存：Windows.Graphics.Capture 的纹理 → D3D11 视频处理器裁剪、缩放并转成 NV12 → 系统的硬件编码器。
/// 只有压缩后的码流会回到内存，因此对游戏的影响主要是显卡上的一次拷贝和一次转换。
/// </summary>
internal sealed unsafe class WindowRecorder : IDisposable
{

    /// <summary>
    /// 同时在途的帧数上限。编码跟不上时宁可丢帧，也不能无限占用显存。
    /// </summary>
    private const uint MaxPendingSamples = 12;

    /// <summary>AAC 码率（字节/秒），系统编码器支持的最高一档，即 192 kbps。</summary>
    public const uint AudioBytesPerSecond = 24000;

    /// <summary>声音最多允许迟到这么久，再晚就先补静音，免得写入器一直攒着画面等声音。</summary>
    private static readonly TimeSpan MaxAudioDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// 写入器给画面轨道用的时间刻度（每秒多少单位）。
    /// 它把每帧的时长各自取整，帧间隔不是整数个单位时误差会一直累加：144 Hz 屏上每小时能差出半秒以上，音画错位。
    /// 因此先把每帧的时间对到刻度上，再由相邻两帧相减得到时长，这样怎么累加都不会偏。
    /// </summary>
    private long TimeScale => Fps * 1000L;

    private readonly WindowRecorderOptions _options;
    private readonly string? _filePath;
    private readonly ReplayStream? _replayStream;
    private readonly GraphicsCaptureItem _item;
    private FrameRateLimiter? _limiter;
    private readonly Lock _lock = new();

    private nint _device, _context, _multithread, _videoDevice, _videoContext;
    private nint _deviceManager, _allocator, _writer;
    private nint _enumerator, _processor;
    private IDirect3DDevice? _winrtDevice;
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;

    /// <summary>取帧、转换和写入都在这个线程上，原因见 <see cref="OnFrameArrived"/>。</summary>
    private Thread? _frameThread;

    /// <summary>有新帧，或要求 <see cref="_frameThread"/> 退出。不主动释放：注销事件后，已经在途的回调仍可能用到它。</summary>
    private readonly AutoResetEvent _frameSignal = new(false);

    /// <summary>
    /// 已转换好、还没交给编码器的最新一帧，等下一帧到达、知道它的真实时长后才写入。
    /// 分段式 MP4 每段最后一帧的时长直接取自样本，后面各段的起始时间由时长累加得出；若填固定的 1/fps，
    /// 帧间隔不均匀时每段都会差几毫秒、越录越偏，最小化时则会丢掉整段空档。
    /// </summary>
    private nint _pendingSample;

    /// <summary>暂存帧的时间，单位见 <see cref="TimeScale"/>。</summary>
    private long _pendingTime;

    /// <summary>编码纹理 → 输出视图。纹理来自固定大小的池子，反复使用，视图没必要每帧重建。</summary>
    private readonly Dictionary<(nint Texture, uint Index), nint> _outputViews = [];

    private AudioCapture? _gameAudio, _microphone;
    private AudioMixer? _mixer;
    private uint _audioStreamIndex;

    private HdrToSdrConverter? _hdrConverter;

    private SizeInt32 _captureSize;
    private DirectXPixelFormat _captureFormat;
    private SizeInt32 _inputSize;
    private int _outputWidth, _outputHeight;
    private uint _streamIndex;

    private bool _running;
    private bool _disposed;
    private TimeSpan? _firstFrameTime;
    private TimeSpan _lastFrameTime;
    private int _arrived, _written, _dropped;
    private long _processTicks, _maxProcessTicks;
    private TimeSpan _maxFrameGap;


    /// <summary>实际使用的编码器名称，开始录制后可用。</summary>
    public string EncoderName { get; private set; } = "";

    /// <summary>编码器是否为硬件编码器。</summary>
    public bool IsHardwareEncoder { get; private set; }

    public int OutputWidth => _outputWidth;

    public int OutputHeight => _outputHeight;

    /// <summary>实际录制的帧率，不超过编码器在这个画面大小下的上限，开始录制后可用。</summary>
    public int Fps { get; private set; }

    public uint Bitrate { get; private set; }

    /// <summary>是否录到游戏声音。没有播放设备等原因取不到时不影响录制，原因见 <see cref="GameAudioError"/>。</summary>
    public bool HasGameAudio => _gameAudio is not null;

    /// <summary>录到的是否只有游戏自己的声音；否则是整个系统的声音。</summary>
    public bool IsProcessAudio => _gameAudio?.IsProcessOnly ?? false;

    /// <summary>采集游戏声音的错误，不影响画面。</summary>
    public Exception? GameAudioError => _gameAudioStartError ?? _gameAudio?.LastError;

    /// <summary>是否录到麦克风。没有麦克风、或系统设置不允许使用时不影响录制，原因见 <see cref="MicrophoneError"/>。</summary>
    public bool HasMicrophone => _microphone is not null;

    /// <summary>采集麦克风的错误，不影响画面和游戏声音。</summary>
    public Exception? MicrophoneError => _microphoneStartError ?? _microphone?.LastError;

    private Exception? _gameAudioStartError, _microphoneStartError;

    /// <summary>
    /// 窗口所在显示器的 HDR 参数，null 表示没有开 HDR。
    /// 录制途中有变化（开关了 HDR、窗口移到别的显示器）时直接更新，不用重新开始。
    /// </summary>
    public HdrDisplay? Hdr
    {
        get; set
        {
            if (field != value)
            {
                lock (_lock)
                {
                    field = value;
                }
            }
        }
    }

    /// <summary>无法转换 HDR 画面的原因。不影响录制，但 HDR 游戏的亮部会过曝。</summary>
    public Exception? HdrError { get; private set; }

    /// <summary>录制过程中发生的第一个错误；发生后不再写入新帧，已写入的部分仍可正常结束。</summary>
    public Exception? Error { get => field ?? _replayStream?.Error; private set; }


    /// <param name="item">要录制的窗口。</param>
    /// <param name="filePath">输出文件，扩展名必须是 .mp4，系统按扩展名选择封装格式。</param>
    /// <param name="options">录制参数。</param>
    public WindowRecorder(GraphicsCaptureItem item, string filePath, WindowRecorderOptions options)
    {
        _item = item;
        _filePath = filePath;
        _options = options;
        CaptureCursor = options.CaptureCursor;
        Hdr = options.Hdr;
    }


    /// <param name="item">要录制的窗口。</param>
    /// <param name="buffer">接收录像，由调用方释放。</param>
    /// <param name="options">录制参数。</param>
    public WindowRecorder(GraphicsCaptureItem item, ReplayBuffer buffer, WindowRecorderOptions options)
    {
        _item = item;
        _replayStream = new ReplayStream(buffer);
        _options = options;
        CaptureCursor = options.CaptureCursor;
        Hdr = options.Hdr;
    }


    /// <summary>开始录制。</summary>
    /// <exception cref="COMException">显卡或编码器初始化失败。</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            CreateDevice();
            _captureSize = _item.Size;
            RectInt32 source = GetSourceRect(_captureSize);
            (_outputWidth, _outputHeight) = RecordingFormat.GetOutputSize(source.Width, source.Height);
            Fps = RecordingFormat.LimitFps(_outputWidth, _outputHeight, _options.Fps);
            _limiter = new FrameRateLimiter(Fps);
            if (!_options.CaptureOnly)
            {
                StartAudio();
                CreateWriter();
                CreateSampleAllocator();
            }
            _running = true;
            StartCapture();
            _frameThread = new Thread(ProcessFrames) { IsBackground = true, Name = "Screen Recorder" };
            _frameThread.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }


    /// <summary>
    /// 停止录制并写完文件，会等待编码器处理完剩余的帧。
    /// 录制的窗口关闭后要由调用方来停止：<see cref="GraphicsCaptureItem.Closed"/> 在没有消息循环的线程上实测不触发，不能依赖。
    /// </summary>
    /// <returns>录制统计。</returns>
    /// <exception cref="COMException">写文件失败。</exception>
    public WindowRecorderStatistics Stop()
    {
        TimeSpan end;
        lock (_lock)
        {
            _running = false;
            // Stopwatch 与 SystemRelativeTime 同为 QPC 时间
            end = Stopwatch.GetElapsedTime(0);
        }
        // 不能持锁停止：处理线程要拿到这把锁才能退出
        StopCapture();
        _gameAudio?.Stop();
        _microphone?.Stop();
        lock (_lock)
        {
            // 最后一帧和声音都持续到停止的时刻，文件时长才与实际录制时长一致
            WritePendingSample(end);
            if (Error is null && _firstFrameTime is TimeSpan start)
            {
                _mixer?.PadTo(end - start);
            }
            // 一帧都没写时 Finalize 会失败，此时文件本来就没有内容
            if (_writer != 0 && _written > 0)
            {
                Interop.ThrowIfFailed(Interop.SinkWriterFinalize(_writer));
            }
        }
        return GetStatistics();
    }


    public WindowRecorderStatistics GetStatistics()
    {
        lock (_lock)
        {
            double tickMs = 1000.0 / Stopwatch.Frequency;
            return new WindowRecorderStatistics(_arrived, _written, _dropped,
                _written > 0 ? _processTicks * tickMs / _written : 0,
                _maxProcessTicks * tickMs,
                _maxFrameGap.TotalMilliseconds,
                _firstFrameTime is TimeSpan first ? _lastFrameTime - first : TimeSpan.Zero);
        }
    }


    #region Initialize


    private void CreateDevice()
    {
        const int D3D_DRIVER_TYPE_HARDWARE = 1;
        const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        const uint D3D11_CREATE_DEVICE_VIDEO_SUPPORT = 0x800;
        const uint D3D11_SDK_VERSION = 7;

        // 单独建设备，不用 Win2D 的共享设备：编码要求 VIDEO_SUPPORT，且录制不该和界面绘制抢同一个设备的锁。
        Interop.ThrowIfFailed(Interop.D3D11CreateDevice(0, D3D_DRIVER_TYPE_HARDWARE, 0,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT | D3D11_CREATE_DEVICE_VIDEO_SUPPORT, 0, 0, D3D11_SDK_VERSION, out _device, out _, out _context));

        // 系统的捕获线程、处理线程与编码器在不同线程上使用同一个设备
        _multithread = Interop.QueryInterface(_context, in Interop.IID_ID3D11Multithread);
        Interop.SetMultithreadProtected(_multithread);

        _videoDevice = Interop.QueryInterface(_device, in Interop.IID_ID3D11VideoDevice);
        _videoContext = Interop.QueryInterface(_context, in Interop.IID_ID3D11VideoContext);

        nint dxgiDevice = Interop.QueryInterface(_device, in Interop.IID_IDXGIDevice);
        try
        {
            Interop.ThrowIfFailed(Interop.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out nint inspectable));
            _winrtDevice = WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable);
            Interop.Release(ref inspectable);
        }
        finally
        {
            Interop.Release(ref dxgiDevice);
        }
    }


    private void CreateWriter()
    {
        Interop.ThrowIfFailed(MediaFoundation.MFStartup(MediaFoundation.MF_VERSION, 0));

        Interop.ThrowIfFailed(Interop.MFCreateDXGIDeviceManager(out uint token, out _deviceManager));
        Interop.ThrowIfFailed(Interop.ResetDevice(_deviceManager, _device, token));

        Interop.ThrowIfFailed(MediaFoundation.MFCreateAttributes(out IMFAttributes attributes, 4));
        attributes.SetUINT32(ref MediaFoundation.MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);
        // 关掉限流，WriteSample 才不会阻塞处理线程；积压由样本池的上限控制
        attributes.SetUINT32(ref MediaFoundation.MF_SINK_WRITER_DISABLE_THROTTLING, 1);
        attributes.SetGUID(ref Interop.MF_TRANSCODE_CONTAINERTYPE, ref Interop.MFTranscodeContainerType_FMPEG4);

        nint pAttributes = Interop.ToPointer(attributes);
        nint stream = 0, byteStream = 0;
        try
        {
            if (_replayStream is not null)
            {
                stream = Interop.ToPointer<IReplayStream>(_replayStream);
                Interop.ThrowIfFailed(Interop.MFCreateMFByteStreamOnStream(stream, out byteStream));
            }
            Interop.ThrowIfFailed(Interop.SetAttributeUnknown(pAttributes, in Interop.MF_SINK_WRITER_D3D_MANAGER, _deviceManager));
            Interop.ThrowIfFailed(Interop.MFCreateSinkWriterFromURL(_filePath, byteStream, pAttributes, out _writer));
        }
        finally
        {
            Interop.Release(ref pAttributes);
            Interop.Release(ref byteStream);
            Interop.Release(ref stream);
        }

        Bitrate = _options.Bitrate > 0 ? _options.Bitrate : RecordingBitrate.Estimate(_outputWidth, _outputHeight, Fps, _options.Quality);

        IMFMediaType outputType = CreateVideoType(ref MediaFoundation.MFVideoFormat_H264);
        outputType.SetUINT32(ref MediaFoundation.MF_MT_AVG_BITRATE, Bitrate);
        outputType.SetUINT32(ref MediaFoundation.MF_MT_MPEG2_PROFILE, MediaFoundation.eAVEncH264VProfile_High);
        nint pOutputType = Interop.ToPointer(outputType);
        nint pInputType = Interop.ToPointer(CreateVideoType(ref MediaFoundation.MFVideoFormat_NV12));
        nint pEncoding = 0;
        try
        {
            Interop.ThrowIfFailed(Interop.SinkWriterAddStream(_writer, pOutputType, out _streamIndex));

            const uint PeakConstrainedVBR = 1;
            Interop.ThrowIfFailed(MediaFoundation.MFCreateAttributes(out IMFAttributes encoding, 3));
            encoding.SetUINT32(ref Interop.CODECAPI_AVEncCommonRateControlMode, PeakConstrainedVBR);
            encoding.SetUINT32(ref Interop.CODECAPI_AVEncCommonMaxBitRate, Bitrate / 2 * 3);
            // 2 秒一个关键帧：拖动进度条够快，也是分段式 MP4 的分段长度，崩溃时最多丢这么多。
            // 间隔按帧数计，而录制帧率选得再高，不少游戏也只有 60 帧，所以最多按 60 帧算，否则间隔会拉长到 4 秒
            encoding.SetUINT32(ref Interop.CODECAPI_AVEncMPVGOPSize, (uint)Math.Min(Fps, 60) * 2);
            pEncoding = Interop.ToPointer(encoding);

            Interop.ThrowIfFailed(Interop.SinkWriterSetInputMediaType(_writer, _streamIndex, pInputType, pEncoding));
        }
        finally
        {
            Interop.Release(ref pOutputType);
            Interop.Release(ref pInputType);
            Interop.Release(ref pEncoding);
        }
        if (_mixer is not null)
        {
            AddAudioStream();
        }
        ReadEncoderInfo();
        Interop.ThrowIfFailed(Interop.SinkWriterBeginWriting(_writer));
    }


    private void AddAudioStream()
    {
        IMFMediaType outputType = CreateAudioType(ref Interop.MFAudioFormat_AAC);
        outputType.SetUINT32(ref Interop.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AudioBytesPerSecond);
        IMFMediaType inputType = CreateAudioType(ref Interop.MFAudioFormat_PCM);
        inputType.SetUINT32(ref Interop.MF_MT_AUDIO_BLOCK_ALIGNMENT, AudioCapture.BytesPerFrame);
        inputType.SetUINT32(ref Interop.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AudioCapture.SampleRate * AudioCapture.BytesPerFrame);
        nint pOutputType = Interop.ToPointer(outputType);
        nint pInputType = Interop.ToPointer(inputType);
        try
        {
            Interop.ThrowIfFailed(Interop.SinkWriterAddStream(_writer, pOutputType, out _audioStreamIndex));
            Interop.ThrowIfFailed(Interop.SinkWriterSetInputMediaType(_writer, _audioStreamIndex, pInputType, 0));
        }
        finally
        {
            Interop.Release(ref pOutputType);
            Interop.Release(ref pInputType);
        }
    }


    private static IMFMediaType CreateAudioType(ref Guid subtype)
    {
        Interop.ThrowIfFailed(MediaFoundation.MFCreateMediaType(out IMFMediaType type));
        type.SetGUID(ref MediaFoundation.MF_MT_MAJOR_TYPE, ref MediaFoundation.MFMediaType_Audio);
        type.SetGUID(ref MediaFoundation.MF_MT_SUBTYPE, ref subtype);
        type.SetUINT32(ref Interop.MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
        type.SetUINT32(ref Interop.MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.SampleRate);
        type.SetUINT32(ref Interop.MF_MT_AUDIO_NUM_CHANNELS, AudioCapture.Channels);
        return type;
    }


    /// <summary>创建输出尺寸、BT.709 有限范围的视频类型。颜色信息必须写进文件，否则播放器可能按 BT.601 解码，画面偏色。</summary>
    private IMFMediaType CreateVideoType(ref Guid subtype)
    {
        const uint MFVideoTransferMatrix_BT709 = 1;
        const uint MFVideoPrimaries_BT709 = 2;
        const uint MFVideoTransFunc_709 = 5;
        const uint MFNominalRange_16_235 = 2;

        Interop.ThrowIfFailed(MediaFoundation.MFCreateMediaType(out IMFMediaType type));
        type.SetGUID(ref MediaFoundation.MF_MT_MAJOR_TYPE, ref MediaFoundation.MFMediaType_Video);
        type.SetGUID(ref MediaFoundation.MF_MT_SUBTYPE, ref subtype);
        type.SetUINT32(ref MediaFoundation.MF_MT_INTERLACE_MODE, MediaFoundation.MFVideoInterlace_Progressive);
        type.SetUINT64(ref MediaFoundation.MF_MT_FRAME_SIZE, MediaFoundation.Pack((uint)_outputWidth, (uint)_outputHeight));
        type.SetUINT64(ref MediaFoundation.MF_MT_FRAME_RATE, MediaFoundation.Pack((uint)Fps, 1));
        type.SetUINT64(ref MediaFoundation.MF_MT_PIXEL_ASPECT_RATIO, MediaFoundation.Pack(1, 1));
        type.SetUINT32(ref Interop.MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709);
        type.SetUINT32(ref Interop.MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709);
        type.SetUINT32(ref Interop.MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709);
        type.SetUINT32(ref Interop.MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235);
        return type;
    }


    private void CreateSampleAllocator()
    {
        Interop.ThrowIfFailed(Interop.MFCreateVideoSampleAllocatorEx(in Interop.IID_IMFVideoSampleAllocatorEx, out _allocator));
        Interop.ThrowIfFailed(Interop.SetDirectXManager(_allocator, _deviceManager));

        Interop.ThrowIfFailed(MediaFoundation.MFCreateAttributes(out IMFAttributes attributes, 1));
        attributes.SetUINT32(ref Interop.MF_SA_D3D11_BINDFLAGS, Interop.D3D11_BIND_RENDER_TARGET | Interop.D3D11_BIND_VIDEO_ENCODER);
        nint pAttributes = Interop.ToPointer(attributes);
        nint pType = Interop.ToPointer(CreateVideoType(ref MediaFoundation.MFVideoFormat_NV12));
        try
        {
            Interop.ThrowIfFailed(Interop.InitializeSampleAllocatorEx(_allocator, 4, MaxPendingSamples, pAttributes, pType));
        }
        finally
        {
            Interop.Release(ref pAttributes);
            Interop.Release(ref pType);
        }
    }


    /// <summary>（重新）创建视频处理器，输入尺寸变化时调用。</summary>
    private void CreateVideoProcessor(SizeInt32 inputSize)
    {
        Interop.Release(ref _processor);
        Interop.Release(ref _enumerator);
        ClearOutputViews();

        var desc = new Interop.D3D11_VIDEO_PROCESSOR_CONTENT_DESC
        {
            InputFrameFormat = 0,
            InputFrameRateNumerator = (uint)Fps,
            InputFrameRateDenominator = 1,
            InputWidth = (uint)inputSize.Width,
            InputHeight = (uint)inputSize.Height,
            OutputFrameRateNumerator = (uint)Fps,
            OutputFrameRateDenominator = 1,
            OutputWidth = (uint)_outputWidth,
            OutputHeight = (uint)_outputHeight,
            Usage = 0,
        };
        Interop.ThrowIfFailed(Interop.CreateVideoProcessorEnumerator(_videoDevice, in desc, out _enumerator));
        Interop.ThrowIfFailed(Interop.CreateVideoProcessor(_videoDevice, _enumerator, 0, out _processor));

        // D3D11_VIDEO_PROCESSOR_COLOR_SPACE 位域：bit2 = BT.709 矩阵，bit4-5 = 范围（1 为 16-235，2 为 0-255）
        const uint RgbFullRange = 2u << 4;
        const uint YuvBt709Limited = (1u << 2) | (1u << 4);
        Interop.SetStreamColorSpace(_videoContext, _processor, 0, RgbFullRange);
        Interop.SetOutputColorSpace(_videoContext, _processor, YuvBt709Limited);
        Interop.SetStreamFrameFormat(_videoContext, _processor, 0, 0);
        // 关掉驱动的「画质增强」，否则降噪、锐化会改变画面并增加开销
        Interop.SetStreamAutoProcessingMode(_videoContext, _processor, 0, false);
        _inputSize = inputSize;
    }


    /// <summary>从写入器的转换链里找出编码器，记录名称以及是否为硬件编码。</summary>
    private void ReadEncoderInfo()
    {
        nint writerEx = Interop.QueryInterface(_writer, in Interop.IID_IMFSinkWriterEx);
        Guid videoEncoderCategory = new("f79eac7d-e545-4387-bdee-d647d7bde42a");
        for (uint i = 0; Interop.SinkWriterGetTransform(writerEx, _streamIndex, i, out Guid category, out nint transform) >= 0; i++)
        {
            if (category == videoEncoderCategory && Interop.GetTransformAttributes(transform, out nint attributes) >= 0)
            {
                Interop.GetAttributeString(attributes, in Interop.MFT_FRIENDLY_NAME_Attribute, out string? name);
                IsHardwareEncoder = Interop.GetAttributeString(attributes, in Interop.MFT_ENUM_HARDWARE_URL_Attribute, out _) >= 0;
                EncoderName = name ?? "";
                Interop.Release(ref attributes);
            }
            Interop.Release(ref transform);
        }
        Interop.Release(ref writerEx);
    }


    /// <summary>开始采集声音。取不到声音不算录制失败，只是文件里没有音轨。</summary>
    private void StartAudio()
    {
        int sources = 0;
        if (_options.AudioProcessId is uint processId)
        {
            _gameAudio = StartAudio(_options.ForceSystemAudio ? AudioCaptureSource.System : AudioCaptureSource.Process, processId, sources, out _gameAudioStartError);
            sources += HasGameAudio ? 1 : 0;
        }
        if (_options.Microphone)
        {
            _microphone = StartAudio(AudioCaptureSource.Microphone, 0, sources, out _microphoneStartError);
            sources += HasMicrophone ? 1 : 0;
        }
        if (sources > 0)
        {
            // 采集已经开始，但第一帧画面之前的声音都不要，此时还不会用到混音器
            _mixer = new AudioMixer(AudioCapture.SampleRate, AudioCapture.Channels, sources, WriteAudio);
        }
    }


    /// <param name="index">在混音器里是第几路。</param>
    private AudioCapture? StartAudio(AudioCaptureSource source, uint processId, int index, out Exception? error)
    {
        var capture = new AudioCapture(source, processId, (data, frames, time) => OnAudioData(index, data, frames, time), OnAudioIdle);
        try
        {
            capture.Start();
            error = null;
            return capture;
        }
        catch (Exception ex)
        {
            error = ex;
            capture.Dispose();
            return null;
        }
    }


    /// <summary>画面里是否包含鼠标指针，录制过程中切换立即生效。Windows 10 2004 之前的系统不支持设置，始终包含。</summary>
    public bool CaptureCursor
    {
        get; set
        {
            if (field == value)
            {
                return;
            }
            field = value;
#pragma warning disable CA1416 // 验证平台兼容性
            if (_session is not null && ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
            {
                _session.IsCursorCaptureEnabled = value;
            }
#pragma warning restore CA1416 // 验证平台兼容性
        }
    }


    /// <summary>
    /// 按显示器当前的状态决定捕获格式。开着 HDR 时要用浮点格式捕获再自己转成 SDR，原因见 <see cref="HdrToSdrConverter"/>；
    /// 转换器创建不了就按 8 位捕获，SDR 游戏仍然正常。
    /// </summary>
    private DirectXPixelFormat GetCaptureFormat()
    {
        if (Hdr is not null && HdrError is null)
        {
            try
            {
                _hdrConverter ??= new HdrToSdrConverter(_device, _context, _multithread);
                return DirectXPixelFormat.R16G16B16A16Float;
            }
            catch (Exception ex)
            {
                HdrError = ex;
            }
        }
        return DirectXPixelFormat.B8G8R8A8UIntNormalized;
    }


    private void StartCapture()
    {
        _captureFormat = GetCaptureFormat();
        _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, _captureFormat, 2, _captureSize);
        _framePool.FrameArrived += OnFrameArrived;
        _session = _framePool.CreateCaptureSession(_item);
        const string typeName = "Windows.Graphics.Capture.GraphicsCaptureSession";
#pragma warning disable CA1416 // 验证平台兼容性
        if (ApiInformation.IsPropertyPresent(typeName, "IsBorderRequired"))
        {
            _session.IsBorderRequired = false;
        }
        if (ApiInformation.IsPropertyPresent(typeName, "IsCursorCaptureEnabled"))
        {
            // 系统默认会录进指针，关闭时必须主动设置
            _session.IsCursorCaptureEnabled = CaptureCursor;
        }
        if (_options.MinCaptureInterval is TimeSpan interval && ApiInformation.IsPropertyPresent(typeName, "MinUpdateInterval"))
        {
            _session.MinUpdateInterval = interval;
        }
#pragma warning restore CA1416 // 验证平台兼容性
        _session.StartCapture();
    }


    #endregion


    #region Frame


    /// <summary>
    /// 只通知处理线程，不能在这里取帧或写入，也不能等任何锁。
    /// <para/>
    /// Windows 10 触发这个事件时占着 D3D 设备的多线程锁，返回后才放开（Windows 11 先放开再触发）。
    /// WriteSample 要等写入器的锁，而写入器送帧给编码器时拿着那把锁等设备锁，在这里写入会互相等待，录制再也停不下来。
    /// </summary>
    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args) => _frameSignal.Set();


    /// <summary>处理线程：收到通知后把已经到达的帧全部处理完，停止录制或出错后退出。</summary>
    private void ProcessFrames()
    {
        while (true)
        {
            _frameSignal.WaitOne();
            // 连着到达的几帧可能只通知一次，要一直取到没有为止；每帧之间放开锁，让声音有机会写入
            bool hasFrame;
            do
            {
                lock (_lock)
                {
                    if (!_running)
                    {
                        return;
                    }
                    try
                    {
                        hasFrame = ProcessNextFrame(_framePool!);
                    }
                    catch (Exception ex)
                    {
                        // 异常逃出线程会直接终止进程，录到一半出错时保留已写入的内容
                        Error ??= ex;
                        _running = false;
                        return;
                    }
                }
            } while (hasFrame);
        }
    }


    /// <summary>取出一帧并编码，调用时须持有 <see cref="_lock"/>。</summary>
    /// <param name="framePool">捕获帧池。</param>
    /// <returns>没有等待处理的帧时返回 false。</returns>
    private bool ProcessNextFrame(Direct3D11CaptureFramePool framePool)
    {
        SizeInt32 newSize = default;
        DirectXPixelFormat format = GetCaptureFormat();
        using (Direct3D11CaptureFrame? frame = framePool.TryGetNextFrame())
        {
            if (frame is null)
            {
                return false;
            }
            _arrived++;
            if (frame.ContentSize != _captureSize || format != _captureFormat)
            {
                newSize = frame.ContentSize;
            }
            else if (IsCurrentFrame(frame) && _limiter!.ShouldAccept(frame.SystemRelativeTime))
            {
                long start = Stopwatch.GetTimestamp();
                if (_options.CaptureOnly || EncodeFrame(frame))
                {
                    long elapsed = Stopwatch.GetTimestamp() - start;
                    _processTicks += elapsed;
                    _maxProcessTicks = Math.Max(_maxProcessTicks, elapsed);
                    if (_written++ > 0)
                    {
                        _maxFrameGap = TimeSpan.FromTicks(Math.Max(_maxFrameGap.Ticks, (frame.SystemRelativeTime - _lastFrameTime).Ticks));
                    }
                    _firstFrameTime ??= frame.SystemRelativeTime;
                    _lastFrameTime = frame.SystemRelativeTime;
                }
                else
                {
                    _dropped++;
                }
            }
        }
        // 必须先释放旧的帧再重建缓冲。最小化时尺寸会变成 0，留着旧缓冲等窗口恢复。
        if (newSize is { Width: > 0, Height: > 0 })
        {
            _captureSize = newSize;
            _captureFormat = format;
            framePool.Recreate(_winrtDevice, format, 2, newSize);
        }
        return true;
    }


    /// <summary>
    /// 重建缓冲后，之前已经排队的帧仍会送来：格式是旧的，画面也还是旧缓冲的大小，但 <see cref="Direct3D11CaptureFrame.ContentSize"/> 已经是新的。
    /// 窗口变大时按新大小去取会超出画面，视频处理器报参数错误，录制就此中断，所以要跳过。
    /// </summary>
    private bool IsCurrentFrame(Direct3D11CaptureFrame frame)
    {
        Direct3DSurfaceDescription surface = frame.Surface.Description;
        return surface.Format == _captureFormat && surface.Width >= frame.ContentSize.Width && surface.Height >= frame.ContentSize.Height;
    }


    /// <summary>把暂存的帧交给编码器，它的时长到 <paramref name="end"/> 为止。</summary>
    /// <param name="end">下一帧的捕获时间，或停止录制的时间。</param>
    private void WritePendingSample(TimeSpan end)
    {
        if (_pendingSample == 0)
        {
            return;
        }
        try
        {
            Interop.ThrowIfFailed(Interop.SetSampleDuration(_pendingSample, FromTimeUnits(Math.Max(1, ToTimeUnits(end) - _pendingTime))));
            Interop.ThrowIfFailed(Interop.SinkWriterWriteSample(_writer, _streamIndex, _pendingSample));
        }
        finally
        {
            // 编码器用完后样本才真正回到池子，这里只归还自己的引用
            Interop.Release(ref _pendingSample);
        }
    }


    /// <summary>把捕获时间换算成相对第一帧的时间刻度。</summary>
    private long ToTimeUnits(TimeSpan time) => (long)Math.Round((time - (_firstFrameTime ?? time)).TotalSeconds * TimeScale);


    private long FromTimeUnits(long units) => (long)Math.Round((double)units * TimeSpan.TicksPerSecond / TimeScale);


    /// <summary>取样本所在的显存纹理，返回值用完要 Release。</summary>
    private static nint GetSampleTexture(nint sample, out uint subresource)
    {
        nint buffer = 0, dxgiBuffer = 0;
        try
        {
            Interop.ThrowIfFailed(Interop.GetBufferByIndex(sample, 0, out buffer));
            dxgiBuffer = Interop.QueryInterface(buffer, in Interop.IID_IMFDXGIBuffer);
            Interop.ThrowIfFailed(Interop.GetBufferSubresourceIndex(dxgiBuffer, out subresource));
            Interop.ThrowIfFailed(Interop.GetBufferResource(dxgiBuffer, in Interop.IID_ID3D11Texture2D, out nint texture));
            return texture;
        }
        finally
        {
            Interop.Release(ref dxgiBuffer);
            Interop.Release(ref buffer);
        }
    }


    /// <summary>把一帧转成 NV12 并暂存，同时写入上一帧。</summary>
    /// <returns>编码器积压、没有空闲缓冲时返回 false，这一帧被丢弃。</returns>
    private bool EncodeFrame(Direct3D11CaptureFrame frame)
    {
        int hr = Interop.AllocateSample(_allocator, out nint sample);
        if (hr == Interop.MF_E_SAMPLEALLOCATOR_EMPTY)
        {
            return false;
        }
        Interop.ThrowIfFailed(hr);

        nint outputTexture = 0, inputTexture = 0, inputView = 0;
        try
        {
            outputTexture = GetSampleTexture(sample, out uint subresource);

            SizeInt32 size = frame.ContentSize;
            if (_processor == 0 || size != _inputSize)
            {
                CreateVideoProcessor(size);
            }

            inputTexture = GetFrameTexture(frame.Surface);
            nint sdrTexture = inputTexture;
            if (_captureFormat is DirectXPixelFormat.R16G16B16A16Float)
            {
                // Hdr 变成 null 时捕获格式会先切换，走到这里时一定有值
                sdrTexture = _hdrConverter!.Convert(inputTexture, size.Width, size.Height, Hdr!.Value);
            }
            var inputDesc = new Interop.D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC { ViewDimension = 1 };
            Interop.ThrowIfFailed(Interop.CreateVideoProcessorInputView(_videoDevice, sdrTexture, _enumerator, in inputDesc, out inputView));

            RectInt32 source = GetSourceRect(size);
            Interop.SetStreamSourceRect(_videoContext, _processor, 0, new Interop.RECT
            {
                Left = source.X,
                Top = source.Y,
                Right = source.X + source.Width,
                Bottom = source.Y + source.Height,
            });
            Interop.SetStreamDestRect(_videoContext, _processor, 0, GetDestinationRect(source.Width, source.Height));

            var stream = new Interop.D3D11_VIDEO_PROCESSOR_STREAM { Enable = 1, InputSurface = inputView };
            Interop.ThrowIfFailed(Interop.VideoProcessorBlt(_videoContext, _processor, GetOutputView(outputTexture, subresource), 0, in stream));

            SetSampleLength(sample);
            TimeSpan time = frame.SystemRelativeTime;
            _firstFrameTime ??= time;
            long units = ToTimeUnits(time);
            Interop.ThrowIfFailed(Interop.SetSampleTime(sample, FromTimeUnits(units)));
            WritePendingSample(time);
            (_pendingSample, _pendingTime) = (sample, units);
            sample = 0;
            return true;
        }
        finally
        {
            Interop.Release(ref inputView);
            Interop.Release(ref inputTexture);
            Interop.Release(ref outputTexture);
            Interop.Release(ref sample);
        }
    }


    /// <summary>池子给的缓冲长度是 0，不设置的话编码器会当成空样本。</summary>
    private static void SetSampleLength(nint sample)
    {
        Interop.ThrowIfFailed(Interop.GetBufferByIndex(sample, 0, out nint buffer));
        try
        {
            Interop.ThrowIfFailed(Interop.GetMaxLength(buffer, out uint length));
            Interop.ThrowIfFailed(Interop.SetCurrentLength(buffer, length));
        }
        finally
        {
            Interop.Release(ref buffer);
        }
    }


    private static nint GetFrameTexture(IDirect3DSurface surface)
    {
        nint pSurface = WinRT.MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        nint access = 0;
        try
        {
            access = Interop.QueryInterface(pSurface, in Interop.IID_IDirect3DDxgiInterfaceAccess);
            Interop.ThrowIfFailed(Interop.GetDxgiInterface(access, in Interop.IID_ID3D11Texture2D, out nint texture));
            return texture;
        }
        finally
        {
            Interop.Release(ref access);
            Interop.Release(ref pSurface);
        }
    }


    private nint GetOutputView(nint texture, uint subresource)
    {
        if (!_outputViews.TryGetValue((texture, subresource), out nint view))
        {
            var desc = subresource == 0
                ? new Interop.D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = 1 }
                : new Interop.D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC { ViewDimension = 2, FirstArraySlice = subresource, ArraySize = 1 };
            Interop.ThrowIfFailed(Interop.CreateVideoProcessorOutputView(_videoDevice, texture, _enumerator, in desc, out view));
            // 视图持有纹理的引用，纹理地址在视图存活期间不会被别的纹理复用，可以当键
            _outputViews[(texture, subresource)] = view;
        }
        return view;
    }


    private RectInt32 GetSourceRect(SizeInt32 size)
    {
        var full = new RectInt32(0, 0, size.Width, size.Height);
        RectInt32 rect = _options.SourceRectProvider?.Invoke(size) ?? full;
        bool valid = rect is { X: >= 0, Y: >= 0, Width: > 0, Height: > 0 } && rect.X + rect.Width <= size.Width && rect.Y + rect.Height <= size.Height;
        rect = valid ? rect : full;
        // 输出宽高必须是偶数。奇数边长裁掉一个像素，否则整幅画面会被缩放 1 像素而发虚
        return new RectInt32(rect.X, rect.Y, Math.Max(1, rect.Width & ~1), Math.Max(1, rect.Height & ~1));
    }


    /// <summary>输出尺寸在开始时定下、中途不变；游戏改了分辨率就等比缩放并居中，四周留黑。</summary>
    private Interop.RECT GetDestinationRect(int sourceWidth, int sourceHeight)
    {
        double scale = Math.Min((double)_outputWidth / sourceWidth, (double)_outputHeight / sourceHeight);
        int width = Math.Min(_outputWidth, (int)Math.Round(sourceWidth * scale));
        int height = Math.Min(_outputHeight, (int)Math.Round(sourceHeight * scale));
        int left = (_outputWidth - width) / 2;
        int top = (_outputHeight - height) / 2;
        return new Interop.RECT { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }


    /// <summary>画面大小为 <paramref name="size"/> 时实际会录制的帧率。</summary>
    /// <param name="size">画面大小（像素）。</param>
    /// <param name="fps">设置的帧率。</param>
    public static int GetActualFps(SizeInt32 size, int fps)
    {
        (int width, int height) = RecordingFormat.GetOutputSize(size.Width, size.Height);
        return RecordingFormat.LimitFps(width, height, fps);
    }


    /// <summary>按画面大小和帧率估算默认码率，画面过大时按缩小后的输出尺寸算。</summary>
    /// <param name="size">画面大小（像素）。</param>
    /// <param name="fps">实际录制的帧率，见 <see cref="GetActualFps"/>。</param>
    /// <param name="quality">画质。</param>
    /// <returns>每秒的 bit 数。</returns>
    public static uint EstimateBitrate(SizeInt32 size, int fps, RecordingQuality quality)
    {
        (int width, int height) = RecordingFormat.GetOutputSize(size.Width, size.Height);
        return RecordingBitrate.Estimate(width, height, fps, quality);
    }


    #endregion


    #region Audio


    private void OnAudioData(int source, ReadOnlySpan<byte> data, int frames, TimeSpan time)
    {
        lock (_lock)
        {
            // 声音先于画面开始采集，第一帧画面之前的部分不要
            if (!_running || _firstFrameTime is not TimeSpan start)
            {
                return;
            }
            try
            {
                _mixer?.Append(source, time - start, MemoryMarshal.Cast<byte, short>(data), frames);
            }
            catch (Exception ex)
            {
                Error ??= ex;
                _running = false;
            }
        }
    }


    private void OnAudioIdle()
    {
        lock (_lock)
        {
            if (!_running || _firstFrameTime is not TimeSpan start)
            {
                return;
            }
            try
            {
                _mixer?.PadTo(Stopwatch.GetElapsedTime(0) - MaxAudioDelay - start);
            }
            catch (Exception ex)
            {
                Error ??= ex;
                _running = false;
            }
        }
    }


    /// <summary>写入一段混好的声音。</summary>
    /// <param name="position">在文件中的起点，单位是采样帧。</param>
    /// <param name="data">交错排列的采样。</param>
    private void WriteAudio(long position, ReadOnlySpan<short> data)
    {
        nint buffer = 0, sample = 0;
        try
        {
            uint length = (uint)(data.Length * sizeof(short));
            Interop.ThrowIfFailed(Interop.MFCreateMemoryBuffer(length, out buffer));
            Interop.ThrowIfFailed(Interop.LockBuffer(buffer, out nint pointer));
            data.CopyTo(new Span<short>((void*)pointer, data.Length));
            Interop.ThrowIfFailed(Interop.UnlockBuffer(buffer));
            Interop.ThrowIfFailed(Interop.SetCurrentLength(buffer, length));

            Interop.ThrowIfFailed(Interop.MFCreateSample(out sample));
            Interop.ThrowIfFailed(Interop.AddBuffer(sample, buffer));
            // 起止都由采样位置换算，避免每段各自取整的误差累积
            long time = ToTicks(position);
            Interop.ThrowIfFailed(Interop.SetSampleTime(sample, time));
            Interop.ThrowIfFailed(Interop.SetSampleDuration(sample, ToTicks(position + data.Length / AudioCapture.Channels) - time));
            Interop.ThrowIfFailed(Interop.SinkWriterWriteSample(_writer, _audioStreamIndex, sample));
        }
        finally
        {
            Interop.Release(ref sample);
            Interop.Release(ref buffer);
        }
    }


    private static long ToTicks(long frames) => frames * TimeSpan.TicksPerSecond / AudioCapture.SampleRate;


    #endregion


    #region Cleanup


    /// <summary>停止捕获并等处理线程退出。调用前须把 <see cref="_running"/> 设为 false，且不能持有 <see cref="_lock"/>。</summary>
    private void StopCapture()
    {
        // 先等线程退出再关闭帧池，它可能正在取帧
        _frameSignal.Set();
        _frameThread?.Join();
        _frameThread = null;
        _session?.Dispose();
        _session = null;
        if (_framePool is not null)
        {
            _framePool.FrameArrived -= OnFrameArrived;
            _framePool.Dispose();
            _framePool = null;
        }
    }


    private void ClearOutputViews()
    {
        foreach (nint view in _outputViews.Values)
        {
            Marshal.Release(view);
        }
        _outputViews.Clear();
    }


    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _running = false;
        }
        StopCapture();
        _gameAudio?.Dispose();
        _microphone?.Dispose();
        lock (_lock)
        {
            ClearOutputViews();
            _hdrConverter?.Dispose();
            Interop.Release(ref _processor);
            Interop.Release(ref _enumerator);
            Interop.Release(ref _writer);
            Interop.Release(ref _pendingSample);
            if (_allocator != 0)
            {
                Interop.UninitializeSampleAllocator(_allocator);
                Interop.Release(ref _allocator);
            }
            Interop.Release(ref _deviceManager);
            _winrtDevice?.Dispose();
            _winrtDevice = null;
            Interop.Release(ref _videoContext);
            Interop.Release(ref _videoDevice);
            Interop.Release(ref _multithread);
            Interop.Release(ref _context);
            Interop.Release(ref _device);
        }
    }


    #endregion

}

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 录制声音用到的 WASAPI 互操作。调用方式与 <see cref="ScreenRecordInterop"/> 相同，vtable 序号同样取自 Windows SDK 10.0.26100 头文件。
/// </summary>
internal static unsafe partial class AudioCaptureInterop
{

    public const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    public const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    public const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    public const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;

    public const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    public const uint AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR = 0x4;

    public static Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    public static Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private static Guid CLSID_MMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static Guid IID_IMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");


    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct WAVEFORMATEX
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    /// <summary>AUDIOCLIENT_ACTIVATION_PARAMS，只有进程环回这一种用法。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIOCLIENT_ACTIVATION_PARAMS
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    /// <summary>PROPVARIANT 的 VT_BLOB 分支。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT_BLOB
    {
        public ushort Type;
        public ushort Reserved1, Reserved2, Reserved3;
        public uint Size;
        public void* Data;
    }


    [LibraryImport("mmdevapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ActivateAudioInterfaceAsync(string deviceInterfacePath, in Guid iid, PROPVARIANT_BLOB* activationParams, IActivateAudioInterfaceCompletionHandler completionHandler, out nint operation);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint result);


    private static void* Fn(nint p, int index) => (*(void***)p)[index];


    /// <summary>
    /// 取「只含某个进程及其子进程声音」的音频客户端。微软文档标注的最低系统版本是 20348，更早的系统会返回错误。
    /// </summary>
    /// <param name="processId">目标进程。</param>
    /// <returns>IAudioClient 指针，用完要 Release。</returns>
    /// <exception cref="COMException">系统不支持。</exception>
    /// <exception cref="TimeoutException">系统迟迟没有返回结果。</exception>
    public static nint ActivateProcessLoopback(uint processId)
    {
        const string VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK = @"VAD\Process_Loopback";
        const int AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK = 1;
        const int PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE = 0;
        const ushort VT_BLOB = 65;

        var parameters = new AUDIOCLIENT_ACTIVATION_PARAMS
        {
            ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK,
            TargetProcessId = processId,
            ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE,
        };
        var variant = new PROPVARIANT_BLOB { Type = VT_BLOB, Size = (uint)sizeof(AUDIOCLIENT_ACTIVATION_PARAMS), Data = &parameters };
        // 不能 using：等待超时后系统仍可能回调，那时事件必须还在
        var handler = new ActivationHandler();
        ScreenRecordInterop.ThrowIfFailed(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, in IID_IAudioClient, &variant, handler, out nint operation));
        try
        {
            if (!handler.Completed.Wait(TimeSpan.FromSeconds(3)))
            {
                throw new TimeoutException("ActivateAudioInterfaceAsync timed out.");
            }
            int activateResult;
            nint client = 0;
            // IActivateAudioInterfaceAsyncOperation::GetActivateResult
            ScreenRecordInterop.ThrowIfFailed(((delegate* unmanaged<nint, int*, nint*, int>)Fn(operation, 3))(operation, &activateResult, &client));
            ScreenRecordInterop.ThrowIfFailed(activateResult);
            return client;
        }
        finally
        {
            ScreenRecordInterop.Release(ref operation);
        }
    }


    /// <summary>取系统默认设备的音频客户端。</summary>
    /// <param name="microphone">true 取麦克风，false 取播放设备（用来录制整个系统的声音）。</param>
    /// <returns>IAudioClient 指针，用完要 Release。</returns>
    /// <exception cref="COMException">没有可用的设备，或系统设置不允许使用麦克风。</exception>
    public static nint ActivateDefaultDevice(bool microphone)
    {
        const uint CLSCTX_ALL = 0x17;
        const int eRender = 0;
        const int eCapture = 1;
        const int eConsole = 0;
        nint enumerator = 0, device = 0, client = 0;
        try
        {
            ScreenRecordInterop.ThrowIfFailed(CoCreateInstance(in CLSID_MMDeviceEnumerator, 0, CLSCTX_ALL, in IID_IMMDeviceEnumerator, out enumerator));
            // IMMDeviceEnumerator::GetDefaultAudioEndpoint
            ScreenRecordInterop.ThrowIfFailed(((delegate* unmanaged<nint, int, int, nint*, int>)Fn(enumerator, 4))(enumerator, microphone ? eCapture : eRender, eConsole, &device));
            fixed (Guid* pIid = &IID_IAudioClient)
            {
                // IMMDevice::Activate
                ScreenRecordInterop.ThrowIfFailed(((delegate* unmanaged<nint, Guid*, uint, void*, nint*, int>)Fn(device, 3))(device, pIid, CLSCTX_ALL, null, &client));
            }
            return client;
        }
        finally
        {
            ScreenRecordInterop.Release(ref device);
            ScreenRecordInterop.Release(ref enumerator);
        }
    }


    // IAudioClient
    public static int InitializeShared(nint client, uint flags, TimeSpan bufferDuration, in WAVEFORMATEX format)
    {
        fixed (WAVEFORMATEX* pFormat = &format)
        {
            return ((delegate* unmanaged<nint, int, uint, long, long, WAVEFORMATEX*, void*, int>)Fn(client, 3))(client, 0, flags, bufferDuration.Ticks, 0, pFormat, null);
        }
    }

    public static int StartClient(nint client) => ((delegate* unmanaged<nint, int>)Fn(client, 10))(client);

    public static int StopClient(nint client) => ((delegate* unmanaged<nint, int>)Fn(client, 11))(client);

    public static int SetEventHandle(nint client, nint handle) => ((delegate* unmanaged<nint, nint, int>)Fn(client, 13))(client, handle);

    public static int GetCaptureClient(nint client, out nint captureClient)
    {
        fixed (Guid* pIid = &IID_IAudioCaptureClient)
        fixed (nint* p = &captureClient)
        {
            return ((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(client, 14))(client, pIid, p);
        }
    }

    // IAudioCaptureClient
    public static int GetCaptureBuffer(nint captureClient, out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition)
    {
        fixed (nint* pData = &data)
        fixed (uint* pFrames = &frames)
        fixed (uint* pFlags = &flags)
        fixed (ulong* pDevice = &devicePosition)
        fixed (ulong* pQpc = &qpcPosition)
        {
            return ((delegate* unmanaged<nint, nint*, uint*, uint*, ulong*, ulong*, int>)Fn(captureClient, 3))(captureClient, pData, pFrames, pFlags, pDevice, pQpc);
        }
    }

    public static int ReleaseCaptureBuffer(nint captureClient, uint frames) => ((delegate* unmanaged<nint, uint, int>)Fn(captureClient, 4))(captureClient, frames);

    public static int GetNextPacketSize(nint captureClient, out uint frames)
    {
        fixed (uint* p = &frames)
        {
            return ((delegate* unmanaged<nint, uint*, int>)Fn(captureClient, 5))(captureClient, p);
        }
    }

}


/// <summary><see cref="AudioCaptureInterop.ActivateProcessLoopback"/> 的完成回调。</summary>
[GeneratedComInterface, Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
internal partial interface IActivateAudioInterfaceCompletionHandler
{
    void ActivateCompleted(nint operation);
}


/// <summary>标记接口。系统从自己的工作线程回调，不实现它会直接返回 E_ILLEGAL_METHOD_CALL。</summary>
[GeneratedComInterface, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
internal partial interface IAgileObject
{
}


[GeneratedComClass]
internal sealed partial class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
{

    public ManualResetEventSlim Completed { get; } = new();

    public void ActivateCompleted(nint operation) => Completed.Set();

}

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 录屏用到的 D3D11 与 Media Foundation 互操作。
/// <para/>
/// 每帧都要创建和释放若干 COM 对象，这里直接按 vtable 序号调用裸指针，引用计数由调用方立即归还：
/// 若用 <c>GeneratedComInterface</c> 包装，要等 GC 才释放，样本和显存纹理会迟迟回不到池子里。
/// 序号取自 Windows SDK 10.0.26100 头文件（含 IUnknown 的 3 个），新增时务必核对。
/// </summary>
internal static unsafe partial class ScreenRecordInterop
{

    public const int MF_E_SAMPLEALLOCATOR_EMPTY = unchecked((int)0xC00D4A3E);

    public const int DXGI_ERROR_WAS_STILL_DRAWING = unchecked((int)0x887A000A);

    public const uint D3D11_BIND_CONSTANT_BUFFER = 0x4;
    public const uint D3D11_BIND_RENDER_TARGET = 0x20;
    public const uint D3D11_BIND_UNORDERED_ACCESS = 0x80;
    public const uint D3D11_BIND_VIDEO_ENCODER = 0x400;
    public const uint D3D11_USAGE_STAGING = 3;
    public const uint D3D11_CPU_ACCESS_READ = 0x20000;
    public const uint D3D11_RESOURCE_MISC_BUFFER_STRUCTURED = 0x40;
    public const uint D3D11_MAP_READ = 1;
    public const uint D3D11_MAP_FLAG_DO_NOT_WAIT = 0x100000;

    public static Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static Guid IID_ID3D11VideoDevice = new("10EC4D5B-975A-4689-B9E4-D0AAC30FE333");
    public static Guid IID_ID3D11VideoContext = new("61F21C45-3C0E-4a74-9CEA-67100D9AD5E4");
    public static Guid IID_ID3D11Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
    public static Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static Guid IID_IDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    public static Guid IID_IMFDXGIBuffer = new("e7174cfa-1c9e-48b1-8866-626226bfc258");
    public static Guid IID_IMFVideoSampleAllocatorEx = new("545b3a48-3283-4f62-866f-a62d8f598f9f");
    public static Guid IID_IMFSinkWriterEx = new("588d72ab-5Bc1-496a-8714-b70617141b25");

    public static Guid MF_SINK_WRITER_D3D_MANAGER = new("ec822da2-e1e9-4b29-a0d8-563c719f5269");
    public static Guid MF_SA_D3D11_BINDFLAGS = new("eacf97ad-065c-4408-bee3-fdcbfd128be2");
    public static Guid MF_TRANSCODE_CONTAINERTYPE = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");

    /// <summary>分段式 MP4：索引随数据分段写出，进程崩溃时已写入的部分仍能播放；普通 MP4 的索引最后才写，崩溃就整段作废。</summary>
    public static Guid MFTranscodeContainerType_FMPEG4 = new("9ba876f1-419f-4b77-a1e0-35959d9d4004");

    public static Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
    public static Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00AA00389B71");
    public static Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    public static Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    public static Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    public static Guid MF_MT_YUV_MATRIX = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    public static Guid MF_MT_VIDEO_PRIMARIES = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    public static Guid MF_MT_TRANSFER_FUNCTION = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    public static Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");

    public static Guid MFT_FRIENDLY_NAME_Attribute = new("314ffbae-5b41-4c95-9c19-4e7d586face3");
    public static Guid MFT_ENUM_HARDWARE_URL_Attribute = new("2fb866ac-b078-4942-ab6c-003d05cda674");

    public static Guid CODECAPI_AVEncCommonRateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    public static Guid CODECAPI_AVEncCommonMaxBitRate = new("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
    public static Guid CODECAPI_AVEncMPVGOPSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");


    #region Struct

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_BUFFER_DESC
    {
        public uint ByteWidth;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
        public uint StructureByteStride;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height;
        public uint MipLevels, ArraySize;
        public uint Format;
        public uint SampleCount, SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_MAPPED_SUBRESOURCE
    {
        public nint Data;
        public uint RowPitch, DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_VIDEO_PROCESSOR_CONTENT_DESC
    {
        public int InputFrameFormat;
        public uint InputFrameRateNumerator, InputFrameRateDenominator;
        public uint InputWidth, InputHeight;
        public uint OutputFrameRateNumerator, OutputFrameRateDenominator;
        public uint OutputWidth, OutputHeight;
        public int Usage;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC
    {
        public uint FourCC;
        public int ViewDimension;
        public uint MipSlice;
        public uint ArraySlice;
    }

    /// <summary>末尾是 union，按较大的 Texture2DArray 分支布局；Texture2D 分支只用 <see cref="MipSlice"/>。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC
    {
        public int ViewDimension;
        public uint MipSlice;
        public uint FirstArraySlice;
        public uint ArraySize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3D11_VIDEO_PROCESSOR_STREAM
    {
        public int Enable;
        public uint OutputIndex;
        public uint InputFrameOrField;
        public uint PastFrames;
        public uint FutureFrames;
        public nint PastSurfaces;
        public nint InputSurface;
        public nint FutureSurfaces;
        public nint PastSurfacesRight;
        public nint InputSurfaceRight;
        public nint FutureSurfacesRight;
    }

    #endregion


    #region Export

    [LibraryImport("d3d11.dll")]
    public static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device, out int featureLevel, out nint context);

    [LibraryImport("d3d11.dll")]
    public static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [LibraryImport("d3dcompiler_47.dll", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int D3DCompile(byte[] source, nuint sourceLength, string? sourceName, nint defines, nint include, string entryPoint, string target, uint flags1, uint flags2, out nint code, out nint errors);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateDXGIDeviceManager(out uint resetToken, out nint manager);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateVideoSampleAllocatorEx(in Guid iid, out nint allocator);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateSample(out nint sample);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateMemoryBuffer(uint maxLength, out nint buffer);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateMFByteStreamOnStream(nint stream, out nint byteStream);

    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MFCreateSinkWriterFromURL(string? url, nint byteStream, nint attributes, out nint writer);

    #endregion


    #region Vtable

    /// <summary>取 vtable 中第 <paramref name="index"/> 个函数。</summary>
    private static void* Fn(nint p, int index) => (*(void***)p)[index];

    public static void ThrowIfFailed(int hr) => Marshal.ThrowExceptionForHR(hr);

    /// <summary>释放并置零，允许传入 0。</summary>
    public static void Release(ref nint p)
    {
        if (p != 0)
        {
            Marshal.Release(p);
            p = 0;
        }
    }

    public static nint QueryInterface(nint p, in Guid iid)
    {
        ThrowIfFailed(Marshal.QueryInterface(p, in iid, out nint result));
        return result;
    }

    /// <summary>取托管 COM 包装对应的裸指针，返回值带一次引用，用完要 Release。</summary>
    public static nint ToPointer<T>(T value) where T : class => (nint)ComInterfaceMarshaller<T>.ConvertToUnmanaged(value);


    // ID3DBlob
    public static nint GetBlobPointer(nint blob) => ((delegate* unmanaged<nint, nint>)Fn(blob, 3))(blob);

    public static nuint GetBlobSize(nint blob) => ((delegate* unmanaged<nint, nuint>)Fn(blob, 4))(blob);

    // ID3D11Device
    public static int CreateBuffer(nint device, in D3D11_BUFFER_DESC desc, out nint buffer)
    {
        fixed (D3D11_BUFFER_DESC* pDesc = &desc)
        fixed (nint* p = &buffer)
        {
            return ((delegate* unmanaged<nint, D3D11_BUFFER_DESC*, void*, nint*, int>)Fn(device, 3))(device, pDesc, null, p);
        }
    }

    public static int CreateTexture2D(nint device, in D3D11_TEXTURE2D_DESC desc, out nint texture)
    {
        fixed (D3D11_TEXTURE2D_DESC* pDesc = &desc)
        fixed (nint* p = &texture)
        {
            return ((delegate* unmanaged<nint, D3D11_TEXTURE2D_DESC*, void*, nint*, int>)Fn(device, 5))(device, pDesc, null, p);
        }
    }

    /// <summary>按资源自身的格式创建整个资源的视图。</summary>
    public static int CreateShaderResourceView(nint device, nint resource, out nint view)
    {
        fixed (nint* p = &view)
        {
            return ((delegate* unmanaged<nint, nint, void*, nint*, int>)Fn(device, 7))(device, resource, null, p);
        }
    }

    /// <summary>按资源自身的格式创建整个资源的视图。</summary>
    public static int CreateUnorderedAccessView(nint device, nint resource, out nint view)
    {
        fixed (nint* p = &view)
        {
            return ((delegate* unmanaged<nint, nint, void*, nint*, int>)Fn(device, 8))(device, resource, null, p);
        }
    }

    public static int CreateComputeShader(nint device, nint code, nuint length, out nint shader)
    {
        fixed (nint* p = &shader)
        {
            return ((delegate* unmanaged<nint, nint, nuint, nint, nint*, int>)Fn(device, 18))(device, code, length, 0, p);
        }
    }

    // ID3D11DeviceContext
    public static int Map(nint context, nint resource, uint type, uint flags, out D3D11_MAPPED_SUBRESOURCE mapped)
    {
        fixed (D3D11_MAPPED_SUBRESOURCE* p = &mapped)
        {
            return ((delegate* unmanaged<nint, nint, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)Fn(context, 14))(context, resource, 0, type, flags, p);
        }
    }

    public static void Unmap(nint context, nint resource) => ((delegate* unmanaged<nint, nint, uint, void>)Fn(context, 15))(context, resource, 0);

    public static void Dispatch(nint context, uint x, uint y) => ((delegate* unmanaged<nint, uint, uint, uint, void>)Fn(context, 41))(context, x, y, 1);

    public static void CopyResource(nint context, nint destination, nint source) => ((delegate* unmanaged<nint, nint, nint, void>)Fn(context, 47))(context, destination, source);

    /// <summary>写入整个缓冲。</summary>
    public static void UpdateSubresource(nint context, nint buffer, void* data)
        => ((delegate* unmanaged<nint, nint, uint, void*, void*, uint, uint, void>)Fn(context, 48))(context, buffer, 0, null, data, 0, 0);

    public static void ClearUnorderedAccessView(nint context, nint view)
    {
        uint* zero = stackalloc uint[4] { 0, 0, 0, 0 };
        ((delegate* unmanaged<nint, nint, uint*, void>)Fn(context, 51))(context, view, zero);
    }

    public static void SetComputeShader(nint context, nint shader) => ((delegate* unmanaged<nint, nint, nint*, uint, void>)Fn(context, 69))(context, shader, null, 0);

    /// <summary>绑定计算着色器的 b0、t0、u0、u1，传 0 解除绑定。</summary>
    public static void SetComputeResources(nint context, nint constants, nint input, nint output, nint counter)
    {
        nint* outputs = stackalloc nint[2] { output, counter };
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)Fn(context, 71))(context, 0, 1, &constants);
        ((delegate* unmanaged<nint, uint, uint, nint*, void>)Fn(context, 67))(context, 0, 1, &input);
        ((delegate* unmanaged<nint, uint, uint, nint*, uint*, void>)Fn(context, 68))(context, 0, 2, outputs, null);
    }

    // ID3D11Multithread
    public static void EnterMultithread(nint multithread) => ((delegate* unmanaged<nint, void>)Fn(multithread, 3))(multithread);

    public static void LeaveMultithread(nint multithread) => ((delegate* unmanaged<nint, void>)Fn(multithread, 4))(multithread);

    public static void SetMultithreadProtected(nint multithread) => ((delegate* unmanaged<nint, int, int>)Fn(multithread, 5))(multithread, 1);

    // IDirect3DDxgiInterfaceAccess
    public static int GetDxgiInterface(nint access, in Guid iid, out nint result)
    {
        fixed (Guid* pIid = &iid)
        fixed (nint* pResult = &result)
        {
            return ((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(access, 3))(access, pIid, pResult);
        }
    }

    // ID3D11VideoDevice
    public static int CreateVideoProcessor(nint device, nint enumerator, uint rateConversionIndex, out nint processor)
    {
        fixed (nint* p = &processor)
        {
            return ((delegate* unmanaged<nint, nint, uint, nint*, int>)Fn(device, 4))(device, enumerator, rateConversionIndex, p);
        }
    }

    public static int CreateVideoProcessorInputView(nint device, nint resource, nint enumerator, in D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC desc, out nint view)
    {
        fixed (D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC* pDesc = &desc)
        fixed (nint* p = &view)
        {
            return ((delegate* unmanaged<nint, nint, nint, D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC*, nint*, int>)Fn(device, 8))(device, resource, enumerator, pDesc, p);
        }
    }

    public static int CreateVideoProcessorOutputView(nint device, nint resource, nint enumerator, in D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC desc, out nint view)
    {
        fixed (D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC* pDesc = &desc)
        fixed (nint* p = &view)
        {
            return ((delegate* unmanaged<nint, nint, nint, D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC*, nint*, int>)Fn(device, 9))(device, resource, enumerator, pDesc, p);
        }
    }

    public static int CreateVideoProcessorEnumerator(nint device, in D3D11_VIDEO_PROCESSOR_CONTENT_DESC desc, out nint enumerator)
    {
        fixed (D3D11_VIDEO_PROCESSOR_CONTENT_DESC* pDesc = &desc)
        fixed (nint* p = &enumerator)
        {
            return ((delegate* unmanaged<nint, D3D11_VIDEO_PROCESSOR_CONTENT_DESC*, nint*, int>)Fn(device, 10))(device, pDesc, p);
        }
    }

    // ID3D11VideoContext
    public static void SetOutputColorSpace(nint context, nint processor, uint colorSpace)
        => ((delegate* unmanaged<nint, nint, uint*, void>)Fn(context, 15))(context, processor, &colorSpace);

    public static void SetStreamFrameFormat(nint context, nint processor, uint stream, int format)
        => ((delegate* unmanaged<nint, nint, uint, int, void>)Fn(context, 27))(context, processor, stream, format);

    public static void SetStreamColorSpace(nint context, nint processor, uint stream, uint colorSpace)
        => ((delegate* unmanaged<nint, nint, uint, uint*, void>)Fn(context, 28))(context, processor, stream, &colorSpace);

    public static void SetStreamSourceRect(nint context, nint processor, uint stream, RECT rect)
        => ((delegate* unmanaged<nint, nint, uint, int, RECT*, void>)Fn(context, 30))(context, processor, stream, 1, &rect);

    public static void SetStreamDestRect(nint context, nint processor, uint stream, RECT rect)
        => ((delegate* unmanaged<nint, nint, uint, int, RECT*, void>)Fn(context, 31))(context, processor, stream, 1, &rect);

    public static void SetStreamAutoProcessingMode(nint context, nint processor, uint stream, bool enable)
        => ((delegate* unmanaged<nint, nint, uint, int, void>)Fn(context, 37))(context, processor, stream, enable ? 1 : 0);

    public static int VideoProcessorBlt(nint context, nint processor, nint outputView, uint outputFrame, in D3D11_VIDEO_PROCESSOR_STREAM stream)
    {
        fixed (D3D11_VIDEO_PROCESSOR_STREAM* pStream = &stream)
        {
            return ((delegate* unmanaged<nint, nint, nint, uint, uint, D3D11_VIDEO_PROCESSOR_STREAM*, int>)Fn(context, 53))(context, processor, outputView, outputFrame, 1, pStream);
        }
    }

    // IMFAttributes
    public static int GetAttributeString(nint attributes, in Guid key, out string? value)
    {
        value = null;
        char* buffer = null;
        uint length = 0;
        int hr;
        fixed (Guid* pKey = &key)
        {
            hr = ((delegate* unmanaged<nint, Guid*, char**, uint*, int>)Fn(attributes, 13))(attributes, pKey, &buffer, &length);
        }
        if (hr >= 0)
        {
            value = new string(buffer, 0, (int)length);
            Marshal.FreeCoTaskMem((nint)buffer);
        }
        return hr;
    }

    public static int SetAttributeUnknown(nint attributes, in Guid key, nint value)
    {
        fixed (Guid* pKey = &key)
        {
            return ((delegate* unmanaged<nint, Guid*, nint, int>)Fn(attributes, 27))(attributes, pKey, value);
        }
    }

    // IMFDXGIDeviceManager
    public static int ResetDevice(nint manager, nint device, uint token) => ((delegate* unmanaged<nint, nint, uint, int>)Fn(manager, 7))(manager, device, token);

    // IMFVideoSampleAllocatorEx
    public static int SetDirectXManager(nint allocator, nint manager) => ((delegate* unmanaged<nint, nint, int>)Fn(allocator, 3))(allocator, manager);

    public static int UninitializeSampleAllocator(nint allocator) => ((delegate* unmanaged<nint, int>)Fn(allocator, 4))(allocator);

    public static int AllocateSample(nint allocator, out nint sample)
    {
        fixed (nint* p = &sample)
        {
            return ((delegate* unmanaged<nint, nint*, int>)Fn(allocator, 6))(allocator, p);
        }
    }

    public static int InitializeSampleAllocatorEx(nint allocator, uint initialSamples, uint maximumSamples, nint attributes, nint mediaType)
        => ((delegate* unmanaged<nint, uint, uint, nint, nint, int>)Fn(allocator, 7))(allocator, initialSamples, maximumSamples, attributes, mediaType);

    // IMFSample
    public static int SetSampleTime(nint sample, long time) => ((delegate* unmanaged<nint, long, int>)Fn(sample, 36))(sample, time);

    public static int SetSampleDuration(nint sample, long duration) => ((delegate* unmanaged<nint, long, int>)Fn(sample, 38))(sample, duration);

    public static int GetBufferByIndex(nint sample, uint index, out nint buffer)
    {
        fixed (nint* p = &buffer)
        {
            return ((delegate* unmanaged<nint, uint, nint*, int>)Fn(sample, 40))(sample, index, p);
        }
    }

    public static int AddBuffer(nint sample, nint buffer) => ((delegate* unmanaged<nint, nint, int>)Fn(sample, 42))(sample, buffer);

    // IMFMediaBuffer
    public static int LockBuffer(nint buffer, out nint data)
    {
        fixed (nint* p = &data)
        {
            return ((delegate* unmanaged<nint, nint*, uint*, uint*, int>)Fn(buffer, 3))(buffer, p, null, null);
        }
    }

    public static int UnlockBuffer(nint buffer) => ((delegate* unmanaged<nint, int>)Fn(buffer, 4))(buffer);

    public static int SetCurrentLength(nint buffer, uint length) => ((delegate* unmanaged<nint, uint, int>)Fn(buffer, 6))(buffer, length);

    public static int GetMaxLength(nint buffer, out uint length)
    {
        fixed (uint* p = &length)
        {
            return ((delegate* unmanaged<nint, uint*, int>)Fn(buffer, 7))(buffer, p);
        }
    }

    // IMFDXGIBuffer
    public static int GetBufferResource(nint dxgiBuffer, in Guid iid, out nint resource)
    {
        fixed (Guid* pIid = &iid)
        fixed (nint* p = &resource)
        {
            return ((delegate* unmanaged<nint, Guid*, nint*, int>)Fn(dxgiBuffer, 3))(dxgiBuffer, pIid, p);
        }
    }

    public static int GetBufferSubresourceIndex(nint dxgiBuffer, out uint index)
    {
        fixed (uint* p = &index)
        {
            return ((delegate* unmanaged<nint, uint*, int>)Fn(dxgiBuffer, 4))(dxgiBuffer, p);
        }
    }

    // IMFSinkWriter / IMFSinkWriterEx
    public static int SinkWriterAddStream(nint writer, nint mediaType, out uint index)
    {
        fixed (uint* p = &index)
        {
            return ((delegate* unmanaged<nint, nint, uint*, int>)Fn(writer, 3))(writer, mediaType, p);
        }
    }

    public static int SinkWriterSetInputMediaType(nint writer, uint stream, nint mediaType, nint encodingParameters)
        => ((delegate* unmanaged<nint, uint, nint, nint, int>)Fn(writer, 4))(writer, stream, mediaType, encodingParameters);

    public static int SinkWriterBeginWriting(nint writer) => ((delegate* unmanaged<nint, int>)Fn(writer, 5))(writer);

    public static int SinkWriterWriteSample(nint writer, uint stream, nint sample) => ((delegate* unmanaged<nint, uint, nint, int>)Fn(writer, 6))(writer, stream, sample);

    public static int SinkWriterFinalize(nint writer) => ((delegate* unmanaged<nint, int>)Fn(writer, 11))(writer);

    public static int SinkWriterGetTransform(nint writerEx, uint stream, uint index, out Guid category, out nint transform)
    {
        fixed (Guid* pCategory = &category)
        fixed (nint* p = &transform)
        {
            return ((delegate* unmanaged<nint, uint, uint, Guid*, nint*, int>)Fn(writerEx, 14))(writerEx, stream, index, pCategory, p);
        }
    }

    // IMFTransform
    public static int GetTransformAttributes(nint transform, out nint attributes)
    {
        fixed (nint* p = &attributes)
        {
            return ((delegate* unmanaged<nint, nint*, int>)Fn(transform, 8))(transform, p);
        }
    }

    #endregion

}

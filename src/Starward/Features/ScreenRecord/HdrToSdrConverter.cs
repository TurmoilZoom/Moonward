using System;
using System.Runtime.InteropServices;
using System.Text;
using Interop = Starward.Features.ScreenRecord.ScreenRecordInterop;

namespace Starward.Features.ScreenRecord;

/// <summary>窗口所在显示器的 HDR 参数。</summary>
/// <param name="SdrWhite">SDR 内容的白色显示成多亮（尼特），由系统设置里的「SDR 内容亮度」决定。</param>
/// <param name="ReferenceWhite">HDR 画面里一般的白色有多亮（尼特），转成 SDR 时以它为准。</param>
internal readonly record struct HdrDisplay(float SdrWhite, float ReferenceWhite);


/// <summary>
/// 把 HDR 显示器上捕获到的画面（scRGB 半精度浮点）转成 8 位 SDR。
/// <para/>
/// 显示器开着 HDR 时不能直接按 8 位捕获：系统会把超过 80 尼特的部分全部截成白色，HDR 游戏录出来大片过曝。
/// 转换在显卡上用计算着色器完成，画面不回读到内存。
/// </summary>
internal sealed unsafe class HdrToSdrConverter : IDisposable
{

    /// <summary>scRGB 的 1.0 是 80 尼特。</summary>
    private const float ScRgbWhite = 80;

    /// <summary>超过这个亮度（尼特）的部分截成最亮。游戏默认的最高亮度多为 1000。</summary>
    private const float PeakLuminance = 1000;

    /// <summary>超过 SDR 白色这么多（尼特）才算 HDR 内容，与截图的判断一致。</summary>
    private const float HdrTolerance = 5;

    /// <summary>
    /// 开着 HDR 的显示器上也常常在玩 SDR 游戏，这时只做单位换算，颜色与原画面完全相同。
    /// 真正的 HDR 内容才压缩高光：半个白色以下保持不变，再往上平滑过渡到最亮。
    /// 按最大的分量整体缩放，色相不变。
    /// </summary>
    private const string Shader = """
        cbuffer Params : register(b0)
        {
            uint2 Size;
            float Scale;
            float Peak;
            float HdrThreshold;
            bool IsHdrContent;
            bool Detect;
            float Padding;
        };
        Texture2D<float4> Input : register(t0);
        RWTexture2D<unorm float4> Output : register(u0);
        RWStructuredBuffer<uint> HdrPixels : register(u1);

        static const float Knee = 0.5;

        float Compress(float x)
        {
            if (x <= Knee)
            {
                return x;
            }
            float s = (x - Knee) / (1 - Knee);
            float w = (Peak - Knee) / (1 - Knee);
            return Knee + (1 - Knee) * s * (1 + s / (w * w)) / (1 + s);
        }

        [numthreads(8, 8, 1)]
        void main(uint2 id : SV_DispatchThreadID)
        {
            if (any(id >= Size))
            {
                return;
            }
            // BT.709 以外的颜色是负数，8 位 SDR 表示不了
            float3 color = max(Input[id].rgb, 0);
            float brightest = max(color.r, max(color.g, color.b));
            if (Detect && brightest > HdrThreshold)
            {
                InterlockedAdd(HdrPixels[0], 1);
            }
            color *= Scale;
            brightest *= Scale;
            if (IsHdrContent && brightest > Knee)
            {
                color *= Compress(brightest) / brightest;
            }
            color = saturate(color);
            color = color <= 0.0031308 ? color * 12.92 : 1.055 * pow(color, 1 / 2.4) - 0.055;
            Output[id] = float4(color, 1);
        }
        """;

    private readonly nint _device, _context, _multithread;

    private nint _shader, _constants;

    /// <summary>超过 SDR 白色的像素数，以及用来读回它的副本。</summary>
    private nint _counter, _counterView, _counterReadback;

    private nint _output, _outputView;

    private int _outputWidth, _outputHeight;

    /// <summary>上一次统计的结果还没读回。</summary>
    private bool _countPending;


    /// <summary>
    /// 画面里是否出现过 HDR 内容。出现后不再变回来：明暗场景之间来回切换算法，录像会忽明忽暗。
    /// </summary>
    public bool IsHdrContent { get; private set; }


    /// <summary>参数的引用计数不变，须在它们释放前先释放本对象。</summary>
    /// <param name="device">ID3D11Device。</param>
    /// <param name="context">ID3D11DeviceContext。</param>
    /// <param name="multithread">ID3D11Multithread，已开启多线程保护。</param>
    /// <exception cref="COMException">显卡不支持计算着色器。</exception>
    public HdrToSdrConverter(nint device, nint context, nint multithread)
    {
        (_device, _context, _multithread) = (device, context, multithread);
        try
        {
            CreateShader();
            var constants = new Interop.D3D11_BUFFER_DESC { ByteWidth = (uint)sizeof(Constants), BindFlags = Interop.D3D11_BIND_CONSTANT_BUFFER };
            Interop.ThrowIfFailed(Interop.CreateBuffer(_device, in constants, out _constants));

            var counter = new Interop.D3D11_BUFFER_DESC
            {
                ByteWidth = sizeof(uint),
                BindFlags = Interop.D3D11_BIND_UNORDERED_ACCESS,
                MiscFlags = Interop.D3D11_RESOURCE_MISC_BUFFER_STRUCTURED,
                StructureByteStride = sizeof(uint),
            };
            Interop.ThrowIfFailed(Interop.CreateBuffer(_device, in counter, out _counter));
            Interop.ThrowIfFailed(Interop.CreateUnorderedAccessView(_device, _counter, out _counterView));

            var readback = new Interop.D3D11_BUFFER_DESC { ByteWidth = sizeof(uint), Usage = Interop.D3D11_USAGE_STAGING, CPUAccessFlags = Interop.D3D11_CPU_ACCESS_READ };
            Interop.ThrowIfFailed(Interop.CreateBuffer(_device, in readback, out _counterReadback));
        }
        catch
        {
            Dispose();
            throw;
        }
    }


    /// <summary>与着色器里的 Params 对应。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public uint Width, Height;
        public float Scale, Peak, HdrThreshold;
        public int IsHdrContent, Detect;
        public float Padding;
    }


    private void CreateShader()
    {
        byte[] source = Encoding.UTF8.GetBytes(Shader);
        int hr = Interop.D3DCompile(source, (nuint)source.Length, null, 0, 0, "main", "cs_5_0", 0, 0, out nint code, out nint errors);
        try
        {
            if (hr < 0 && errors != 0)
            {
                throw new COMException(Marshal.PtrToStringUTF8(Interop.GetBlobPointer(errors)), hr);
            }
            Interop.ThrowIfFailed(hr);
            Interop.ThrowIfFailed(Interop.CreateComputeShader(_device, Interop.GetBlobPointer(code), Interop.GetBlobSize(code), out _shader));
        }
        finally
        {
            Interop.Release(ref code);
            Interop.Release(ref errors);
        }
    }


    /// <summary>转换一帧。</summary>
    /// <param name="texture">捕获到的画面，ID3D11Texture2D，格式为 R16G16B16A16_FLOAT。</param>
    /// <param name="width">画面宽度（像素）。</param>
    /// <param name="height">画面高度（像素）。</param>
    /// <param name="display">画面所在的显示器。</param>
    /// <returns>转换后的 ID3D11Texture2D，格式为 R8G8B8A8_UNORM。归本对象所有，下次转换时会被覆盖。</returns>
    /// <exception cref="COMException">显卡出错。</exception>
    public nint Convert(nint texture, int width, int height, HdrDisplay display)
    {
        EnsureOutput(width, height);
        nint inputView = 0;
        // 编码器在别的线程使用同一个上下文，设置状态到执行这一串调用不能被打断
        Interop.EnterMultithread(_multithread);
        try
        {
            ReadHdrPixels((long)width * height);
            bool detect = !IsHdrContent && !_countPending;
            float white = IsHdrContent ? display.ReferenceWhite : display.SdrWhite;
            var constants = new Constants
            {
                Width = (uint)width,
                Height = (uint)height,
                Scale = ScRgbWhite / white,
                Peak = Math.Max(1.5f, PeakLuminance / white),
                HdrThreshold = (display.SdrWhite + HdrTolerance) / ScRgbWhite,
                IsHdrContent = IsHdrContent ? 1 : 0,
                Detect = detect ? 1 : 0,
            };
            Interop.UpdateSubresource(_context, _constants, &constants);
            if (detect)
            {
                Interop.ClearUnorderedAccessView(_context, _counterView);
            }

            Interop.ThrowIfFailed(Interop.CreateShaderResourceView(_device, texture, out inputView));
            Interop.SetComputeShader(_context, _shader);
            Interop.SetComputeResources(_context, _constants, inputView, _outputView, _counterView);
            Interop.Dispatch(_context, (uint)(width + 7) / 8, (uint)(height + 7) / 8);
            // 必须解除绑定，否则视频处理器读不到输出，捕获的纹理也还不回去
            Interop.SetComputeResources(_context, 0, 0, 0, 0);
            Interop.SetComputeShader(_context, 0);

            if (detect)
            {
                Interop.CopyResource(_context, _counterReadback, _counter);
                _countPending = true;
            }
        }
        finally
        {
            Interop.LeaveMultithread(_multithread);
            Interop.Release(ref inputView);
        }
        return _output;
    }


    /// <summary>
    /// 读回之前统计的像素数，显卡还没算完就等下一帧再读。
    /// 不能在这里等：捕获回调被卡住会丢帧，游戏占满显卡时尤其明显。
    /// </summary>
    /// <param name="totalPixels">画面的总像素数。</param>
    private void ReadHdrPixels(long totalPixels)
    {
        if (!_countPending)
        {
            return;
        }
        int hr = Interop.Map(_context, _counterReadback, Interop.D3D11_MAP_READ, Interop.D3D11_MAP_FLAG_DO_NOT_WAIT, out Interop.D3D11_MAPPED_SUBRESOURCE mapped);
        if (hr == Interop.DXGI_ERROR_WAS_STILL_DRAWING)
        {
            return;
        }
        Interop.ThrowIfFailed(hr);
        uint count = *(uint*)mapped.Data;
        Interop.Unmap(_context, _counterReadback);
        _countPending = false;
        // 零星几个亮点不算
        IsHdrContent = count > totalPixels / 1000;
    }


    private void EnsureOutput(int width, int height)
    {
        if (_output != 0 && (width, height) == (_outputWidth, _outputHeight))
        {
            return;
        }
        Interop.Release(ref _outputView);
        Interop.Release(ref _output);
        // 不能用捕获时常见的 BGRA，D3D11 不允许它作为计算着色器的输出
        const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28;
        var desc = new Interop.D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleCount = 1,
            BindFlags = Interop.D3D11_BIND_UNORDERED_ACCESS | Interop.D3D11_BIND_RENDER_TARGET,
        };
        Interop.ThrowIfFailed(Interop.CreateTexture2D(_device, in desc, out _output));
        Interop.ThrowIfFailed(Interop.CreateUnorderedAccessView(_device, _output, out _outputView));
        (_outputWidth, _outputHeight) = (width, height);
    }


    public void Dispose()
    {
        Interop.Release(ref _outputView);
        Interop.Release(ref _output);
        Interop.Release(ref _counterReadback);
        Interop.Release(ref _counterView);
        Interop.Release(ref _counter);
        Interop.Release(ref _constants);
        Interop.Release(ref _shader);
    }

}

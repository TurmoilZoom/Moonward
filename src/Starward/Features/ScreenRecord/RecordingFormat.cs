using System;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 录像的画面大小和帧率，都受编码器限制。
/// 系统的 H.264 编码器最高只支持到 5.2 级，实测超出一点初始化就会失败、完全录不了，所以要事先降到范围内。
/// </summary>
internal static class RecordingFormat
{

    /// <summary>可选的帧率，见 AppConfig.ScreenRecordFps。</summary>
    public static readonly int[] FpsOptions = [30, 60, 90, 120];

    /// <summary>H.264 硬件编码器普遍支持的最大边长。</summary>
    private const int MaxSize = 4096;

    /// <summary>5.2 级每帧最多的宏块数（一个宏块 16×16 像素），相当于 4096×2304。</summary>
    private const int MaxMacroblocksPerFrame = 36_864;

    /// <summary>5.2 级每秒最多处理的宏块数。</summary>
    private const int MaxMacroblocksPerSecond = 2_073_600;


    private static int GetMacroblocks(int width, int height) => (width + 15) / 16 * ((height + 15) / 16);


    /// <summary>输出画面的大小：编码器支持的范围内与原画面相同，超出时等比缩小。</summary>
    /// <param name="width">原画面宽度（像素）。</param>
    /// <param name="height">原画面高度（像素）。</param>
    public static (int Width, int Height) GetOutputSize(int width, int height)
    {
        double scale = Math.Min(1, (double)MaxSize / Math.Max(width, height));
        while (true)
        {
            // NV12 的色度按 2×2 采样，宽高必须是偶数
            int outputWidth = Math.Max(2, (int)(width * scale) & ~1);
            int outputHeight = Math.Max(2, (int)(height * scale) & ~1);
            if (GetMacroblocks(outputWidth, outputHeight) <= MaxMacroblocksPerFrame)
            {
                return (outputWidth, outputHeight);
            }
            // 边长不是 16 的整数倍时也按一整个宏块算，没法直接求出比例，逐步缩小；只有 3:2、4:3 的 4K 屏会走到这里
            scale *= 0.995;
        }
    }


    /// <summary>
    /// 把帧率限制在编码器能接受的范围内：2560×1440 以下各档都不受影响，3440×1440 最高 90 帧，3840×2160 最高 60 帧。
    /// </summary>
    /// <param name="width">输出画面的宽度（像素）。</param>
    /// <param name="height">输出画面的高度（像素）。</param>
    /// <param name="fps">想要的帧率。</param>
    /// <returns>实际能用的帧率，不超过 <paramref name="fps"/>。</returns>
    public static int LimitFps(int width, int height, int fps)
    {
        int max = Math.Max(1, MaxMacroblocksPerSecond / Math.Max(1, GetMacroblocks(width, height)));
        if (fps <= max)
        {
            return fps;
        }
        // 降到整档，与游戏和显示器的帧率更容易成整数比，画面节奏均匀。
        // 60 帧都达不到时（如 3840×2400 最高 57 帧）不再降到 30，直接用最大值，只少几帧
        int option = Array.FindLast(FpsOptions, x => x <= max);
        return option >= 60 ? option : max;
    }

}

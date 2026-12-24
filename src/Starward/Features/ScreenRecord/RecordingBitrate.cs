using System;

namespace Starward.Features.ScreenRecord;

/// <summary>录像的画质，只影响码率。数值存在设置里，不能改。</summary>
public enum RecordingQuality
{

    /// <summary>省空间。</summary>
    SmallerFile = 0,

    /// <summary>标准。</summary>
    Standard = 1,

    /// <summary>高。</summary>
    High = 2,

}


/// <summary>录像码率的估算。</summary>
internal static class RecordingBitrate
{

    /// <summary>码率下限（bit/s），画面很小时也不低于它。</summary>
    public const uint Min = 4_000_000;

    /// <summary>
    /// 码率上限（bit/s）。即时回放最长 5 分钟，保存的文件不能超过 4 GB（<see cref="ReplayFileWriter"/> 用 32 位偏移），
    /// 按这个上限约 3 GB；要调高就得先解除 4 GB 的限制，否则会保存失败。
    /// </summary>
    public const uint Max = 80_000_000;


    /// <summary>
    /// 按画面大小、帧率和画质估算码率。标准画质每像素约 0.1 bit：1080p60 约 12 Mbps，1440p60 约 22 Mbps；
    /// 省空间是它的 0.6 倍，高是它的 2 倍。
    /// <para/>
    /// 超过 60 帧的部分只按一半计：相邻两帧越接近，每帧需要的码率越少，而且 4K 下按比例算很快就会顶到 <see cref="Max"/>，几档画质变得一样。
    /// </summary>
    /// <param name="width">画面宽度（像素）。</param>
    /// <param name="height">画面高度（像素）。</param>
    /// <param name="fps">帧率。</param>
    /// <param name="quality">画质，不认识的值按标准处理。</param>
    /// <returns>每秒的 bit 数，在 <see cref="Min"/> 与 <see cref="Max"/> 之间。</returns>
    public static uint Estimate(int width, int height, int fps, RecordingQuality quality)
    {
        int weightedFps = fps <= 60 ? fps : 60 + (fps - 60) / 2;
        long standard = (long)width * height * weightedFps / 10;
        long bitrate = quality switch
        {
            RecordingQuality.SmallerFile => standard * 3 / 5,
            RecordingQuality.High => standard * 2,
            _ => standard,
        };
        return (uint)Math.Clamp(bitrate, Min, Max);
    }

}

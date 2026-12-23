using System;

namespace Starward.Features.ScreenRecord;

/// <summary>写入一段声音前要做的调整。</summary>
/// <param name="SilenceFrames">先补多少帧静音。</param>
/// <param name="SkipFrames">从这段声音开头丢掉多少帧。</param>
/// <param name="RepeatLast">末尾是否重复一帧。</param>
internal readonly record struct AudioAdjustment(int SilenceFrames, int SkipFrames, bool RepeatLast);


/// <summary>
/// 让声音与画面对齐。
/// <para/>
/// MP4 里声音的位置由前面累计写入的采样数决定，与采集时间无关：漏一段，后面的声音就全部提前。
/// 这里比较「已写入的长度」和「采集时间」，空缺补静音，重叠丢掉；声卡与系统时钟的细微快慢差异则逐帧修正。
/// </summary>
internal sealed class AudioTimeline
{

    /// <summary>偏差超过这个值视为真的缺了或多了一段声音，一次修正到位。</summary>
    private static readonly TimeSpan GapThreshold = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// 平均偏差超过这个值才开始逐帧修正。时间戳本身有抖动，不留余量会来回增减采样。
    /// </summary>
    private static readonly TimeSpan DriftThreshold = TimeSpan.FromMilliseconds(3);

    /// <summary>平均偏差的平滑系数，按每包 10 ms 算约相当于 0.5 秒的窗口。</summary>
    private const double Smoothing = 0.02;

    private readonly int _sampleRate;

    private double _averageDrift;


    /// <summary>已写入的采样帧数，也就是下一段声音在文件里的起点。</summary>
    public long WrittenFrames { get; private set; }


    /// <param name="sampleRate">采样率。</param>
    public AudioTimeline(int sampleRate)
    {
        _sampleRate = sampleRate;
    }


    /// <summary>计算写入一段声音要做的调整，并把它计入已写入的长度。</summary>
    /// <param name="time">这段声音第一个采样的时间，相对录制起点，可以为负。</param>
    /// <param name="frames">这段声音的采样帧数。</param>
    /// <returns>需要的调整；整段都要丢掉时 <see cref="AudioAdjustment.SkipFrames"/> 等于 <paramref name="frames"/>。</returns>
    public AudioAdjustment Append(TimeSpan time, int frames)
    {
        long expected = ToFrames(time);
        long drift = expected - WrittenFrames;
        AudioAdjustment result;
        // 第一段声音要精确对到画面起点，后面的偏差都以它为准
        if (WrittenFrames == 0 || Math.Abs(drift) > ToFrames(GapThreshold))
        {
            _averageDrift = 0;
            result = drift > 0 ? new AudioAdjustment((int)drift, 0, false) : new AudioAdjustment(0, (int)Math.Min(-drift, frames), false);
        }
        else
        {
            _averageDrift += (drift - _averageDrift) * Smoothing;
            // 每包最多增减一帧（0.2%），远大于实际的时钟差，又小到听不出来
            if (_averageDrift > ToFrames(DriftThreshold))
            {
                _averageDrift--;
                result = new AudioAdjustment(0, 0, true);
            }
            else if (_averageDrift < -ToFrames(DriftThreshold) && frames > 1)
            {
                _averageDrift++;
                result = new AudioAdjustment(0, 1, false);
            }
            else
            {
                result = default;
            }
        }
        WrittenFrames += result.SilenceFrames + frames - result.SkipFrames + (result.RepeatLast ? 1 : 0);
        return result;
    }


    /// <summary>
    /// 把长度补到指定时刻。没有声音时系统可能什么都不送，而写入器会一直攒着画面等声音，内存越占越多。
    /// </summary>
    /// <param name="time">目标时刻，相对录制起点。</param>
    /// <returns>要写入的静音帧数，已经够长时为 0。</returns>
    public int PadTo(TimeSpan time)
    {
        long missing = ToFrames(time) - WrittenFrames;
        if (missing <= 0)
        {
            return 0;
        }
        WrittenFrames += missing;
        return (int)missing;
    }


    private long ToFrames(TimeSpan time) => (long)Math.Round(time.TotalSeconds * _sampleRate);

}

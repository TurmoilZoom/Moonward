using Starward.Features.ScreenRecord;
using System;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 录屏的时间计算：按目标帧率挑帧（<see cref="FrameRateLimiter"/>）与音画对齐（<see cref="AudioTimeline"/>）。
/// </summary>
public class ScreenRecordTimingTests
{

    private const int SampleRate = 48000;

    /// <summary>10 ms 一包，与系统实际的送包节奏一致。</summary>
    private const int PacketFrames = 480;


    [Theory]
    [InlineData(180, 60, 60)]
    [InlineData(144, 60, 60)]
    [InlineData(120, 30, 30)]
    // 源帧率不高于目标时一帧都不能丢
    [InlineData(60, 60, 60)]
    [InlineData(45, 60, 45)]
    public void FrameRate_MatchesTarget(int sourceFps, int targetFps, int expectedFps)
    {
        var limiter = new FrameRateLimiter(targetFps);
        int accepted = Enumerable.Range(0, sourceFps * 10).Count(i => limiter.ShouldAccept(TimeSpan.FromSeconds((double)i / sourceFps)));
        Assert.InRange(accepted, expectedFps * 10 - 1, expectedFps * 10 + 1);
    }


    [Fact]
    public void FrameRate_ToleratesJitter()
    {
        var limiter = new FrameRateLimiter(60);
        var random = new Random(1);
        int accepted = Enumerable.Range(0, 600).Count(i => limiter.ShouldAccept(TimeSpan.FromSeconds(i / 60.0 + (random.NextDouble() - 0.5) * 0.004)));
        Assert.Equal(600, accepted);
    }


    [Fact]
    public void FrameRate_DoesNotCatchUpAfterStall()
    {
        var limiter = new FrameRateLimiter(60);
        limiter.ShouldAccept(TimeSpan.Zero);
        // 卡顿 1 秒后以 180 fps 恢复：0.1 秒内只该收下约 6 帧，而不是把缺的 60 帧追回来
        int accepted = Enumerable.Range(0, 18).Count(i => limiter.ShouldAccept(TimeSpan.FromSeconds(1 + i / 180.0)));
        Assert.InRange(accepted, 6, 7);
    }


    [Fact]
    public void Audio_ContiguousPacketsAreUntouched()
    {
        var timeline = new AudioTimeline(SampleRate);
        for (int i = 0; i < 1000; i++)
        {
            Assert.Equal(default, timeline.Append(TimeSpan.FromMilliseconds(i * 10), PacketFrames));
        }
        Assert.Equal(1000L * PacketFrames, timeline.WrittenFrames);
    }


    [Fact]
    public void Audio_StartIsAlignedExactly()
    {
        // 第一包跨在起点上：起点之前的部分丢掉
        var early = new AudioTimeline(SampleRate);
        Assert.Equal(new AudioAdjustment(0, PacketFrames, false), early.Append(TimeSpan.FromMilliseconds(-20), PacketFrames));
        Assert.Equal(new AudioAdjustment(0, 192, false), early.Append(TimeSpan.FromMilliseconds(-4), PacketFrames));
        Assert.Equal(288, early.WrittenFrames);

        // 第一包晚于起点：即使只晚几毫秒也补上静音
        var late = new AudioTimeline(SampleRate);
        Assert.Equal(new AudioAdjustment(240, 0, false), late.Append(TimeSpan.FromMilliseconds(5), PacketFrames));
        Assert.Equal(720, late.WrittenFrames);
    }


    [Fact]
    public void Audio_GapIsFilledWithSilence()
    {
        var timeline = new AudioTimeline(SampleRate);
        timeline.Append(TimeSpan.Zero, PacketFrames);
        AudioAdjustment adjustment = timeline.Append(TimeSpan.FromMilliseconds(510), PacketFrames);
        Assert.Equal(500 * SampleRate / 1000, adjustment.SilenceFrames);
        Assert.Equal(520L * SampleRate / 1000, timeline.WrittenFrames);
    }


    [Fact]
    public void Audio_LatePacketsAfterPaddingAreSkipped()
    {
        var timeline = new AudioTimeline(SampleRate);
        timeline.Append(TimeSpan.Zero, PacketFrames);
        Assert.Equal(SampleRate - PacketFrames, timeline.PadTo(TimeSpan.FromSeconds(1)));
        Assert.Equal(0, timeline.PadTo(TimeSpan.FromSeconds(0.5)));
        // 补过静音的时段又送来了声音：位置已被占用，丢掉，否则后面全部推迟
        Assert.Equal(PacketFrames, timeline.Append(TimeSpan.FromSeconds(0.9), PacketFrames).SkipFrames);
        Assert.Equal(SampleRate, timeline.WrittenFrames);
    }


    [Theory]
    [InlineData(1.0002)]
    [InlineData(0.9998)]
    public void Audio_ClockDriftIsCorrected(double clockRatio)
    {
        // 声卡时钟快或慢 200 ppm，一小时累计相差 720 ms
        var timeline = new AudioTimeline(SampleRate);
        double maxError = 0;
        for (int i = 0; i < 360_000; i++)
        {
            TimeSpan time = TimeSpan.FromMilliseconds(i * 10 * clockRatio);
            AudioAdjustment adjustment = timeline.Append(time, PacketFrames);
            Assert.True(adjustment.SilenceFrames == 0 && adjustment.SkipFrames <= 1);
            maxError = Math.Max(maxError, Math.Abs(timeline.WrittenFrames / (double)SampleRate - time.TotalSeconds - 0.01));
        }
        Assert.True(maxError < 0.005, $"最大偏差 {maxError * 1000:F1} ms");
    }

}

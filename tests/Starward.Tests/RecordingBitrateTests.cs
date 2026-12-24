using Starward.Features.ScreenRecord;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 录屏码率的估算（<see cref="RecordingBitrate"/>）。
/// </summary>
public class RecordingBitrateTests
{

    /// <summary>从最小的可录窗口到编码器支持的最大边长。</summary>
    public static IEnumerable<object[]> Sizes =>
        from size in new (int Width, int Height)[] { (320, 320), (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160), (4096, 4096) }
        from fps in new[] { 30, 60, 90, 120 }
        select new object[] { size.Width, size.Height, fps };


    /// <summary>加入画质选项之前就是这些码率，标准画质不能变。</summary>
    [Theory]
    [InlineData(1280, 720, 30, 4_000_000)]
    [InlineData(1920, 1080, 30, 6_220_800)]
    [InlineData(1920, 1080, 60, 12_441_600)]
    [InlineData(2560, 1440, 60, 22_118_400)]
    [InlineData(3840, 2160, 60, 49_766_400)]
    [InlineData(4096, 4096, 60, 80_000_000)]
    public void Standard_KeepsOriginalBitrate(int width, int height, int fps, uint expected)
    {
        Assert.Equal(expected, RecordingBitrate.Estimate(width, height, fps, RecordingQuality.Standard));
    }


    [Theory]
    [InlineData(RecordingQuality.SmallerFile, 13_271_040)]
    [InlineData(RecordingQuality.High, 44_236_800)]
    public void Quality_ScalesBitrate(RecordingQuality quality, uint expected)
    {
        Assert.Equal(expected, RecordingBitrate.Estimate(2560, 1440, 60, quality));
    }


    /// <summary>超过 60 帧的部分只按一半计。</summary>
    [Theory]
    [InlineData(90, 27_648_000)]
    [InlineData(120, 33_177_600)]
    public void HighFrameRate_GrowsSlower(int fps, uint expected)
    {
        Assert.Equal(expected, RecordingBitrate.Estimate(2560, 1440, fps, RecordingQuality.Standard));
    }


    /// <summary>帧率选到最高时，4K 的几档画质仍然不同。</summary>
    [Fact]
    public void Quality_StaysDistinctAt4K120()
    {
        uint[] bitrates = [.. Enum.GetValues<RecordingQuality>().Select(x => RecordingBitrate.Estimate(3840, 2160, 120, x))];
        Assert.Equal(bitrates.Length, bitrates.Distinct().Count());
    }


    [Theory]
    [MemberData(nameof(Sizes))]
    public void HigherQuality_NeverLowersBitrate(int width, int height, int fps)
    {
        uint[] bitrates = [.. Enum.GetValues<RecordingQuality>().Order().Select(x => RecordingBitrate.Estimate(width, height, fps, x))];
        Assert.Equal(bitrates.Order(), bitrates);
        Assert.All(bitrates, x => Assert.InRange(x, RecordingBitrate.Min, RecordingBitrate.Max));
    }


    /// <summary>设置里存了不认识的值（如从更新的版本退回来）时按标准处理。</summary>
    [Fact]
    public void UnknownQuality_IsStandard()
    {
        Assert.Equal(RecordingBitrate.Estimate(1920, 1080, 60, RecordingQuality.Standard), RecordingBitrate.Estimate(1920, 1080, 60, (RecordingQuality)9));
    }


    /// <summary>即时回放最长 5 分钟，保存成一个文件时不能超过 4 GB。</summary>
    [Fact]
    public void LongestReplay_FitsIn4GB()
    {
        const long audioBytesPerSecond = 24000;
        Assert.True((RecordingBitrate.Max / 8 + audioBytesPerSecond) * 300 < uint.MaxValue);
    }

}

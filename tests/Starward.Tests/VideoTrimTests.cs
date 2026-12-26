using Starward.Features.ScreenRecord;
using Starward.Features.VideoTrim;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>视频剪辑：读取 MP4 结构（<see cref="Mp4File"/>）和无损截取（<see cref="Mp4Trimmer"/>）。</summary>
public class VideoTrimTests
{

    private const uint Video = 0x76696465, Audio = 0x736F756E;


    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);


    private static (byte[] Data, TimeSpan Duration) Trim(byte[] source, double start, double end)
    {
        using var input = new MemoryStream(source);
        Mp4File file = Mp4File.Read(input);
        var output = new MemoryStream();
        TimeSpan duration = Mp4Trimmer.Write(input, file, Seconds(start), Seconds(end), output);
        return (output.ToArray(), duration);
    }


    [Fact]
    public void Read_FragmentedMp4()
    {
        Mp4File file = Mp4File.Read(new MemoryStream(ScreenRecordReplayTests.CreateFragmentedMp4(10)));
        Assert.Equal(10, file.Duration.TotalSeconds, 3);
        Assert.Equal([0d, 2, 4, 6, 8], file.KeyFrames.Select(x => Math.Round(x.TotalSeconds, 3)));
        Assert.Equal(600, file.Video.Samples.Count);
    }


    [Fact]
    public void Trim_StartsAtEarlierKeyFrameAndEndsAtFrame()
    {
        // 起点 5 秒不是关键帧，提前到 4 秒（第 240 帧）；终点 8.5 秒是第 510 帧
        (byte[] data, TimeSpan duration) = Trim(ScreenRecordReplayTests.CreateFragmentedMp4(10), 5, 8.5);
        Assert.Equal(4.5, duration.TotalSeconds, 3);

        (uint[] samples, uint videoDuration, uint[] keyFrames) = ScreenRecordReplayTests.ReadTrack(data, Video);
        Assert.Equal(Enumerable.Range(240, 270).Select(x => (uint)x), samples);
        Assert.Equal(4.5, videoDuration / 60000d, 3);
        Assert.Equal([1u, 121u, 241u], keyFrames);

        // 声音连续，起点、终点与画面相差不超过半个采样块
        (samples, uint audioDuration, keyFrames) = ScreenRecordReplayTests.ReadTrack(data, Audio);
        Assert.Equal(Enumerable.Range((int)samples[0], samples.Length).Select(x => (uint)x), samples);
        Assert.InRange(samples[0] * 1024d / 48000, 4 - 0.011, 4 + 0.011);
        Assert.InRange(audioDuration / 48000d, 4.5 - 0.022, 4.5 + 0.022);
        Assert.Empty(keyFrames);
    }


    [Fact]
    public void Trim_OutputCanBeTrimmedAgain()
    {
        byte[] first = Trim(ScreenRecordReplayTests.CreateFragmentedMp4(20), 4, 16).Data;
        Assert.Equal(12, Mp4File.Read(new MemoryStream(first)).Duration.TotalSeconds, 3);
        (byte[] second, TimeSpan duration) = Trim(first, 2, 6);
        Assert.Equal(4, duration.TotalSeconds, 3);
        // 两次的起点相加：4 + 2 秒
        Assert.Equal(Enumerable.Range(360, 240).Select(x => (uint)x), ScreenRecordReplayTests.ReadTrack(second, Video).Samples);
        Assert.InRange(ScreenRecordReplayTests.ReadTrack(second, Audio).Samples[0] * 1024d / 48000, 6 - 0.022, 6 + 0.022);
    }


    [Theory]
    [InlineData(0, 100)]
    [InlineData(-5, 10)]
    public void Trim_WholeRangeKeepsEverything(double start, double end)
    {
        (byte[] data, TimeSpan duration) = Trim(ScreenRecordReplayTests.CreateFragmentedMp4(10), start, end);
        Assert.Equal(10, duration.TotalSeconds, 3);
        Assert.Equal(600, ScreenRecordReplayTests.ReadTrack(data, Video).Samples.Length);
    }


    [Fact]
    public void Trim_KeepsAtLeastOneFrame()
    {
        (byte[] data, TimeSpan duration) = Trim(ScreenRecordReplayTests.CreateFragmentedMp4(10, audio: false), 6, 6);
        Assert.Equal([360u], ScreenRecordReplayTests.ReadTrack(data, Video).Samples);
        Assert.True(duration > TimeSpan.Zero);
    }


    [Fact]
    public void Trim_SizeMatchesEstimate()
    {
        byte[] source = ScreenRecordReplayTests.CreateFragmentedMp4(10);
        long estimate = Mp4Trimmer.GetDataSize(Mp4File.Read(new MemoryStream(source)), Seconds(3), Seconds(7));
        byte[] data = Trim(source, 3, 7).Data;
        Assert.Equal(estimate, Mp4Box.Find(data, Mp4Box.MDAT).Length);
    }


    [Fact]
    public void Read_InterruptedRecordingKeepsCompleteFragments()
    {
        byte[] source = ScreenRecordReplayTests.CreateFragmentedMp4(10);
        Mp4File file = Mp4File.Read(new MemoryStream(source[..(source.Length / 2)]));
        Assert.InRange(file.Duration.TotalSeconds, 4, 5.5);
    }


    [Fact]
    public void Read_InvalidFileThrows()
    {
        byte[] normal = Trim(ScreenRecordReplayTests.CreateFragmentedMp4(10), 0, 10).Data;
        // 普通 MP4 缺了后半段数据就不能用了
        Assert.Throws<InvalidDataException>(() => Mp4File.Read(new MemoryStream(normal[..(normal.Length - 100)])));
        Assert.Throws<InvalidDataException>(() => Mp4File.Read(new MemoryStream(new byte[1000])));
        Assert.Throws<InvalidDataException>(() => Mp4File.Read(new MemoryStream()));
        var random = new Random(1);
        byte[] noise = new byte[4096];
        random.NextBytes(noise);
        Assert.Throws<InvalidDataException>(() => Mp4File.Read(new MemoryStream(noise)));
    }


    /// <summary>
    /// 有 B 帧的普通 MP4：解码顺序是 I P B B P B B…，每个采样的内容是它自己的显示序号，声音晚 1 秒开始。
    /// </summary>
    private static byte[] CreateMp4WithBFrames(bool largeOffsets)
    {
        const uint frame = 1000;
        // 借用现成的 moov，只用它的编码参数
        byte[] movie = Mp4File.Read(new MemoryStream(ScreenRecordReplayTests.CreateFragmentedMp4(2))).Movie;
        var video = new Mp4TrackTable { TimeScale = 60000, IsVideo = true, MediaStart = frame };
        var audio = new Mp4TrackTable { TimeScale = 48000, IsVideo = false, Delay = 48000 };
        var data = new List<uint>();
        for (int i = 0; i < 600; i++)
        {
            // 每 60 帧一组，组内除首帧外每 3 帧把 P 提到两个 B 前面；末尾不足 3 帧的按顺序
            int group = i / 60 * 60, k = i % 60;
            int display = k == 0 || k > 57 ? i : group + (k - 1) / 3 * 3 + 1 + ((k - 1) % 3 == 0 ? 2 : (k - 1) % 3 - 1);
            video.Samples.Add(new Mp4TableSample(4, frame, (display - i + 1) * (int)frame, k == 0));
            data.Add((uint)display);
        }
        video.Chunks.Add((0, 600));
        for (int i = 0; i < 400; i++)
        {
            audio.Samples.Add(new Mp4TableSample(4, 1024, 0, true));
            data.Add((uint)i);
        }
        audio.Chunks.Add((2400, 400));

        byte[] header = Mp4MovieWriter.CreateHeader();
        long dataStart = header.Length + Mp4MovieWriter.CreateMovie(movie, [video, audio], 0, largeOffsets).Length + 8;
        var writer = new Mp4BoxWriter();
        long mdat = writer.Begin(Mp4Box.MDAT);
        data.ForEach(writer.U32);
        writer.End(mdat);
        return [.. header, .. Mp4MovieWriter.CreateMovie(movie, [video, audio], dataStart, largeOffsets), .. writer.ToArray()];
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trim_BFramesAndDelayedAudio(bool largeOffsets)
    {
        byte[] source = CreateMp4WithBFrames(largeOffsets);
        Mp4File file = Mp4File.Read(new MemoryStream(source));
        Assert.Equal(10, file.Duration.TotalSeconds, 3);
        Assert.Equal(Enumerable.Range(0, 10).Select(x => (double)x), file.KeyFrames.Select(x => Math.Round(x.TotalSeconds, 3)));

        // 3 秒到 5.55 秒：显示序号 180 到 332
        (byte[] data, TimeSpan duration) = Trim(source, 3, 5.55);
        Assert.Equal(2.55, duration.TotalSeconds, 3);
        Mp4File result = Mp4File.Read(new MemoryStream(data));
        Assert.Equal(2.55, result.Duration.TotalSeconds, 3);
        var frames = result.Video.Samples.Select(x => (Time: result.Video.GetTime(x), Value: (int)Mp4Box.U32(data, (int)x.Offset))).Where(x => x.Time < result.Video.EndTime).OrderBy(x => x.Time).ToList();
        Assert.Equal(Enumerable.Range(180, 153), frames.Select(x => x.Value));
        Assert.Equal(Enumerable.Range(0, 153).Select(x => x * 1000L), frames.Select(x => x.Time));

        // 声音在原文件里晚 1 秒，截取后仍与画面对齐：第 3 秒对应声音自己的第 2 秒
        Mp4Track audio = result.Tracks.Single(x => x.IsAudio);
        Assert.InRange(Mp4Box.U32(data, (int)audio.Samples[0].Offset) * 1024d / 48000, 2 - 0.011, 2 + 0.011);

        // 从头截取时保留声音的延迟
        (data, _) = Trim(source, 0, 4);
        result = Mp4File.Read(new MemoryStream(data));
        audio = result.Tracks.Single(x => x.IsAudio);
        Assert.Equal(1, audio.ToTimeSpan(audio.GetTime(audio.Samples[0])).TotalSeconds, 2);
        Assert.Equal(0u, Mp4Box.U32(data, (int)audio.Samples[0].Offset));
    }


    [Theory]
    [InlineData(0, 0)]
    [InlineData(1.99, 0)]
    [InlineData(2, 2)]
    // 播放器给出的时间换算后可能略早于关键帧
    [InlineData(3.9995, 4)]
    [InlineData(100, 8)]
    public void GetStart_ReturnsKeyFrameNotLater(double start, double expected)
    {
        Mp4File file = Mp4File.Read(new MemoryStream(ScreenRecordReplayTests.CreateFragmentedMp4(10)));
        Assert.Equal(expected, Mp4Trimmer.GetStart(file, Seconds(start)).TotalSeconds, 3);
    }

}

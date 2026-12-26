using Starward.Features.ScreenRecord;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 即时回放（<see cref="ReplayBuffer"/>、<see cref="ReplayFileWriter"/>）与混音（<see cref="AudioMixer"/>）。
/// </summary>
public class ScreenRecordReplayTests
{

    private const uint VideoScale = 60000, AudioScale = 48000;

    private const uint VideoDuration = 1000, AudioDuration = 1024;

    /// <summary>每段 20 帧，2 秒一个关键帧，与实际录制接近。</summary>
    private const int FramesPerFragment = 20, FramesPerKeyFrame = 120;


    #region Replay


    /// <summary>
    /// 生成一段分段式 MP4，结构与系统写出的相同。每个采样的内容是它自己的序号，便于核对取到的是哪些采样。
    /// </summary>
    /// <param name="seconds">时长。</param>
    /// <param name="audio">是否带声音。</param>
    internal static byte[] CreateFragmentedMp4(int seconds, bool audio = true)
    {
        var writer = new Mp4BoxWriter();
        writer.Box(Mp4Box.FTYP, new byte[16]);
        long moov = writer.Begin(Mp4Box.MOOV);
        writer.Box(Mp4Box.MVHD, Fields(25, (3, VideoScale)));
        WriteTrack(writer, 1, 0x76696465, VideoScale);
        if (audio)
        {
            WriteTrack(writer, 2, 0x736F756E, AudioScale);
        }
        long mvex = writer.Begin(Mp4Box.MVEX);
        writer.Box(Mp4Box.TREX, Fields(6, (1, 1), (2, 1)));
        writer.Box(Mp4Box.TREX, Fields(6, (1, 2), (2, 1)));
        writer.End(mvex);
        writer.End(moov);

        int frame = 0, block = 0;
        while (frame < seconds * 60)
        {
            int firstFrame = frame, firstBlock = block;
            frame += FramesPerFragment;
            while (audio && block * (double)AudioDuration / AudioScale < (double)frame * VideoDuration / VideoScale)
            {
                block++;
            }
            int videoCount = frame - firstFrame, audioCount = block - firstBlock;
            // moof 的长度固定，可以直接算出数据的位置
            int moofSize = 8 + 16 + TrafSize(videoCount) + (audio ? TrafSize(audioCount) : 0);
            long dataStart = writer.ToArray().Length + moofSize + 8;

            long moof = writer.Begin(Mp4Box.MOOF);
            writer.Box(0x6D666864, new byte[8]);
            WriteTraf(writer, 1, dataStart, Enumerable.Range(firstFrame, videoCount).Select(i => (VideoDuration, 4u, i % FramesPerKeyFrame == 0 ? 0u : 0x10000u)));
            if (audio)
            {
                WriteTraf(writer, 2, dataStart + videoCount * 4, Enumerable.Range(firstBlock, audioCount).Select(_ => (AudioDuration, 4u, 0u)));
            }
            writer.End(moof);
            long mdat = writer.Begin(Mp4Box.MDAT);
            for (int i = firstFrame; i < frame; i++)
            {
                writer.U32((uint)i);
            }
            for (int i = firstBlock; i < block; i++)
            {
                writer.U32((uint)i);
            }
            writer.End(mdat);
        }
        return writer.ToArray();
    }


    private static int TrafSize(int samples) => 8 + (8 + 16) + (8 + 12 + samples * 16);


    private static void WriteTraf(Mp4BoxWriter writer, uint track, long dataStart, IEnumerable<(uint Duration, uint Size, uint Flags)> samples)
    {
        List<(uint Duration, uint Size, uint Flags)> list = [.. samples];
        long traf = writer.Begin(Mp4Box.TRAF);
        writer.Box(Mp4Box.TFHD, Fields(4, (0, 1), (1, track), (3, (uint)dataStart)));
        long trun = writer.Begin(Mp4Box.TRUN);
        writer.U32(0xF01);
        writer.U32((uint)list.Count);
        writer.U32(0);
        foreach ((uint duration, uint size, uint flags) in list)
        {
            writer.U32(duration);
            writer.U32(size);
            writer.U32(flags);
            writer.U32(0);
        }
        writer.End(trun);
        writer.End(traf);
    }


    private static void WriteTrack(Mp4BoxWriter writer, uint id, uint handler, uint timeScale)
    {
        long trak = writer.Begin(Mp4Box.TRAK);
        writer.Box(Mp4Box.TKHD, Fields(21, (3, id)));
        long mdia = writer.Begin(Mp4Box.MDIA);
        writer.Box(Mp4Box.MDHD, Fields(6, (3, timeScale)));
        writer.Box(Mp4Box.HDLR, Fields(6, (2, handler)));
        long minf = writer.Begin(Mp4Box.MINF);
        long stbl = writer.Begin(Mp4Box.STBL);
        writer.Box(Mp4Box.STSD, Fields(3, (2, id)));
        writer.End(stbl);
        writer.End(minf);
        writer.End(mdia);
        writer.End(trak);
    }


    /// <summary>若干个 32 位字段，没写的为 0。</summary>
    private static byte[] Fields(int count, params (int Index, uint Value)[] values)
    {
        var writer = new Mp4BoxWriter();
        for (int i = 0; i < count; i++)
        {
            writer.U32(values.FirstOrDefault(x => x.Index == i).Value);
        }
        return writer.ToArray();
    }


    /// <summary>按普通 MP4 的采样表读出一条轨道的全部采样序号，以及轨道的总时长和关键帧。</summary>
    internal static (uint[] Samples, uint Duration, uint[] KeyFrames) ReadTrack(byte[] file, uint handler)
    {
        ReadOnlySpan<byte> movie = Mp4Box.Find(file, Mp4Box.MOOV);
        while (Mp4Box.TryRead(ref movie, out uint type, out ReadOnlySpan<byte> trak))
        {
            ReadOnlySpan<byte> mdia = type == Mp4Box.TRAK ? Mp4Box.Find(trak, Mp4Box.MDIA) : default;
            if (mdia.IsEmpty || Mp4Box.U32(Mp4Box.Find(mdia, Mp4Box.HDLR), 8) != handler)
            {
                continue;
            }
            ReadOnlySpan<byte> stbl = Mp4Box.Find(Mp4Box.Find(mdia, Mp4Box.MINF), Mp4Box.STBL);
            ReadOnlySpan<byte> stsc = Mp4Box.Find(stbl, Mp4Box.STSC), stsz = Mp4Box.Find(stbl, Mp4Box.STSZ), stco = Mp4Box.Find(stbl, Mp4Box.STCO);
            ReadOnlySpan<byte> stts = Mp4Box.Find(stbl, Mp4Box.STTS), stss = Mp4Box.Find(stbl, Mp4Box.STSS);

            var samples = new List<uint>();
            uint chunkCount = Mp4Box.U32(stco, 4);
            int run = 0;
            for (uint chunk = 1; chunk <= chunkCount; chunk++)
            {
                if (run + 1 < Mp4Box.U32(stsc, 4) && Mp4Box.U32(stsc, 8 + (run + 1) * 12) <= chunk)
                {
                    run++;
                }
                int position = (int)Mp4Box.U32(stco, 4 + (int)chunk * 4);
                for (uint i = Mp4Box.U32(stsc, 8 + run * 12 + 4); i > 0; i--)
                {
                    int size = (int)Mp4Box.U32(stsz, 12 + samples.Count * 4);
                    samples.Add(Mp4Box.U32(file, position));
                    position += size;
                }
            }
            Assert.Equal(samples.Count, (int)Mp4Box.U32(stsz, 8));

            uint duration = 0, timed = 0;
            for (int i = 0; i < Mp4Box.U32(stts, 4); i++)
            {
                timed += Mp4Box.U32(stts, 8 + i * 8);
                duration += Mp4Box.U32(stts, 8 + i * 8) * Mp4Box.U32(stts, 12 + i * 8);
            }
            Assert.Equal((uint)samples.Count, timed);
            Assert.Equal(duration, Mp4Box.U32(Mp4Box.Find(mdia, Mp4Box.MDHD), 16));

            var keyFrames = new List<uint>();
            for (int i = 0; !stss.IsEmpty && i < Mp4Box.U32(stss, 4); i++)
            {
                keyFrames.Add(Mp4Box.U32(stss, 8 + i * 4));
            }
            return ([.. samples], duration, [.. keyFrames]);
        }
        return ([], 0, []);
    }


    private const uint Video = 0x76696465, Audio = 0x736F756E;


    [Theory]
    // 一次写入、按不整齐的大小拆开写入，结果应当相同
    [InlineData(int.MaxValue)]
    [InlineData(4099)]
    [InlineData(1)]
    public void Replay_KeepsLastSecondsFromKeyFrame(int writeSize)
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        foreach (byte[] part in CreateFragmentedMp4(21).Chunk(writeSize))
        {
            buffer.Append(part);
        }
        Assert.Equal(21, buffer.VideoTime.TotalSeconds, 3);

        var output = new MemoryStream();
        TimeSpan duration = buffer.Save(output);

        // 21 秒处往前 5 秒是第 960 帧，恰好是关键帧
        Assert.Equal(5, duration.TotalSeconds, 3);
        (uint[] samples, uint videoDuration, uint[] keyFrames) = ReadTrack(output.ToArray(), Video);
        Assert.Equal(Enumerable.Range(960, 300).Select(x => (uint)x), samples);
        Assert.Equal(5 * VideoScale, videoDuration);
        Assert.Equal([1u, 121u, 241u], keyFrames);

        // 声音连续，且起点与画面相差不超过半个采样块
        (samples, uint audioDuration, keyFrames) = ReadTrack(output.ToArray(), Audio);
        Assert.Equal(Enumerable.Range((int)samples[0], samples.Length).Select(x => (uint)x), samples);
        Assert.InRange(samples[0] * (double)AudioDuration / AudioScale, 16 - 0.011, 16 + 0.011);
        Assert.InRange((double)audioDuration / AudioScale, 5 - 0.03, 5 + 0.03);
        Assert.Empty(keyFrames);
    }


    [Fact]
    public void Replay_StartsAtEarlierKeyFrameWhenNotAligned()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        buffer.Append(CreateFragmentedMp4(20));
        var output = new MemoryStream();
        // 往前 5 秒是第 900 帧，不是关键帧，从第 840 帧开始，多出 1 秒
        Assert.Equal(6, buffer.Save(output).TotalSeconds, 3);
        Assert.Equal(840u, ReadTrack(output.ToArray(), Video).Samples[0]);
    }


    [Fact]
    public void Replay_ShorterThanDurationIsSavedCompletely()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(30));
        buffer.Append(CreateFragmentedMp4(3));
        var output = new MemoryStream();
        Assert.Equal(3, buffer.Save(output).TotalSeconds, 3);
        Assert.Equal(180, ReadTrack(output.ToArray(), Video).Samples.Length);
    }


    [Fact]
    public void Replay_DropsExpiredFragments()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        byte[] data = CreateFragmentedMp4(60);
        buffer.Append(data);
        // 每秒 60 帧画面、约 47 块声音，各 4 字节；保留 5 秒，最多多留一个关键帧间隔和一两段
        Assert.InRange(buffer.Size, 5 * 107 * 4, 8 * 107 * 4);
    }


    [Fact]
    public void Replay_DurationCanBeChangedWhileBuffering()
    {
        byte[] data = CreateFragmentedMp4(60);
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(20));
        buffer.Append(data);
        long size = buffer.Size;

        // 改短：立即释放多出的部分，留下最近的 5 秒（多出的 1 秒来自关键帧对齐）
        buffer.Duration = TimeSpan.FromSeconds(5);
        Assert.InRange(buffer.Size, 1, size / 2);
        var output = new MemoryStream();
        Assert.Equal(6, buffer.Save(output).TotalSeconds, 3);

        // 改长：已有的内容保留，但丢掉的不会回来
        buffer.Duration = TimeSpan.FromSeconds(20);
        output = new MemoryStream();
        Assert.InRange(buffer.Save(output).TotalSeconds, 6, 9);
    }


    [Fact]
    public void Replay_WorksWithoutAudio()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(4));
        buffer.Append(CreateFragmentedMp4(10, audio: false));
        var output = new MemoryStream();
        Assert.Equal(4, buffer.Save(output).TotalSeconds, 3);
        Assert.Empty(ReadTrack(output.ToArray(), Audio).Samples);
    }


    [Fact]
    public void Replay_EmptyBufferSavesNothing()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        var output = new MemoryStream();
        Assert.Equal(TimeSpan.Zero, buffer.Save(output));
        Assert.Equal(0, output.Length);
    }


    [Fact]
    public void Replay_CanAppendAndDisposeWhileSaving()
    {
        byte[] data = CreateFragmentedMp4(20);
        int half = data.Length / 2;
        var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        buffer.Append(data.AsSpan(0, half));
        var expected = new MemoryStream();
        buffer.Save(expected);

        // 第一次写出时继续追加并释放：正在保存的分段不能被提前释放
        var output = new CallbackStream(() =>
        {
            buffer.Append(data.AsSpan(half));
            buffer.Dispose();
        });
        buffer.Save(output);
        Assert.Equal(ReadTrack(expected.ToArray(), Video).Samples, ReadTrack(output.ToArray(), Video).Samples);
    }


    private sealed class CallbackStream(Action onFirstWrite) : MemoryStream
    {
        private Action? _callback = onFirstWrite;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Action? callback = _callback;
            _callback = null;
            callback?.Invoke();
            base.Write(buffer);
        }
    }


    [Fact]
    public void Replay_RejectsInvalidData()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromSeconds(5));
        Assert.Throws<InvalidDataException>(() => buffer.Append([0, 0, 0, 4, 1, 2, 3, 4]));
    }


    #endregion


    #region Mixer


    private const int SampleRate = 48000;


    /// <summary>收集混音结果，并检查各段首尾相接。</summary>
    private static (AudioMixer Mixer, List<short> Output) CreateMixer(int sources)
    {
        var output = new List<short>();
        var mixer = new AudioMixer(SampleRate, 1, sources, (position, samples) =>
        {
            Assert.Equal(output.Count, position);
            output.AddRange(samples);
        });
        return (mixer, output);
    }


    private static short[] Constant(short value, int count) => [.. Enumerable.Repeat(value, count)];


    [Fact]
    public void Mixer_SingleSourcePassesThrough()
    {
        (AudioMixer mixer, List<short> output) = CreateMixer(1);
        short[] data = [.. Enumerable.Range(0, 480).Select(x => (short)x)];
        mixer.Append(0, TimeSpan.Zero, data, 480);
        Assert.Equal(data, output);
    }


    [Fact]
    public void Mixer_AddsAlignedSourcesAndClamps()
    {
        (AudioMixer mixer, List<short> output) = CreateMixer(2);
        mixer.Append(0, TimeSpan.Zero, Constant(1000, 480), 480);
        // 另一路还没到，不能输出
        Assert.Empty(output);
        mixer.Append(1, TimeSpan.Zero, Constant(200, 480), 480);
        Assert.Equal(Constant(1200, 480), output);

        mixer.Append(1, TimeSpan.FromMilliseconds(10), Constant(30000, 480), 480);
        mixer.Append(0, TimeSpan.FromMilliseconds(10), Constant(30000, 480), 480);
        Assert.Equal(Constant(short.MaxValue, 480), output.Skip(480));
    }


    [Fact]
    public void Mixer_LateSourceIsPlacedAtItsOwnTime()
    {
        (AudioMixer mixer, List<short> output) = CreateMixer(2);
        for (int i = 0; i < 100; i++)
        {
            mixer.Append(0, TimeSpan.FromMilliseconds(i * 10), Constant(100, 480), 480);
        }
        // 第二路从 0.5 秒才开始
        for (int i = 50; i < 100; i++)
        {
            mixer.Append(1, TimeSpan.FromMilliseconds(i * 10), Constant(10, 480), 480);
        }
        Assert.Equal(SampleRate, output.Count);
        Assert.Equal(Constant(100, SampleRate / 2), output.Take(SampleRate / 2));
        Assert.Equal(Constant(110, SampleRate / 2), output.Skip(SampleRate / 2));
    }


    [Fact]
    public void Mixer_PadToFillsMissingSource()
    {
        (AudioMixer mixer, List<short> output) = CreateMixer(2);
        mixer.Append(0, TimeSpan.Zero, Constant(5, 4800), 4800);
        mixer.PadTo(TimeSpan.FromSeconds(3));
        Assert.Equal(SampleRate * 3, output.Count);
        Assert.Equal(Constant(5, 4800), output.Take(4800));
        Assert.All(output.Skip(4800), x => Assert.Equal(0, x));

        // 补过静音的部分迟到了，丢掉而不是整体后移
        mixer.Append(1, TimeSpan.FromSeconds(2.9), Constant(7, 9600), 9600);
        mixer.Append(0, TimeSpan.FromSeconds(3), default, 4800);
        Assert.Equal(Constant(7, 4800), output.Skip(SampleRate * 3));
    }


    #endregion

}

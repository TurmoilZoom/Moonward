using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Starward.Features.ScreenRecord;

/// <summary>即时回放里的一条轨道，以及从 MP4 分段里读出它的采样。</summary>
internal sealed class ReplayTrack
{

    /// <summary>trex 里的默认值，采样表里没写时使用。</summary>
    private uint _defaultDuration, _defaultSize, _defaultFlags;


    public uint Id { get; private init; }

    public bool IsVideo { get; private init; }

    /// <summary>时间刻度：每秒多少单位。</summary>
    public uint TimeScale { get; private init; }

    /// <summary>下一个分段的起始时间。分段里没有写明起始时间时，由每个采样的时长累加得出。</summary>
    public long NextTime { get; private set; }


    public TimeSpan ToTimeSpan(long time) => TimeSpan.FromSeconds((double)time / TimeScale);

    public long FromTimeSpan(TimeSpan time) => (long)Math.Round(time.TotalSeconds * TimeScale);


    /// <summary>从 moov 读出各条轨道，顺序与文件里一致。</summary>
    /// <param name="movie">moov 的内容。</param>
    public static ReplayTrack[] ReadTracks(ReadOnlySpan<byte> movie)
    {
        const uint vide = 0x76696465;
        var tracks = new List<ReplayTrack>();
        ReadOnlySpan<byte> data = movie;
        while (Mp4Box.TryRead(ref data, out uint type, out ReadOnlySpan<byte> body))
        {
            if (type == Mp4Box.TRAK)
            {
                ReadOnlySpan<byte> tkhd = Mp4Box.Find(body, Mp4Box.TKHD);
                ReadOnlySpan<byte> mdia = Mp4Box.Find(body, Mp4Box.MDIA);
                ReadOnlySpan<byte> mdhd = Mp4Box.Find(mdia, Mp4Box.MDHD);
                tracks.Add(new ReplayTrack
                {
                    // 版本 1 的创建、修改时间是 64 位，后面的字段靠后 8 字节
                    Id = Mp4Box.U32(tkhd, tkhd[0] == 1 ? 20 : 12),
                    TimeScale = Mp4Box.U32(mdhd, mdhd[0] == 1 ? 20 : 12),
                    IsVideo = Mp4Box.U32(Mp4Box.Find(mdia, Mp4Box.HDLR), 8) == vide,
                });
            }
        }
        data = Mp4Box.Find(movie, Mp4Box.MVEX);
        while (Mp4Box.TryRead(ref data, out uint type, out ReadOnlySpan<byte> body))
        {
            if (type != Mp4Box.TREX)
            {
                continue;
            }
            uint id = Mp4Box.U32(body, 4);
            if (tracks.Find(x => x.Id == id) is ReplayTrack track)
            {
                track._defaultDuration = Mp4Box.U32(body, 12);
                track._defaultSize = Mp4Box.U32(body, 16);
                track._defaultFlags = Mp4Box.U32(body, 20);
            }
        }
        return [.. tracks];
    }


    /// <summary>从 moof 读出各条轨道的采样，并推进轨道时间。</summary>
    /// <param name="tracks">全部轨道。</param>
    /// <param name="fragment">moof 的内容。</param>
    /// <param name="fragmentStart">moof 在流里的位置。</param>
    /// <param name="dataStart">mdat 内容在流里的位置。</param>
    /// <param name="dataSize">mdat 内容的字节数。</param>
    /// <returns>各条轨道的采样，下标与 <paramref name="tracks"/> 对应。</returns>
    /// <exception cref="InvalidDataException">采样超出了数据范围。</exception>
    public static ReplayRun?[] ReadRuns(ReplayTrack[] tracks, ReadOnlySpan<byte> fragment, long fragmentStart, long dataStart, int dataSize)
    {
        var runs = new ReplayRun?[tracks.Length];
        long position = dataStart;
        while (Mp4Box.TryRead(ref fragment, out uint type, out ReadOnlySpan<byte> body))
        {
            if (type != Mp4Box.TRAF)
            {
                continue;
            }
            ReadOnlySpan<byte> tfhd = Mp4Box.Find(body, Mp4Box.TFHD);
            uint id = Mp4Box.U32(tfhd, 4);
            int index = Array.FindIndex(tracks, x => x.Id == id);
            if (index < 0)
            {
                continue;
            }
            ReplayTrack track = tracks[index];
            uint flags = Mp4Box.U32(tfhd, 0) & 0xFFFFFF;
            int offset = 8;
            long baseOffset = fragmentStart;
            uint duration = track._defaultDuration, size = track._defaultSize, sampleFlags = track._defaultFlags;
            if ((flags & 0x1) != 0) { baseOffset = BinaryPrimitives.ReadInt64BigEndian(tfhd[offset..]); offset += 8; }
            if ((flags & 0x2) != 0) { offset += 4; }
            if ((flags & 0x8) != 0) { duration = Mp4Box.U32(tfhd, offset); offset += 4; }
            if ((flags & 0x10) != 0) { size = Mp4Box.U32(tfhd, offset); offset += 4; }
            if ((flags & 0x20) != 0) { sampleFlags = Mp4Box.U32(tfhd, offset); }

            // 系统写出的分段首尾相接，累加即可；有的软件写明了起始时间，中间可以有空档
            ReadOnlySpan<byte> tfdt = Mp4Box.Find(body, Mp4Box.TFDT);
            if (!tfdt.IsEmpty)
            {
                track.NextTime = tfdt[0] == 1 ? BinaryPrimitives.ReadInt64BigEndian(tfdt[4..]) : Mp4Box.U32(tfdt, 4);
            }

            var samples = new List<ReplaySample>();
            long startTime = track.NextTime;
            while (Mp4Box.TryRead(ref body, out type, out ReadOnlySpan<byte> trun))
            {
                if (type == Mp4Box.TRUN)
                {
                    ReadSamples(trun, baseOffset, dataStart, dataSize, new ReplaySample(0, (int)size, duration, 0, IsSync(sampleFlags)), ref position, samples);
                }
            }
            foreach (ReplaySample sample in samples)
            {
                track.NextTime += sample.Duration;
            }
            if (samples.Count > 0)
            {
                runs[index] = new ReplayRun(startTime, [.. samples]);
            }
        }
        return runs;
    }


    /// <summary>读一张采样表。</summary>
    /// <param name="template">表里没写的字段用它的值。</param>
    /// <param name="position">下一个采样在流里的位置，表里没写起点时接着上一张表。</param>
    private static void ReadSamples(ReadOnlySpan<byte> trun, long baseOffset, long dataStart, int dataSize, ReplaySample template, ref long position, List<ReplaySample> samples)
    {
        uint flags = Mp4Box.U32(trun, 0) & 0xFFFFFF;
        uint count = Mp4Box.U32(trun, 4);
        int offset = 8;
        if ((flags & 0x1) != 0)
        {
            position = baseOffset + (int)Mp4Box.U32(trun, offset);
            offset += 4;
        }
        bool firstIsKeyFrame = template.IsKeyFrame;
        if ((flags & 0x4) != 0)
        {
            firstIsKeyFrame = IsSync(Mp4Box.U32(trun, offset));
            offset += 4;
        }
        for (int i = 0; i < count; i++)
        {
            ReplaySample sample = i == 0 ? template with { IsKeyFrame = firstIsKeyFrame } : template;
            if ((flags & 0x100) != 0) { sample = sample with { Duration = Mp4Box.U32(trun, offset) }; offset += 4; }
            if ((flags & 0x200) != 0) { sample = sample with { Size = (int)Mp4Box.U32(trun, offset) }; offset += 4; }
            if ((flags & 0x400) != 0) { sample = sample with { IsKeyFrame = IsSync(Mp4Box.U32(trun, offset)) }; offset += 4; }
            if ((flags & 0x800) != 0) { sample = sample with { CompositionOffset = (int)Mp4Box.U32(trun, offset) }; offset += 4; }
            long start = position - dataStart;
            if (sample.Size < 0 || start < 0 || start + sample.Size > dataSize)
            {
                throw new InvalidDataException("MP4 sample is out of range.");
            }
            samples.Add(sample with { Offset = (int)start });
            position += sample.Size;
        }
    }


    /// <summary>采样标志里的 sample_is_non_sync_sample 位为 0 表示关键帧。</summary>
    private static bool IsSync(uint sampleFlags) => (sampleFlags & 0x10000) == 0;

}

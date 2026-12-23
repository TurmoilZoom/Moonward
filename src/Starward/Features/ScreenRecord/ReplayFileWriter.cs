using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 把保留下来的分段组装成普通 MP4：编码参数取自原来的 moov，采样表重新生成并放在文件开头，压缩数据原样照抄。
/// </summary>
internal static class ReplayFileWriter
{

    /// <summary>一条轨道在输出文件里的内容。</summary>
    private sealed class TrackTable
    {

        public List<ReplaySample> Samples { get; } = [];

        /// <summary>每块在文件里的位置（相对数据起点）和采样数。同一分段里同一轨道的采样是连续的，作为一块。</summary>
        public List<(long Offset, int Count)> Chunks { get; } = [];

        /// <summary>总时长，单位是轨道的时间刻度。</summary>
        public long Duration => Samples.Sum(x => (long)x.Duration);

    }


    /// <summary>
    /// 第一个分段是否已经过期：去掉它以后，仍能从某个关键帧开始凑够要保留的时长，且那一刻的声音也还在。
    /// </summary>
    /// <param name="tracks">轨道。</param>
    /// <param name="fragments">现有的分段。</param>
    /// <param name="duration">要保留的时长。</param>
    public static bool CanRemoveFirst(ReplayTrack[] tracks, List<ReplayFragment> fragments, TimeSpan duration)
    {
        int video = Array.FindIndex(tracks, x => x.IsVideo);
        if (video < 0)
        {
            return false;
        }
        long limit = tracks[video].NextTime - tracks[video].FromTimeSpan(duration);
        // 取最晚的一个：较早的关键帧可能缺了开头一点声音，只看它会一直判定为不能丢，缓冲越积越多
        long? keyFrame = null;
        foreach (ReplayFragment fragment in fragments.Skip(1))
        {
            if (fragment.Runs[video] is ReplayRun run)
            {
                if (run.StartTime > limit)
                {
                    break;
                }
                keyFrame = FindKeyFrame(run, limit, last: true) ?? keyFrame;
            }
        }
        return keyFrame is long time && HasAudioAt(tracks, fragments[1], tracks[video].ToTimeSpan(time));
    }


    /// <summary>从指定分段开始是否覆盖某一时刻的声音。各轨道在分段里的起止并不对齐，声音可能在前一个分段里。</summary>
    private static bool HasAudioAt(ReplayTrack[] tracks, ReplayFragment first, TimeSpan time)
    {
        for (int t = 0; t < tracks.Length; t++)
        {
            if (!tracks[t].IsVideo && first.Runs[t] is ReplayRun run && tracks[t].ToTimeSpan(run.StartTime) > time)
            {
                return false;
            }
        }
        return true;
    }


    /// <summary>找不晚于 <paramref name="limit"/> 的关键帧。</summary>
    /// <param name="run">采样。</param>
    /// <param name="limit">时刻，单位是轨道的时间刻度。</param>
    /// <param name="last">true 找最后一个，false 找第一个。</param>
    /// <returns>关键帧的时间，没有时为 null。</returns>
    private static long? FindKeyFrame(ReplayRun run, long limit, bool last)
    {
        long? result = null;
        long time = run.StartTime;
        foreach (ReplaySample sample in run.Samples)
        {
            if (time > limit || (result.HasValue && !last))
            {
                break;
            }
            if (sample.IsKeyFrame)
            {
                result = time;
            }
            time += sample.Duration;
        }
        return result;
    }


    /// <summary>写出 MP4。</summary>
    /// <param name="output">输出流，只顺序写入。</param>
    /// <param name="movie">原来的 moov 内容。</param>
    /// <param name="tracks">轨道。</param>
    /// <param name="fragments">分段，时间上连续。</param>
    /// <param name="duration">写出最后多长。从不晚于那一刻的最近一个关键帧开始，会略长一些；内容不够长时写出全部。</param>
    /// <returns>写出的时长；没有可以作为起点的关键帧时为零，什么都不写。</returns>
    /// <exception cref="InvalidDataException">超过 4 GB。</exception>
    public static TimeSpan Write(Stream output, ReadOnlySpan<byte> movie, ReplayTrack[] tracks, IReadOnlyList<ReplayFragment> fragments, TimeSpan duration)
    {
        int video = Array.FindIndex(tracks, x => x.IsVideo);
        if (video < 0 || FindStart(tracks[video], video, fragments, duration) is not TimeSpan start)
        {
            return TimeSpan.Zero;
        }

        TrackTable[] tables = [.. tracks.Select(_ => new TrackTable())];
        var ranges = new List<(ReplayFragment Fragment, int Offset, int Size)>();
        long dataSize = 0;
        foreach (ReplayFragment fragment in fragments)
        {
            for (int t = 0; t < tracks.Length; t++)
            {
                if (fragment.Runs[t] is not ReplayRun run)
                {
                    continue;
                }
                int skip = CountBefore(run, tracks[t], start);
                if (skip == run.Samples.Length)
                {
                    continue;
                }
                ReplaySample first = run.Samples[skip], last = run.Samples[^1];
                int size = last.Offset + last.Size - first.Offset;
                tables[t].Chunks.Add((dataSize, run.Samples.Length - skip));
                tables[t].Samples.AddRange(run.Samples.AsSpan(skip));
                ranges.Add((fragment, first.Offset, size));
                dataSize += size;
            }
        }

        const int mdatHeaderSize = 8;
        byte[] header = CreateHeader();
        // 采样表的长度与其中填什么位置无关，先生成一遍得到长度，再填真正的位置
        long dataStart = header.Length + CreateMovie(movie, tracks, tables, 0).Length + mdatHeaderSize;
        if (dataStart + dataSize > uint.MaxValue)
        {
            throw new InvalidDataException("The replay is too large.");
        }
        output.Write(header);
        output.Write(CreateMovie(movie, tracks, tables, dataStart));
        Span<byte> mdat = stackalloc byte[mdatHeaderSize];
        BinaryPrimitives.WriteUInt32BigEndian(mdat, (uint)(dataSize + mdatHeaderSize));
        BinaryPrimitives.WriteUInt32BigEndian(mdat[4..], Mp4Box.MDAT);
        output.Write(mdat);
        foreach ((ReplayFragment fragment, int offset, int size) in ranges)
        {
            output.Write(fragment.Data.Slice(offset, size));
        }
        return tracks[video].ToTimeSpan(tables[video].Duration);
    }


    /// <summary>录像从哪一刻开始：最近的、能凑够时长的关键帧；内容不够长时是最早的关键帧。</summary>
    private static TimeSpan? FindStart(ReplayTrack track, int index, IReadOnlyList<ReplayFragment> fragments, TimeSpan duration)
    {
        List<ReplayRun> runs = [.. fragments.Select(x => x.Runs[index]).OfType<ReplayRun>()];
        if (runs.Count == 0)
        {
            return null;
        }
        // 不能用 track.NextTime：保存期间还在追加，它会继续往前走
        long end = runs[^1].StartTime + runs[^1].Samples.Sum(x => (long)x.Duration);
        long limit = end - track.FromTimeSpan(duration);
        long? start = null;
        foreach (ReplayRun run in runs)
        {
            start = FindKeyFrame(run, limit, last: true) ?? start ?? FindKeyFrame(run, long.MaxValue, last: false);
        }
        return start is long time ? track.ToTimeSpan(time) : null;
    }


    /// <summary>有多少个采样在起点之前。声音按 21 ms 一段切开，取最接近起点的那一段。</summary>
    private static int CountBefore(ReplayRun run, ReplayTrack track, TimeSpan start)
    {
        long limit = track.FromTimeSpan(start);
        long time = run.StartTime;
        int count = 0;
        foreach (ReplaySample sample in run.Samples)
        {
            if (time + sample.Duration / 2 >= limit)
            {
                break;
            }
            time += sample.Duration;
            count++;
        }
        return count;
    }


    private static byte[] CreateHeader()
    {
        const uint mp42 = 0x6D703432, isom = 0x69736F6D;
        var writer = new Mp4BoxWriter();
        long start = writer.Begin(Mp4Box.FTYP);
        writer.U32(mp42);
        writer.U32(0);
        writer.U32(mp42);
        writer.U32(isom);
        writer.End(start);
        return writer.ToArray();
    }


    private static byte[] CreateMovie(ReadOnlySpan<byte> movie, ReplayTrack[] tracks, TrackTable[] tables, long dataStart)
    {
        ReadOnlySpan<byte> mvhd = Mp4Box.Find(movie, Mp4Box.MVHD);
        uint movieTimeScale = Mp4Box.U32(mvhd, mvhd[0] == 1 ? 20 : 12);
        ulong[] durations = [.. tracks.Select((track, i) => (ulong)(tables[i].Duration * (double)movieTimeScale / track.TimeScale))];

        var writer = new Mp4BoxWriter();
        long start = writer.Begin(Mp4Box.MOOV);
        int index = 0;
        while (Mp4Box.TryRead(ref movie, out uint type, out ReadOnlySpan<byte> body))
        {
            switch (type)
            {
                case Mp4Box.MVHD:
                    writer.Box(type, SetTime(body, 16, 24, durations.Max()));
                    break;
                case Mp4Box.TRAK:
                    // 没有采样的轨道写进去，有的播放器会当成文件损坏
                    if (tables[index].Samples.Count > 0)
                    {
                        WriteTrack(writer, type, body, tables[index], durations[index], dataStart, tracks[index].IsVideo);
                    }
                    index++;
                    break;
                case Mp4Box.MVEX:
                    // 有它就表示后面还有分段
                    break;
                default:
                    writer.Box(type, body);
                    break;
            }
        }
        writer.End(start);
        return writer.ToArray();
    }


    /// <summary>逐层复制轨道，只替换时长和采样表。</summary>
    private static void WriteTrack(Mp4BoxWriter writer, uint container, ReadOnlySpan<byte> data, TrackTable table, ulong movieDuration, long dataStart, bool isVideo)
    {
        long start = writer.Begin(container);
        while (Mp4Box.TryRead(ref data, out uint type, out ReadOnlySpan<byte> body))
        {
            switch (type)
            {
                case Mp4Box.TKHD:
                    writer.Box(type, SetTime(body, 20, 28, movieDuration));
                    break;
                case Mp4Box.MDHD:
                    writer.Box(type, SetTime(body, 16, 24, (ulong)table.Duration));
                    break;
                case Mp4Box.EDTS:
                    // 剪辑表按原来的起点写，截取之后不再适用
                    break;
                case Mp4Box.MDIA or Mp4Box.MINF:
                    WriteTrack(writer, type, body, table, movieDuration, dataStart, isVideo);
                    break;
                case Mp4Box.STBL:
                    long stbl = writer.Begin(type);
                    writer.Box(Mp4Box.STSD, Mp4Box.Find(body, Mp4Box.STSD));
                    WriteSampleTables(writer, table, dataStart, isVideo);
                    writer.End(stbl);
                    break;
                default:
                    writer.Box(type, body);
                    break;
            }
        }
        writer.End(start);
    }


    /// <summary>更新时间信息：创建和修改时间改为现在（原来是开始缓冲的时间，可能在几小时前），时长改为实际时长。</summary>
    /// <param name="body">mvhd、tkhd 或 mdhd 的内容。</param>
    /// <param name="offset32">版本 0（32 位）里时长的位置。</param>
    /// <param name="offset64">版本 1（64 位）里时长的位置。</param>
    /// <param name="duration">时长。</param>
    private static byte[] SetTime(ReadOnlySpan<byte> body, int offset32, int offset64, ulong duration)
    {
        byte[] result = body.ToArray();
        // MP4 的时间从 1904 年算起
        ulong now = (ulong)(DateTime.UtcNow - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        if (result[0] == 1)
        {
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(4), now);
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(12), now);
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(offset64), duration);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4), (uint)now);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8), (uint)now);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(offset32), (uint)duration);
        }
        return result;
    }


    #region Sample Table


    private static void WriteSampleTables(Mp4BoxWriter writer, TrackTable table, long dataStart, bool isVideo)
    {
        List<ReplaySample> samples = table.Samples;

        WriteTable(writer, Mp4Box.STTS, 0, 2, MergeRepeated(samples.Select(x => x.Duration)));
        if (samples.Exists(x => x.CompositionOffset != 0))
        {
            // 版本 1 允许负偏移
            WriteTable(writer, Mp4Box.CTTS, 1, 2, MergeRepeated(samples.Select(x => (uint)x.CompositionOffset)));
        }
        if (isVideo)
        {
            WriteTable(writer, Mp4Box.STSS, 0, 1, [.. samples.Index().Where(x => x.Item.IsKeyFrame).Select(x => (uint)x.Index + 1)]);
        }

        // 采样数相同的相邻块合并成一项：起始块号、每块采样数、编码参数序号
        var chunkRuns = new List<uint>();
        for (int i = 0; i < table.Chunks.Count; i++)
        {
            if (i == 0 || table.Chunks[i].Count != table.Chunks[i - 1].Count)
            {
                chunkRuns.AddRange([(uint)i + 1, (uint)table.Chunks[i].Count, 1]);
            }
        }
        WriteTable(writer, Mp4Box.STSC, 0, 3, chunkRuns);

        long stsz = writer.Begin(Mp4Box.STSZ);
        writer.U32(0);
        writer.U32(0);
        writer.U32((uint)samples.Count);
        samples.ForEach(x => writer.U32((uint)x.Size));
        writer.End(stsz);

        WriteTable(writer, Mp4Box.STCO, 0, 1, [.. table.Chunks.Select(x => (uint)(dataStart + x.Offset))]);
    }


    /// <summary>把相邻的相同值合并成（个数，值）。</summary>
    private static List<uint> MergeRepeated(IEnumerable<uint> values)
    {
        var result = new List<uint>();
        foreach (uint value in values)
        {
            if (result.Count > 0 && result[^1] == value)
            {
                result[^2]++;
            }
            else
            {
                result.AddRange([1, value]);
            }
        }
        return result;
    }


    /// <param name="fields">每一项有几个字段。</param>
    private static void WriteTable(Mp4BoxWriter writer, uint type, uint version, int fields, List<uint> values)
    {
        long start = writer.Begin(type);
        writer.U32(version << 24);
        writer.U32((uint)(values.Count / fields));
        values.ForEach(writer.U32);
        writer.End(start);
    }


    #endregion

}

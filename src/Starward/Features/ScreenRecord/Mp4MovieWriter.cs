using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.ScreenRecord;

/// <summary>写进采样表的一个采样。</summary>
/// <param name="Size">字节数。</param>
/// <param name="Duration">时长，单位是轨道的时间刻度。</param>
/// <param name="CompositionOffset">显示时间相对解码时间的偏移，没有 B 帧时为 0。</param>
/// <param name="IsKeyFrame">是否为关键帧。</param>
internal readonly record struct Mp4TableSample(int Size, uint Duration, int CompositionOffset, bool IsKeyFrame);


/// <summary>一条轨道在输出文件里的内容。</summary>
internal sealed class Mp4TrackTable
{

    /// <summary>时间刻度：每秒多少单位。</summary>
    public required uint TimeScale { get; init; }

    public required bool IsVideo { get; init; }

    /// <summary>采样。为空时不写这条轨道。</summary>
    public List<Mp4TableSample> Samples { get; } = [];

    /// <summary>每块在文件里的位置（相对数据起点）和采样数。同一块里的采样首尾相接。</summary>
    public List<(long Offset, int Count)> Chunks { get; } = [];

    /// <summary>比其他轨道晚多久开始，单位是轨道的时间刻度。</summary>
    public long Delay { get; set; }

    /// <summary>从轨道的哪一刻开始显示，单位是轨道的时间刻度。有 B 帧时第一帧的显示时间不是 0，需要跳过前面的空档。</summary>
    public long MediaStart { get; set; }

    /// <summary>显示多长，单位是轨道的时间刻度；为 0 时等于总时长。</summary>
    public long MediaDuration { get; set; }

    /// <summary>总时长，单位是轨道的时间刻度。</summary>
    public long Duration => Samples.Sum(x => (long)x.Duration);

}


/// <summary>
/// 生成普通 MP4 的文件头：编码参数取自原来的 moov，采样表重新生成。即时回放和视频剪辑共用，两者都原样照抄压缩数据、不重新编码。
/// </summary>
internal static class Mp4MovieWriter
{

    public static byte[] CreateHeader()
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


    /// <summary>生成 moov。长度只取决于采样数和 <paramref name="largeOffsets"/>，与 <paramref name="dataStart"/> 无关。</summary>
    /// <param name="movie">原来的 moov 内容。</param>
    /// <param name="tables">各条轨道的内容，下标与 <paramref name="movie"/> 里的轨道对应。</param>
    /// <param name="dataStart">压缩数据在文件里的起点。</param>
    /// <param name="largeOffsets">位置用 64 位记录，文件超过 4 GB 时需要。</param>
    /// <param name="keepCreationTime">保留原来的创建时间；否则改为现在。</param>
    /// <returns>完整的 moov，含 box 头。</returns>
    public static byte[] CreateMovie(ReadOnlySpan<byte> movie, Mp4TrackTable[] tables, long dataStart, bool largeOffsets = false, bool keepCreationTime = false)
    {
        ReadOnlySpan<byte> mvhd = Mp4Box.Find(movie, Mp4Box.MVHD);
        uint movieTimeScale = Mp4Box.U32(mvhd, mvhd[0] == 1 ? 20 : 12);
        ulong[] durations = [.. tables.Select(x => ToMovieTime(x, x.Delay + GetMediaDuration(x), movieTimeScale))];

        var writer = new Mp4BoxWriter();
        long start = writer.Begin(Mp4Box.MOOV);
        int index = 0;
        while (Mp4Box.TryRead(ref movie, out uint type, out ReadOnlySpan<byte> body))
        {
            switch (type)
            {
                case Mp4Box.MVHD:
                    writer.Box(type, SetTime(body, 16, 24, durations.Max(), keepCreationTime));
                    break;
                case Mp4Box.TRAK:
                    // 没有采样的轨道写进去，有的播放器会当成文件损坏
                    if (tables[index].Samples.Count > 0)
                    {
                        WriteTrack(writer, type, body, tables[index], durations[index], movieTimeScale, dataStart, largeOffsets, keepCreationTime);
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


    private static long GetMediaDuration(Mp4TrackTable table)
    {
        return table.MediaDuration > 0 ? table.MediaDuration : table.Duration;
    }


    private static ulong ToMovieTime(Mp4TrackTable table, long time, uint movieTimeScale)
    {
        return (ulong)(time * (double)movieTimeScale / table.TimeScale);
    }


    /// <summary>逐层复制轨道，只替换时长、剪辑表和采样表。</summary>
    private static void WriteTrack(Mp4BoxWriter writer, uint container, ReadOnlySpan<byte> data, Mp4TrackTable table, ulong movieDuration, uint movieTimeScale, long dataStart, bool largeOffsets, bool keepCreationTime)
    {
        long start = writer.Begin(container);
        while (Mp4Box.TryRead(ref data, out uint type, out ReadOnlySpan<byte> body))
        {
            switch (type)
            {
                case Mp4Box.TKHD:
                    writer.Box(type, SetTime(body, 20, 28, movieDuration, keepCreationTime));
                    WriteEditList(writer, table, movieTimeScale);
                    break;
                case Mp4Box.MDHD:
                    writer.Box(type, SetTime(body, 16, 24, (ulong)table.Duration, keepCreationTime));
                    break;
                case Mp4Box.EDTS or Mp4Box.TREF:
                    // 剪辑表按原来的起点写，截取之后不再适用，上面已重新生成；对其他轨道的引用可能指向没有写出的轨道
                    break;
                case Mp4Box.MDIA or Mp4Box.MINF:
                    WriteTrack(writer, type, body, table, movieDuration, movieTimeScale, dataStart, largeOffsets, keepCreationTime);
                    break;
                case Mp4Box.STBL:
                    long stbl = writer.Begin(type);
                    writer.Box(Mp4Box.STSD, Mp4Box.Find(body, Mp4Box.STSD));
                    WriteSampleTables(writer, table, dataStart, largeOffsets);
                    writer.End(stbl);
                    break;
                default:
                    writer.Box(type, body);
                    break;
            }
        }
        writer.End(start);
    }


    /// <summary>写剪辑表：先空出延迟的时间，再从指定时刻开始显示。从头显示、没有延迟时不需要。</summary>
    private static void WriteEditList(Mp4BoxWriter writer, Mp4TrackTable table, uint movieTimeScale)
    {
        if (table.Delay == 0 && table.MediaStart == 0)
        {
            return;
        }
        const uint normalRate = 0x10000;
        List<uint> entries = [];
        if (table.Delay > 0)
        {
            // 起点填 -1 表示空白
            entries.AddRange([checked((uint)ToMovieTime(table, table.Delay, movieTimeScale)), uint.MaxValue, normalRate]);
        }
        entries.AddRange([checked((uint)ToMovieTime(table, GetMediaDuration(table), movieTimeScale)), checked((uint)table.MediaStart), normalRate]);
        long edts = writer.Begin(Mp4Box.EDTS);
        WriteTable(writer, Mp4Box.ELST, 0, 3, entries);
        writer.End(edts);
    }


    /// <summary>更新时间信息：时长改为实际时长，修改时间改为现在。</summary>
    /// <param name="body">mvhd、tkhd 或 mdhd 的内容。</param>
    /// <param name="offset32">版本 0（32 位）里时长的位置。</param>
    /// <param name="offset64">版本 1（64 位）里时长的位置。</param>
    /// <param name="duration">时长。</param>
    /// <param name="keepCreationTime">保留原来的创建时间。即时回放的原值是开始缓冲的时间，可能在几小时前，要改为现在。</param>
    private static byte[] SetTime(ReadOnlySpan<byte> body, int offset32, int offset64, ulong duration, bool keepCreationTime)
    {
        byte[] result = body.ToArray();
        // MP4 的时间从 1904 年算起
        ulong now = (ulong)(DateTime.UtcNow - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        if (result[0] == 1)
        {
            if (!keepCreationTime)
            {
                BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(4), now);
            }
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(12), now);
            BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(offset64), duration);
        }
        else
        {
            if (!keepCreationTime)
            {
                BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4), (uint)now);
            }
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8), (uint)now);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(offset32), (uint)duration);
        }
        return result;
    }


    #region Sample Table


    private static void WriteSampleTables(Mp4BoxWriter writer, Mp4TrackTable table, long dataStart, bool largeOffsets)
    {
        List<Mp4TableSample> samples = table.Samples;

        WriteTable(writer, Mp4Box.STTS, 0, 2, MergeRepeated(samples.Select(x => x.Duration)));
        if (samples.Exists(x => x.CompositionOffset != 0))
        {
            // 版本 1 允许负偏移
            WriteTable(writer, Mp4Box.CTTS, 1, 2, MergeRepeated(samples.Select(x => (uint)x.CompositionOffset)));
        }
        if (table.IsVideo)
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

        if (largeOffsets)
        {
            WriteTable(writer, Mp4Box.CO64, 0, 2, [.. table.Chunks.SelectMany(x => new[] { (uint)((dataStart + x.Offset) >> 32), (uint)(dataStart + x.Offset) })]);
        }
        else
        {
            WriteTable(writer, Mp4Box.STCO, 0, 1, [.. table.Chunks.Select(x => (uint)(dataStart + x.Offset))]);
        }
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

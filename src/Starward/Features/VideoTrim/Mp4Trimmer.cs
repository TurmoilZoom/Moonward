using Starward.Features.ScreenRecord;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Starward.Features.VideoTrim;

/// <summary>
/// 截取 MP4 的一段，压缩数据原样照抄、不重新编码，画质不变。
/// <para/>
/// 画面只能从关键帧开始解码，所以起点会提前到最近的关键帧；终点精确到帧。
/// </summary>
internal static class Mp4Trimmer
{

    /// <summary>一段首尾相接、属于同一轨道的采样，对应输出文件里的一块。</summary>
    private sealed class Chunk(Mp4TrackTable table, int index, long offset)
    {
        public Mp4TrackTable Table { get; } = table;

        /// <summary>在 <see cref="Mp4TrackTable.Chunks"/> 里的下标。</summary>
        public int Index { get; } = index;

        /// <summary>在原文件里的位置。</summary>
        public long Offset { get; } = offset;

        public long Size { get; set; }

        public int Count { get; set; }
    }


    /// <summary>实际的起点：不晚于 <paramref name="start"/> 的最近一个关键帧。</summary>
    /// <param name="file">视频。</param>
    /// <param name="start">想要的起点。</param>
    public static TimeSpan GetStart(Mp4File file, TimeSpan start)
    {
        // 界面上的时间来自播放器，换算后可能比关键帧早一点点
        TimeSpan limit = start + TimeSpan.FromMilliseconds(1);
        TimeSpan result = file.KeyFrames[0];
        foreach (TimeSpan time in file.KeyFrames)
        {
            if (time > limit)
            {
                break;
            }
            result = time;
        }
        return result;
    }


    /// <summary>截取后的大小（字节），不含文件头。</summary>
    /// <param name="file">视频。</param>
    /// <param name="start">起点，会提前到关键帧。</param>
    /// <param name="end">终点。</param>
    public static long GetDataSize(Mp4File file, TimeSpan start, TimeSpan end)
    {
        long size = 0;
        start = GetStart(file, start);
        foreach (Mp4Track track in GetOutputTracks(file))
        {
            (int first, int count) = Select(track, start, end);
            for (int i = first; i < first + count; i++)
            {
                size += track.Samples[i].Size;
            }
        }
        return size;
    }


    /// <summary>写出截取后的 MP4。</summary>
    /// <param name="input">原文件，与 <paramref name="file"/> 是同一个。</param>
    /// <param name="file">原文件的结构。</param>
    /// <param name="start">起点，会提前到关键帧，见 <see cref="GetStart"/>。</param>
    /// <param name="end">终点。</param>
    /// <param name="output">输出流，只顺序写入。</param>
    /// <param name="progress">进度，0 到 1。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <returns>截取后画面的时长。</returns>
    public static TimeSpan Write(Stream input, Mp4File file, TimeSpan start, TimeSpan end, Stream output, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        start = GetStart(file, start);
        Mp4TrackTable[] tables = [.. file.Tracks.Select(x => new Mp4TrackTable { TimeScale = x.TimeScale, IsVideo = x.IsVideo })];
        var chunks = new List<Chunk>();
        foreach (Mp4Track track in GetOutputTracks(file))
        {
            AddTrack(track, tables[Array.IndexOf(file.Tracks, track)], start, end, chunks);
        }

        // 按原来的先后顺序写，画面和声音保持交错；表里仍按采样的顺序排列
        chunks.Sort((x, y) => x.Offset.CompareTo(y.Offset));
        long dataSize = 0;
        foreach (Chunk chunk in chunks)
        {
            chunk.Table.Chunks[chunk.Index] = (dataSize, chunk.Count);
            dataSize += chunk.Size;
        }

        byte[] header = Mp4MovieWriter.CreateHeader();
        // 采样表的长度与其中填什么位置无关，先生成一遍得到长度，再填真正的位置
        int mdatHeaderSize = 8;
        long dataStart = header.Length + Mp4MovieWriter.CreateMovie(file.Movie, tables, 0).Length + mdatHeaderSize;
        bool large = dataStart + dataSize > uint.MaxValue;
        if (large)
        {
            mdatHeaderSize = 16;
            dataStart = header.Length + Mp4MovieWriter.CreateMovie(file.Movie, tables, 0, largeOffsets: true).Length + mdatHeaderSize;
        }
        output.Write(header);
        output.Write(Mp4MovieWriter.CreateMovie(file.Movie, tables, dataStart, large, keepCreationTime: true));
        Span<byte> mdat = stackalloc byte[mdatHeaderSize];
        BinaryPrimitives.WriteUInt32BigEndian(mdat, large ? 1 : (uint)(dataSize + mdatHeaderSize));
        BinaryPrimitives.WriteUInt32BigEndian(mdat[4..], Mp4Box.MDAT);
        if (large)
        {
            BinaryPrimitives.WriteInt64BigEndian(mdat[8..], dataSize + mdatHeaderSize);
        }
        output.Write(mdat);
        CopyData(input, chunks, dataSize, output, progress, cancellationToken);

        Mp4TrackTable video = tables[Array.IndexOf(file.Tracks, file.Video)];
        return file.Video.ToTimeSpan(video.MediaDuration);
    }


    /// <summary>要写出的轨道：画面和全部声音。封面图、字幕、时间码等不写。</summary>
    private static IEnumerable<Mp4Track> GetOutputTracks(Mp4File file)
    {
        return file.Tracks.Where(x => x == file.Video || x.IsAudio);
    }


    /// <summary>选出一段时间内的采样。</summary>
    /// <param name="track">轨道。</param>
    /// <param name="start">起点，必须是 <see cref="GetStart"/> 的结果。</param>
    /// <param name="end">终点。</param>
    /// <returns>第一个采样的下标和个数。</returns>
    private static (int First, int Count) Select(Mp4Track track, TimeSpan start, TimeSpan end)
    {
        long startTime = track.FromTimeSpan(start), endTime = Math.Min(track.FromTimeSpan(end), track.EndTime);
        int first = -1, last = -1;
        for (int i = 0; i < track.Samples.Count; i++)
        {
            Mp4Sample sample = track.Samples[i];
            long time = track.GetTime(sample);
            if (track.IsVideo)
            {
                // 换算成 TimeSpan 再换回来有不到一个单位的误差
                if (sample.IsKeyFrame && time <= startTime + 1)
                {
                    first = i;
                }
            }
            else
            {
                // 声音按约 21 ms 一段切开，取最接近的那一段
                time += sample.Duration / 2;
                if (first < 0 && time >= startTime)
                {
                    first = i;
                }
            }
            if (time < endTime)
            {
                last = i;
            }
        }
        if (first < 0 && track.IsVideo)
        {
            // 起点取的是第一个关键帧，但它的显示时间在 0 之前
            first = track.Samples.TakeWhile(x => !x.IsKeyFrame).Count();
        }
        if (first < 0)
        {
            return (0, 0);
        }
        // 画面至少留一帧
        return (first, Math.Max(track.IsVideo ? 1 : 0, last - first + 1));
    }


    private static void AddTrack(Mp4Track track, Mp4TrackTable table, TimeSpan start, TimeSpan end, List<Chunk> chunks)
    {
        (int first, int count) = Select(track, start, end);
        if (count == 0)
        {
            return;
        }
        long startTime = track.FromTimeSpan(start), endTime = Math.Min(track.FromTimeSpan(end), track.EndTime);
        long firstTime = track.GetTime(track.Samples[first]), lastTime = firstTime;
        Chunk? chunk = null;
        for (int i = first; i < first + count; i++)
        {
            Mp4Sample sample = track.Samples[i];
            if (chunk is null || chunk.Offset + chunk.Size != sample.Offset)
            {
                chunk = new Chunk(table, table.Chunks.Count, sample.Offset);
                chunks.Add(chunk);
                table.Chunks.Add(default);
            }
            chunk.Size += sample.Size;
            chunk.Count++;
            // 分段之间可以有空档，把它算进前一个采样的时长，后面的才不会提前
            uint duration = i + 1 < track.Samples.Count ? (uint)Math.Max(0, track.Samples[i + 1].DecodeTime - sample.DecodeTime) : sample.Duration;
            table.Samples.Add(new Mp4TableSample(sample.Size, duration, sample.CompositionOffset, sample.IsKeyFrame));
            long time = track.GetTime(sample);
            if (time < endTime)
            {
                lastTime = Math.Max(lastTime, time + sample.Duration);
            }
        }
        if (track.IsVideo)
        {
            // 有 B 帧时按解码顺序截断，末尾可能多带一两帧，用显示时长挡住
            table.MediaStart = Math.Max(0, track.Samples[first].CompositionOffset);
            table.MediaDuration = Math.Max(1, lastTime - firstTime);
        }
        else if (firstTime - startTime > track.Samples[first].Duration)
        {
            // 声音比画面晚开始
            table.Delay = firstTime - startTime;
        }
    }


    private static void CopyData(Stream input, List<Chunk> chunks, long dataSize, Stream output, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4 << 20];
        long copied = 0;
        for (int i = 0; i < chunks.Count;)
        {
            // 画面和声音的块多半紧挨着，合在一起读
            long offset = chunks[i].Offset, size = 0;
            for (; i < chunks.Count && chunks[i].Offset == offset + size; i++)
            {
                size += chunks[i].Size;
            }
            input.Position = offset;
            while (size > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = (int)Math.Min(size, buffer.Length);
                input.ReadExactly(buffer, 0, count);
                output.Write(buffer, 0, count);
                size -= count;
                copied += count;
                progress?.Report((double)copied / dataSize);
            }
        }
    }

}

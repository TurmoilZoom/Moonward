using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 把保留下来的分段组装成普通 MP4：编码参数取自原来的 moov，采样表重新生成并放在文件开头（<see cref="Mp4MovieWriter"/>），压缩数据原样照抄。
/// </summary>
internal static class ReplayFileWriter
{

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

        Mp4TrackTable[] tables = [.. tracks.Select(x => new Mp4TrackTable { TimeScale = x.TimeScale, IsVideo = x.IsVideo })];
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
                tables[t].Samples.AddRange(run.Samples.Skip(skip).Select(x => new Mp4TableSample(x.Size, x.Duration, x.CompositionOffset, x.IsKeyFrame)));
                ranges.Add((fragment, first.Offset, size));
                dataSize += size;
            }
        }

        const int mdatHeaderSize = 8;
        byte[] header = Mp4MovieWriter.CreateHeader();
        // 采样表的长度与其中填什么位置无关，先生成一遍得到长度，再填真正的位置
        long dataStart = header.Length + Mp4MovieWriter.CreateMovie(movie, tables, 0).Length + mdatHeaderSize;
        if (dataStart + dataSize > uint.MaxValue)
        {
            throw new InvalidDataException("The replay is too large.");
        }
        output.Write(header);
        output.Write(Mp4MovieWriter.CreateMovie(movie, tables, dataStart));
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

}

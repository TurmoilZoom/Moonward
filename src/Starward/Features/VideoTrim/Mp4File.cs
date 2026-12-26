using Starward.Features.ScreenRecord;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Starward.Features.VideoTrim;

/// <summary>MP4 里的一个采样（一帧画面或一小段声音）。</summary>
/// <param name="Offset">压缩数据在文件里的位置。</param>
/// <param name="Size">压缩数据的字节数。</param>
/// <param name="DecodeTime">解码时间，单位是轨道的时间刻度。</param>
/// <param name="Duration">时长，单位是轨道的时间刻度。</param>
/// <param name="CompositionOffset">显示时间相对解码时间的偏移，没有 B 帧时为 0。</param>
/// <param name="IsKeyFrame">是否为关键帧，声音总是 true。</param>
internal readonly record struct Mp4Sample(long Offset, int Size, long DecodeTime, uint Duration, int CompositionOffset, bool IsKeyFrame);


/// <summary>MP4 里的一条轨道。</summary>
internal sealed class Mp4Track
{

    /// <summary>时间刻度：每秒多少单位。</summary>
    public required uint TimeScale { get; init; }

    public required bool IsVideo { get; init; }

    public required bool IsAudio { get; init; }

    /// <summary>采样，按解码顺序。</summary>
    public required IReadOnlyList<Mp4Sample> Samples { get; init; }

    /// <summary>采样的显示时间加上它，才是播放时的时间（单位是轨道的时间刻度）。来自剪辑表：有 B 帧、声音晚开始时不为 0。</summary>
    public required long TimeShift { get; init; }

    /// <summary>剪辑表限定的播放终点（单位是轨道的时间刻度），没有限定时为 <see cref="long.MaxValue"/>。</summary>
    public required long EndTime { get; init; }


    /// <summary>采样在播放时的时间，单位是轨道的时间刻度。</summary>
    public long GetTime(Mp4Sample sample) => sample.DecodeTime + sample.CompositionOffset + TimeShift;

    public TimeSpan ToTimeSpan(long time) => TimeSpan.FromSeconds((double)time / TimeScale);

    public long FromTimeSpan(TimeSpan time) => (long)Math.Round(time.TotalSeconds * TimeScale);

}


/// <summary>
/// 读出 MP4 里每个采样的位置和时间，不解码。
/// <para/>
/// 支持普通 MP4 和分段式 MP4（本软件的录像、OBS 的分段录像）；录制中断、最后一段不完整的分段式 MP4 也能读。
/// </summary>
internal sealed class Mp4File
{

    /// <summary>moov 和 moof 的大小上限。正常不到几十 MB，超出说明不是有效的文件，不能照着分配内存。</summary>
    private const int MaxHeaderSize = 256 << 20;

    /// <summary>单条轨道的采样数上限。AAC 每秒不到 50 个，够录一整天；未压缩的声音每秒 48000 个，会占用大量内存，不支持。</summary>
    private const int MaxSampleCount = 5_000_000;


    /// <summary>moov 的内容。</summary>
    public byte[] Movie { get; }

    /// <summary>全部轨道，顺序与 <see cref="Movie"/> 里一致。</summary>
    public Mp4Track[] Tracks { get; }

    /// <summary>画面。有多条画面轨道时是最长的一条，其余的多半是封面图。</summary>
    public Mp4Track Video { get; }

    /// <summary>画面的时长。</summary>
    public TimeSpan Duration { get; }

    /// <summary>可以作为起点的时间，从早到晚，至少有一个。</summary>
    public IReadOnlyList<TimeSpan> KeyFrames { get; }


    private Mp4File(byte[] movie, Mp4Track[] tracks)
    {
        Movie = movie;
        Tracks = tracks;
        Video = tracks.Where(x => x.IsVideo && x.Samples.Count > 0).MaxBy(x => x.Samples.Count) ?? throw new InvalidDataException("The file has no video.");
        Duration = Video.ToTimeSpan(Math.Min(Video.EndTime, Video.Samples.Max(x => Video.GetTime(x) + x.Duration)));
        KeyFrames = [.. Video.Samples.Where(x => x.IsKeyFrame).Select(x => Video.ToTimeSpan(Math.Max(0, Video.GetTime(x)))).Where(x => x < Duration).Order().Distinct()];
        if (KeyFrames.Count == 0)
        {
            throw new InvalidDataException("The file has no key frame.");
        }
    }


    /// <summary>读取文件结构。</summary>
    /// <param name="stream">可以随机读取的文件流。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="InvalidDataException">不是 MP4，或者内容不完整。</exception>
    /// <exception cref="NotSupportedException">是有效的 MP4，但用到了不支持的结构。</exception>
    public static Mp4File Read(Stream stream, CancellationToken cancellationToken = default)
    {
        try
        {
            return ReadCore(stream, cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or EndOfStreamException or OverflowException)
        {
            // 长度、个数等字段不可信，越界一律当作文件损坏
            throw new InvalidDataException("The MP4 file is corrupted.", ex);
        }
    }


    private static Mp4File ReadCore(Stream stream, CancellationToken cancellationToken)
    {
        long position = 0, length = stream.Length;
        byte[]? movie = null, fragment = null;
        long fragmentStart = 0;
        ReplayTrack[]? fragmentTracks = null;
        List<Mp4Sample>[] fragmentSamples = [];
        byte[] header = new byte[16];
        while (position + 8 <= length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = position;
            stream.ReadExactly(header, 0, 8);
            int headerSize = 8;
            long size = Mp4Box.U32(header, 0);
            uint type = Mp4Box.U32(header, 4);
            if (size == 1)
            {
                // 32 位长度填 1 表示类型后面还有 8 字节的长度
                stream.ReadExactly(header, 8, 8);
                headerSize = 16;
                size = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8));
            }
            else if (size == 0)
            {
                // 填 0 表示一直到文件末尾
                size = length - position;
            }
            if (size < headerSize)
            {
                throw new InvalidDataException($"Unexpected MP4 box size {size}.");
            }
            if (size > length - position)
            {
                if (fragmentTracks is null)
                {
                    throw new InvalidDataException("The MP4 file is incomplete.");
                }
                // 录制中断时最后一段没写完，前面的仍然可用
                break;
            }
            long bodyStart = position + headerSize, bodySize = size - headerSize;
            switch (type)
            {
                case Mp4Box.MOOV:
                    movie = ReadBody(stream, bodySize);
                    if (!Mp4Box.Find(movie, Mp4Box.MVEX).IsEmpty)
                    {
                        fragmentTracks = ReplayTrack.ReadTracks(movie);
                        fragmentSamples = [.. fragmentTracks.Select(_ => new List<Mp4Sample>())];
                    }
                    break;
                case Mp4Box.MOOF when fragmentTracks is not null:
                    fragment = ReadBody(stream, bodySize);
                    fragmentStart = position;
                    break;
                case Mp4Box.MDAT when fragmentTracks is not null && fragment is not null:
                    ReplayRun?[] runs = ReplayTrack.ReadRuns(fragmentTracks, fragment, fragmentStart, bodyStart, checked((int)bodySize));
                    for (int i = 0; i < runs.Length; i++)
                    {
                        AddRun(fragmentSamples[i], runs[i], bodyStart);
                    }
                    fragment = null;
                    break;
            }
            position += size;
        }
        if (movie is null)
        {
            throw new InvalidDataException("Not an MP4 file.");
        }
        return new Mp4File(movie, ReadTracks(movie, fragmentTracks is null ? null : fragmentSamples, length));
    }


    private static byte[] ReadBody(Stream stream, long size)
    {
        if (size > MaxHeaderSize)
        {
            throw new InvalidDataException($"Unexpected MP4 box size {size}.");
        }
        byte[] body = new byte[size];
        stream.ReadExactly(body);
        return body;
    }


    private static void AddRun(List<Mp4Sample> samples, ReplayRun? run, long dataStart)
    {
        if (run is null)
        {
            return;
        }
        long time = run.StartTime;
        foreach (ReplaySample sample in run.Samples)
        {
            samples.Add(new Mp4Sample(dataStart + sample.Offset, sample.Size, time, sample.Duration, sample.CompositionOffset, sample.IsKeyFrame));
            time += sample.Duration;
        }
        CheckSampleCount(samples.Count);
    }


    private static void CheckSampleCount(long count)
    {
        if (count > MaxSampleCount)
        {
            throw new NotSupportedException($"The track has too many samples ({count}).");
        }
    }


    /// <param name="fragmentSamples">分段式 MP4 已读出的采样，下标与轨道对应；普通 MP4 为 null，从 moov 的采样表里读。</param>
    private static Mp4Track[] ReadTracks(ReadOnlySpan<byte> movie, List<Mp4Sample>[]? fragmentSamples, long fileLength)
    {
        const uint vide = 0x76696465, soun = 0x736F756E;
        ReadOnlySpan<byte> mvhd = Mp4Box.Find(movie, Mp4Box.MVHD);
        uint movieTimeScale = Mp4Box.U32(mvhd, mvhd[0] == 1 ? 20 : 12);
        var tracks = new List<Mp4Track>();
        while (Mp4Box.TryRead(ref movie, out uint type, out ReadOnlySpan<byte> trak))
        {
            if (type != Mp4Box.TRAK)
            {
                continue;
            }
            ReadOnlySpan<byte> mdia = Mp4Box.Find(trak, Mp4Box.MDIA);
            ReadOnlySpan<byte> mdhd = Mp4Box.Find(mdia, Mp4Box.MDHD);
            uint timeScale = Mp4Box.U32(mdhd, mdhd[0] == 1 ? 20 : 12);
            uint handler = Mp4Box.U32(Mp4Box.Find(mdia, Mp4Box.HDLR), 8);
            if (timeScale == 0 || movieTimeScale == 0)
            {
                throw new InvalidDataException("The MP4 time scale is zero.");
            }
            // 字幕、章节、时间码等其他轨道不读，写出时也去掉
            bool supported = handler is vide or soun;
            (long shift, long end) = supported ? ReadEditList(Mp4Box.Find(Mp4Box.Find(trak, Mp4Box.EDTS), Mp4Box.ELST), timeScale, movieTimeScale) : (0, long.MaxValue);
            tracks.Add(new Mp4Track
            {
                TimeScale = timeScale,
                IsVideo = handler == vide,
                IsAudio = handler == soun,
                TimeShift = shift,
                EndTime = end,
                Samples = !supported ? [] : fragmentSamples is not null ? fragmentSamples[tracks.Count] : ReadSamples(Mp4Box.Find(Mp4Box.Find(mdia, Mp4Box.MINF), Mp4Box.STBL), fileLength),
            });
        }
        return [.. tracks];
    }


    /// <summary>读剪辑表。只支持最常见的形式：开头空出一段时间，然后从某一刻开始连续播放。</summary>
    /// <returns>显示时间要加上的偏移，以及播放终点，单位都是轨道的时间刻度。</returns>
    private static (long Shift, long End) ReadEditList(ReadOnlySpan<byte> elst, uint timeScale, uint movieTimeScale)
    {
        if (elst.IsEmpty)
        {
            return (0, long.MaxValue);
        }
        bool large = elst[0] == 1;
        long delay = 0, shift = 0, end = long.MaxValue;
        bool hasMedia = false;
        uint count = Mp4Box.U32(elst, 4);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> entry = elst[(8 + i * (large ? 20 : 12))..];
            long duration = large ? BinaryPrimitives.ReadInt64BigEndian(entry) : Mp4Box.U32(entry, 0);
            long mediaTime = large ? BinaryPrimitives.ReadInt64BigEndian(entry[8..]) : (int)Mp4Box.U32(entry, 4);
            long time = (long)(duration * (double)timeScale / movieTimeScale);
            if (mediaTime < 0 && !hasMedia)
            {
                delay += time;
            }
            else if (mediaTime >= 0 && !hasMedia)
            {
                hasMedia = true;
                shift = delay - mediaTime;
                // 分段式 MP4 开始写时还不知道总时长，填 0 表示到最后
                end = time > 0 ? delay + time : long.MaxValue;
            }
            else
            {
                throw new NotSupportedException("The MP4 edit list has multiple segments.");
            }
        }
        return (hasMedia ? shift : delay, end);
    }


    /// <summary>按普通 MP4 的采样表读出全部采样。</summary>
    private static List<Mp4Sample> ReadSamples(ReadOnlySpan<byte> stbl, long fileLength)
    {
        ReadOnlySpan<byte> stsz = Mp4Box.Find(stbl, Mp4Box.STSZ), stsc = Mp4Box.Find(stbl, Mp4Box.STSC);
        ReadOnlySpan<byte> stco = Mp4Box.Find(stbl, Mp4Box.STCO), co64 = Mp4Box.Find(stbl, Mp4Box.CO64);
        if (stsz.IsEmpty || stsc.IsEmpty || (stco.IsEmpty && co64.IsEmpty))
        {
            throw new NotSupportedException("The MP4 sample table is not supported.");
        }
        uint sampleSize = Mp4Box.U32(stsz, 4), count = Mp4Box.U32(stsz, 8);
        CheckSampleCount(count);
        var durations = new RunReader(Mp4Box.Find(stbl, Mp4Box.STTS));
        var offsets = new RunReader(Mp4Box.Find(stbl, Mp4Box.CTTS));
        ReadOnlySpan<byte> stss = Mp4Box.Find(stbl, Mp4Box.STSS);
        // 没有这张表表示每个采样都是关键帧
        bool allKeyFrames = stss.IsEmpty;
        int nextKeyFrame = 0;
        uint keyFrameCount = allKeyFrames ? 0 : Mp4Box.U32(stss, 4);

        var samples = new List<Mp4Sample>((int)count);
        uint chunkCount = Mp4Box.U32(stco.IsEmpty ? co64 : stco, 4), runCount = Mp4Box.U32(stsc, 4);
        int run = 0;
        long time = 0;
        for (int chunk = 1; chunk <= chunkCount && samples.Count < count; chunk++)
        {
            if (run + 1 < runCount && Mp4Box.U32(stsc, 8 + (run + 1) * 12) <= chunk)
            {
                run++;
            }
            if (Mp4Box.U32(stsc, 8 + run * 12 + 8) != 1)
            {
                throw new NotSupportedException("The MP4 track has multiple sample descriptions.");
            }
            long position = stco.IsEmpty ? BinaryPrimitives.ReadInt64BigEndian(co64[(chunk * 8)..]) : Mp4Box.U32(stco, 4 + chunk * 4);
            for (uint i = Mp4Box.U32(stsc, 8 + run * 12 + 4); i > 0 && samples.Count < count; i--)
            {
                int size = checked((int)(sampleSize != 0 ? sampleSize : Mp4Box.U32(stsz, 12 + samples.Count * 4)));
                if (position < 0 || position > fileLength - size)
                {
                    throw new InvalidDataException("MP4 sample is out of range.");
                }
                bool isKeyFrame = allKeyFrames;
                if (nextKeyFrame < keyFrameCount && Mp4Box.U32(stss, 8 + nextKeyFrame * 4) == samples.Count + 1)
                {
                    isKeyFrame = true;
                    nextKeyFrame++;
                }
                uint duration = durations.Next();
                samples.Add(new Mp4Sample(position, size, time, duration, (int)offsets.Next(), isKeyFrame));
                time += duration;
                position += size;
            }
        }
        if (samples.Count < count)
        {
            throw new InvalidDataException("The MP4 sample table is incomplete.");
        }
        return samples;
    }


    /// <summary>依次读出（个数，值）形式的表。</summary>
    private ref struct RunReader(ReadOnlySpan<byte> table)
    {

        private readonly ReadOnlySpan<byte> _table = table;
        private readonly uint _count = table.IsEmpty ? 0 : Mp4Box.U32(table, 4);
        private int _index;
        private uint _remaining, _value;


        /// <summary>下一个采样的值；表已读完时沿用最后一个，没有表时为 0。</summary>
        public uint Next()
        {
            while (_remaining == 0 && _index < _count)
            {
                _remaining = Mp4Box.U32(_table, 8 + _index * 8);
                _value = Mp4Box.U32(_table, 12 + _index * 8);
                _index++;
            }
            if (_remaining > 0)
            {
                _remaining--;
            }
            return _value;
        }

    }

}

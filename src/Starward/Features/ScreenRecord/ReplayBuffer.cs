using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 在内存里保留最近一段录像。
/// <para/>
/// 输入是系统写出的分段式 MP4 字节流：开头的 moov 描述编码参数，之后每约 0.3 秒一对 moof（采样表）+ mdat（数据）。
/// 过期的分段直接丢掉；保存时把留下的分段交给 <see cref="ReplayFileWriter"/> 组装成普通 MP4，不需要重新编码。
/// </summary>
internal sealed unsafe class ReplayBuffer : IDisposable
{

    /// <summary>单个 box 的大小上限。正常不到几 MB，超出说明解析错位了，不能照着分配内存。</summary>
    private const int MaxBoxSize = 256 << 20;

    // 要用 Monitor.Wait 等新分段，不能换成 System.Threading.Lock
    private readonly object _lock = new();
    private readonly List<ReplayFragment> _fragments = [];

    /// <summary>保存期间过期的分段：保存还在读它们的数据，结束后才能释放。</summary>
    private readonly List<ReplayFragment> _retired = [];

    private readonly byte[] _header = new byte[16];
    private int _headerLength;
    private uint _boxType;
    private long _boxStart;
    private byte* _body;
    private int _bodySize, _bodyLength;

    private long _position;
    private byte[]? _movie;
    private ReplayTrack[] _tracks = [];
    private byte[]? _pendingFragment;
    private long _pendingFragmentStart;
    private bool _isSaving;
    private bool _disposed;


    /// <summary>要保留的时长，可以中途改：改长后继续往后积累，改短则立即丢掉多出的部分。</summary>
    public TimeSpan Duration
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        set
        {
            lock (_lock)
            {
                if (field != value)
                {
                    field = value;
                    RemoveExpired();
                }
            }
        }
    }


    /// <param name="duration">要保留的时长。录像必须从关键帧开始，实际会多留最多一个关键帧间隔。</param>
    public ReplayBuffer(TimeSpan duration)
    {
        Duration = duration;
    }


    /// <summary>目前保留的数据量（字节）。</summary>
    public long Size
    {
        get
        {
            lock (_lock)
            {
                long size = 0;
                foreach (ReplayFragment fragment in _fragments)
                {
                    size += fragment.Size;
                }
                return size;
            }
        }
    }


    /// <summary>已收到的画面总时长，含已经丢掉的部分。</summary>
    public TimeSpan VideoTime
    {
        get
        {
            lock (_lock)
            {
                return GetVideoTime();
            }
        }
    }


    /// <summary>依次追加字节流，可以在任意位置断开。</summary>
    /// <exception cref="InvalidDataException">数据不是预期的分段式 MP4。</exception>
    public void Append(ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            while (data.Length > 0 && !_disposed)
            {
                if (_body is null)
                {
                    ReadHeader(ref data);
                }
                else
                {
                    int count = Math.Min(data.Length, _bodySize - _bodyLength);
                    data[..count].CopyTo(new Span<byte>(_body + _bodyLength, count));
                    _bodyLength += count;
                    _position += count;
                    data = data[count..];
                }
                if (_body is not null && _bodyLength == _bodySize)
                {
                    CompleteBox();
                }
            }
        }
    }


    /// <summary>等到指定时刻的画面进入缓冲。编码和分段都有延迟，按下保存时最后零点几秒的画面还没到。</summary>
    /// <param name="videoTime">画面时刻，相对录制起点。</param>
    /// <param name="timeout">最多等多久。画面静止、不出新帧时等不到。</param>
    public void WaitForVideoTime(TimeSpan videoTime, TimeSpan timeout)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        lock (_lock)
        {
            while (!_disposed && GetVideoTime() < videoTime)
            {
                long remaining = deadline - Environment.TickCount64;
                if (remaining <= 0 || !Monitor.Wait(_lock, (int)remaining))
                {
                    return;
                }
            }
        }
    }


    /// <summary>把保留的内容写成 MP4，期间可以继续追加。</summary>
    /// <param name="output">输出流，从当前位置顺序写入。</param>
    /// <returns>录像时长；还没有内容时为零，什么都不写。</returns>
    /// <exception cref="InvalidOperationException">上一次保存还没结束。</exception>
    public TimeSpan Save(Stream output)
    {
        ReplayFragment[] fragments;
        byte[] movie;
        TimeSpan duration;
        lock (_lock)
        {
            if (_isSaving)
            {
                throw new InvalidOperationException("Another save is in progress.");
            }
            if (_disposed || _movie is null || _fragments.Count == 0)
            {
                return TimeSpan.Zero;
            }
            _isSaving = true;
            fragments = [.. _fragments];
            movie = _movie;
            duration = Duration;
        }
        try
        {
            // 不持锁：写磁盘可能要几百毫秒，持锁会堵住编码线程
            return ReplayFileWriter.Write(output, movie, _tracks, fragments, duration);
        }
        finally
        {
            lock (_lock)
            {
                _isSaving = false;
                _retired.ForEach(x => x.Free());
                _retired.Clear();
            }
        }
    }


    private TimeSpan GetVideoTime()
    {
        foreach (ReplayTrack track in _tracks)
        {
            if (track.IsVideo)
            {
                return track.ToTimeSpan(track.NextTime);
            }
        }
        return TimeSpan.Zero;
    }


    #region Parse


    private void ReadHeader(ref ReadOnlySpan<byte> data)
    {
        if (_headerLength == 0)
        {
            _boxStart = _position;
        }
        // 32 位长度填 1 表示类型后面还有 8 字节的长度
        int required = _headerLength >= 8 ? 16 : 8;
        int count = Math.Min(data.Length, required - _headerLength);
        data[..count].CopyTo(_header.AsSpan(_headerLength));
        _headerLength += count;
        _position += count;
        data = data[count..];
        if (_headerLength < required)
        {
            return;
        }
        long size = Mp4Box.U32(_header, 0);
        if (size == 1)
        {
            if (_headerLength < 16)
            {
                return;
            }
            size = ((long)Mp4Box.U32(_header, 8) << 32) | Mp4Box.U32(_header, 12);
        }
        long bodySize = size - _headerLength;
        if (bodySize is < 0 or > MaxBoxSize)
        {
            throw new InvalidDataException($"Unexpected MP4 box size {size}.");
        }
        _boxType = Mp4Box.U32(_header, 4);
        _bodySize = (int)bodySize;
        _bodyLength = 0;
        _headerLength = 0;
        // 用非托管内存：不断往大对象堆里放近 1 MB 的数组，会反复触发完整回收
        _body = (byte*)NativeMemory.Alloc((nuint)Math.Max(1, _bodySize));
    }


    private void CompleteBox()
    {
        byte* body = _body;
        _body = null;
        try
        {
            var span = new ReadOnlySpan<byte>(body, _bodySize);
            switch (_boxType)
            {
                case Mp4Box.MOOV:
                    _movie = span.ToArray();
                    _tracks = ReplayTrack.ReadTracks(_movie);
                    break;
                case Mp4Box.MOOF:
                    _pendingFragment = span.ToArray();
                    _pendingFragmentStart = _boxStart;
                    break;
                case Mp4Box.MDAT when _pendingFragment is not null:
                    ReplayRun?[] runs = ReplayTrack.ReadRuns(_tracks, _pendingFragment, _pendingFragmentStart, _position - _bodySize, _bodySize);
                    _pendingFragment = null;
                    _fragments.Add(new ReplayFragment(body, _bodySize, runs));
                    // 所有权已转给分段
                    body = null;
                    RemoveExpired();
                    Monitor.PulseAll(_lock);
                    break;
            }
        }
        finally
        {
            NativeMemory.Free(body);
        }
    }


    private void RemoveExpired()
    {
        while (ReplayFileWriter.CanRemoveFirst(_tracks, _fragments, Duration))
        {
            ReplayFragment fragment = _fragments[0];
            _fragments.RemoveAt(0);
            Retire(fragment);
        }
    }


    private void Retire(ReplayFragment fragment)
    {
        if (_isSaving)
        {
            _retired.Add(fragment);
        }
        else
        {
            fragment.Free();
        }
    }


    #endregion


    /// <summary>释放全部数据。正在保存时，保存仍会写完。</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            NativeMemory.Free(_body);
            _body = null;
            _fragments.ForEach(Retire);
            _fragments.Clear();
            Monitor.PulseAll(_lock);
        }
    }

}


/// <summary>一个采样（一帧画面或一小段声音）。</summary>
/// <param name="Offset">在分段数据里的位置。</param>
/// <param name="Size">字节数。</param>
/// <param name="Duration">时长，单位是轨道的时间刻度。</param>
/// <param name="CompositionOffset">显示时间相对解码时间的偏移，没有 B 帧时为 0。</param>
/// <param name="IsKeyFrame">是否为关键帧，声音总是 true。</param>
internal readonly record struct ReplaySample(int Offset, int Size, uint Duration, int CompositionOffset, bool IsKeyFrame);


/// <summary>一个分段里属于某条轨道的采样。</summary>
/// <param name="StartTime">第一个采样的时间，单位是轨道的时间刻度，从录制起点算起。</param>
/// <param name="Samples">采样，时间和数据位置都首尾相接。</param>
internal sealed record ReplayRun(long StartTime, ReplaySample[] Samples);


/// <summary>一个分段。</summary>
internal sealed unsafe class ReplayFragment
{

    private byte* _data;

    /// <summary>数据字节数。</summary>
    public int Size { get; }

    /// <summary>各条轨道的采样，下标与轨道对应；这一段里没有该轨道时为 null。</summary>
    public ReplayRun?[] Runs { get; }

    public ReadOnlySpan<byte> Data => new(_data, Size);


    /// <param name="data">由 <see cref="NativeMemory.Alloc(nuint)"/> 分配，所有权转给分段。</param>
    /// <param name="size">数据字节数。</param>
    /// <param name="runs">各条轨道的采样。</param>
    public ReplayFragment(byte* data, int size, ReplayRun?[] runs)
    {
        _data = data;
        Size = size;
        Runs = runs;
    }


    public void Free()
    {
        NativeMemory.Free(_data);
        _data = null;
    }

}

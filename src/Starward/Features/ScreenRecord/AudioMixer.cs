using System;
using System.Linq;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 把几路声音（游戏、麦克风）混成一路。每一路各有自己的 <see cref="AudioTimeline"/>，先与画面对齐再相加，只有一路时等于原样通过。
/// <para/>
/// 只输出到各路都已到达的位置；某一路迟迟没有数据时，由调用方用 <see cref="PadTo"/> 补静音。
/// </summary>
internal sealed class AudioMixer
{

    /// <summary>输出一段混好的声音。</summary>
    /// <param name="position">起点，单位是采样帧。与上一段首尾相接。</param>
    /// <param name="samples">交错排列的采样，只在回调期间有效。</param>
    public delegate void OutputHandler(long position, ReadOnlySpan<short> samples);

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly AudioTimeline[] _timelines;
    private readonly OutputHandler _onOutput;

    /// <summary>从 <see cref="Position"/> 开始的累加结果。相加时可能超出 16 位，输出时才截断。</summary>
    private int[] _sums;

    /// <summary><see cref="_sums"/> 里写过的长度，之后的都是 0。</summary>
    private int _usedLength;

    private readonly short[] _output;


    /// <summary>已输出的采样帧数。</summary>
    public long Position { get; private set; }


    /// <param name="sampleRate">采样率。</param>
    /// <param name="channels">声道数。</param>
    /// <param name="sources">有几路声音。</param>
    /// <param name="onOutput">接收混好的声音。</param>
    public AudioMixer(int sampleRate, int channels, int sources, OutputHandler onOutput)
    {
        _sampleRate = sampleRate;
        _channels = channels;
        _onOutput = onOutput;
        _timelines = [.. Enumerable.Range(0, sources).Select(_ => new AudioTimeline(sampleRate))];
        // 每次最多输出 0.1 秒
        _output = new short[sampleRate / 10 * channels];
        _sums = new int[_output.Length];
    }


    /// <summary>加入一段声音。</summary>
    /// <param name="source">第几路。</param>
    /// <param name="time">第一个采样的时间，相对录制起点，可以为负。</param>
    /// <param name="data">交错排列的采样，为空表示静音。</param>
    /// <param name="frames">采样帧数。</param>
    public void Append(int source, TimeSpan time, ReadOnlySpan<short> data, int frames)
    {
        AudioTimeline timeline = _timelines[source];
        long position = timeline.WrittenFrames;
        AudioAdjustment adjustment = timeline.Append(time, frames);
        position += adjustment.SilenceFrames;
        if (!data.IsEmpty)
        {
            ReadOnlySpan<short> kept = data[(adjustment.SkipFrames * _channels)..];
            Add(position, kept);
            if (adjustment.RepeatLast)
            {
                Add(position + kept.Length / _channels, data[^_channels..]);
            }
        }
        Flush();
    }


    /// <summary>把每一路都补静音到指定时刻，并输出到那里。</summary>
    /// <param name="time">目标时刻，相对录制起点。</param>
    public void PadTo(TimeSpan time)
    {
        foreach (AudioTimeline timeline in _timelines)
        {
            timeline.PadTo(time);
        }
        Flush();
    }


    private void Add(long position, ReadOnlySpan<short> data)
    {
        int offset = (int)(position - Position) * _channels;
        int end = offset + data.Length;
        if (end > _sums.Length)
        {
            Array.Resize(ref _sums, Math.Max(_sums.Length * 2, end));
        }
        _usedLength = Math.Max(_usedLength, end);
        for (int i = 0; i < data.Length; i++)
        {
            _sums[offset + i] += data[i];
        }
    }


    /// <summary>输出各路都已到达的部分。</summary>
    private void Flush()
    {
        long end = _timelines.Min(x => x.WrittenFrames);
        while (Position < end)
        {
            int count = (int)Math.Min((end - Position) * _channels, _output.Length);
            for (int i = 0; i < count; i++)
            {
                _output[i] = i < _usedLength ? (short)Math.Clamp(_sums[i], short.MinValue, short.MaxValue) : (short)0;
            }
            // 剩下的还在等其他路，移到开头
            int remaining = Math.Max(0, _usedLength - count);
            _sums.AsSpan(_usedLength - remaining, remaining).CopyTo(_sums);
            _sums.AsSpan(remaining, _usedLength - remaining).Clear();
            _usedLength = remaining;

            long position = Position;
            Position += count / _channels;
            _onOutput(position, _output.AsSpan(0, count));
        }
    }

}

using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 由每一帧的提交时间算帧率。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>不是线程安全的，由 <see cref="FrameRateReader"/> 加锁调用。</remarks>
/// <param name="frequency">时间戳每秒增加多少。</param>
internal sealed class FrameRateCalculator(long frequency)
{

    /// <summary>帧率取最近多少秒的平均值。</summary>
    private const int AverageSeconds = 1;

    /// <summary>1% Low 统计最近多少秒。</summary>
    public const int LowSeconds = 30;

    /// <summary>超过这么多秒没有新的一帧，就当作画面停住了。事件本身要晚零点几秒才送到，不能设得太短。</summary>
    private const int StallSeconds = 2;

    /// <summary>不足这么多帧时，最慢的 1% 还不到一帧，算不出 1% Low。</summary>
    private const int MinLowFrames = 100;

    /// <summary>一条画面最多记多少帧。30 秒内超过它的帧率没有意义，只是防止一直没有人来取时越积越多。</summary>
    private const int MaxFrames = 60_000;

    /// <summary>各条画面（交换链）每一帧的时间，从早到晚。游戏可能同时有几条，例如内嵌网页自己就有一条。</summary>
    private readonly Dictionary<ulong, List<long>> _swapChains = [];


    /// <summary>计入一帧。</summary>
    /// <param name="swapChain">属于哪条画面。</param>
    /// <param name="time">提交的时间。</param>
    public void Add(ulong swapChain, long time)
    {
        if (!_swapChains.TryGetValue(swapChain, out List<long>? frames))
        {
            _swapChains[swapChain] = frames = [];
        }
        // 各处理器核心的事件分开缓冲，送来的顺序可能有些错位
        int index = frames.Count;
        while (index > 0 && frames[index - 1] > time)
        {
            index--;
        }
        frames.Insert(index, time);
        if (frames.Count > MaxFrames)
        {
            frames.RemoveRange(0, MaxFrames / 10);
        }
    }


    /// <summary>重新开始统计。</summary>
    public void Clear() => _swapChains.Clear();


    /// <summary>
    /// 取当前的帧率。
    /// </summary>
    /// <param name="now">现在的时间。</param>
    /// <returns>
    /// 平均帧率和 1% Low，帧数还不够时为 null。画面停住时平均帧率为 0。
    /// 1% Low 是最慢的 1% 的帧的平均帧率，偶尔卡一下时平均帧率看不出来，它会明显变低。
    /// </returns>
    public (double? Average, double? Low) Get(long now)
    {
        List<long>? frames = null;
        int mostFrames = 0;
        long latest = _swapChains.Count == 0 ? 0 : _swapChains.Values.Max(x => x[^1]);
        foreach ((ulong swapChain, List<long> times) in _swapChains.ToArray())
        {
            // 窗口大小变化时游戏会换一条新的画面，旧的不再有新的帧
            times.RemoveRange(0, FindFirst(times, latest - LowSeconds * frequency));
            if (times.Count == 0)
            {
                _swapChains.Remove(swapChain);
                continue;
            }
            int count = times.Count - FindFirst(times, latest - AverageSeconds * frequency);
            if (count > mostFrames)
            {
                mostFrames = count;
                frames = times;
            }
        }
        // 不能写成一个条件表达式：那样 default 是 (0, 0)，不是两个 null
        if (frames is null || frames.Count < 2)
        {
            return default;
        }
        double? low = GetLow(frames);
        if (now - latest > StallSeconds * frequency)
        {
            return (0, low);
        }
        // 从这段时间之前的最后一帧算起，帧率很低时也准确
        int first = Math.Max(0, FindFirst(frames, frames[^1] - AverageSeconds * frequency) - 1);
        long elapsed = frames[^1] - frames[first];
        return (elapsed > 0 ? (frames.Count - 1 - first) * (double)frequency / elapsed : null, low);
    }


    /// <summary>最慢的 1% 的帧的平均帧率。</summary>
    private double? GetLow(List<long> frames)
    {
        var durations = new long[frames.Count - 1];
        if (durations.Length < MinLowFrames)
        {
            return null;
        }
        for (int i = 0; i < durations.Length; i++)
        {
            durations[i] = frames[i + 1] - frames[i];
        }
        Array.Sort(durations);
        int count = durations.Length / 100;
        long sum = 0;
        for (int i = durations.Length - count; i < durations.Length; i++)
        {
            sum += durations[i];
        }
        return sum > 0 ? count * (double)frequency / sum : null;
    }


    /// <summary>第一个晚于指定时间的帧的序号，都不晚于它时为总数。</summary>
    private static int FindFirst(List<long> frames, long time)
    {
        int index = frames.BinarySearch(time);
        if (index < 0)
        {
            return ~index;
        }
        // 找到的可能是几个相同时间里的任意一个
        while (index < frames.Count && frames[index] <= time)
        {
            index++;
        }
        return index;
    }

}

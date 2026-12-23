using System;

namespace Starward.Features.ScreenRecord;

/// <summary>
/// 按目标帧率从捕获到的帧里挑选要写入的帧。
/// 捕获频率跟随显示器刷新率（如 180Hz），远高于录制帧率，不挑选会让编码量翻几倍。
/// </summary>
internal sealed class FrameRateLimiter
{

    private readonly TimeSpan _interval;

    /// <summary>
    /// 允许提前的量。源帧率与目标帧率相同时，帧到达时间会在计划时刻前后抖动，
    /// 严格要求「到点才收」会把早到一点的帧丢掉、变成隔帧录制。
    /// </summary>
    private readonly TimeSpan _tolerance;

    private TimeSpan? _nextDue;


    /// <param name="fps">目标帧率。</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fps"/> 不是正数。</exception>
    public FrameRateLimiter(int fps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fps);
        _interval = TimeSpan.FromSeconds(1.0 / fps);
        _tolerance = _interval / 4;
    }


    /// <summary>判断这一帧是否要写入。</summary>
    /// <param name="time">帧的捕获时间，须单调递增。</param>
    /// <returns>要写入返回 true。</returns>
    public bool ShouldAccept(TimeSpan time)
    {
        if (_nextDue is not TimeSpan due)
        {
            _nextDue = time + _interval;
            return true;
        }
        if (time < due - _tolerance)
        {
            return false;
        }
        // 按计划时刻累加而不是按实际时间累加，平均帧率才不会因为每帧都晚一点而偏低；
        // 游戏卡顿落后超过一个间隔时从当前时间重新计，否则恢复后会连续收下一串帧去「追」进度。
        _nextDue = time - due > _interval ? time + _interval : due + _interval;
        return true;
    }

}

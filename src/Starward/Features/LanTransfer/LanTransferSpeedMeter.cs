using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 由累计字节数算出最近几秒的平均速度。大小文件交替时瞬时速度跳动很大，取平均才看得清。
/// </summary>
internal sealed class LanTransferSpeedMeter
{

    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private readonly Queue<(long Timestamp, long Bytes)> _samples = new();


    /// <summary>
    /// 记录当前的累计字节数。
    /// </summary>
    /// <returns>每秒字节数。</returns>
    public long Update(long bytes)
    {
        long now = Stopwatch.GetTimestamp();
        if (_samples.TryPeek(out var first) && bytes < first.Bytes)
        {
            // 重新开始了
            _samples.Clear();
        }
        _samples.Enqueue((now, bytes));
        while (_samples.Count > 2 && Stopwatch.GetElapsedTime(_samples.Peek().Timestamp, now) > Window)
        {
            _samples.Dequeue();
        }
        first = _samples.Peek();
        double seconds = Stopwatch.GetElapsedTime(first.Timestamp, now).TotalSeconds;
        return seconds > 0 ? (long)((bytes - first.Bytes) / seconds) : 0;
    }

}

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 限制全部连接加起来的发送速度，可以在传输期间修改。
/// </summary>
internal sealed class LanTransferSpeedLimiter
{

    /// <summary>限速时每次发送的大小。每条连接轮流发送一小段，速度限得很低时对方也能一直收到数据，不会以为连接中断。</summary>
    private const int SliceSize = 64 << 10;

    /// <summary>系统的定时精度约 15 毫秒，每次都会多等一点，允许之后补回来，否则达不到设定的速度。</summary>
    private static readonly long MaxLag = Stopwatch.Frequency / 10;

    private readonly Lock _lock = new();

    private long _bytesPerSecond;

    /// <summary>下一段可以开始发送的时间。</summary>
    private long _nextTime;


    /// <summary>每秒最多发送的字节数，0 表示不限速。</summary>
    public long BytesPerSecond
    {
        get => Interlocked.Read(ref _bytesPerSecond);
        set
        {
            lock (_lock)
            {
                Interlocked.Exchange(ref _bytesPerSecond, value);
                // 按原来的速度排好的时间不再算数
                _nextTime = 0;
            }
        }
    }


    /// <summary>
    /// 等到可以发送为止。
    /// </summary>
    /// <param name="length">想要发送的字节数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>这次可以发送的字节数，不超过 <paramref name="length"/>。</returns>
    public async ValueTask<int> WaitAsync(int length, CancellationToken cancellationToken)
    {
        long delay;
        lock (_lock)
        {
            if (_bytesPerSecond <= 0)
            {
                return length;
            }
            length = Math.Min(length, SliceSize);
            long now = Stopwatch.GetTimestamp();
            _nextTime = Math.Max(_nextTime, now - MaxLag);
            delay = _nextTime - now;
            _nextTime += (long)(length * (double)Stopwatch.Frequency / _bytesPerSecond);
        }
        if (delay > 0)
        {
            await Task.Delay(Stopwatch.GetElapsedTime(0, delay), cancellationToken).ConfigureAwait(false);
        }
        return length;
    }

}

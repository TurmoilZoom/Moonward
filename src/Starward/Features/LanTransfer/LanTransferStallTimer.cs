using System;
using System.Threading;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 停滞计时：传输上百 GB 没法给总时限，改为每收发一段数据就重新计时，太久没有进展才取消。
/// </summary>
internal sealed class LanTransferStallTimer : IDisposable
{

    private readonly CancellationTokenSource _cts;

    private readonly CancellationToken _cancellationToken;


    /// <param name="cancellationToken">外部的取消令牌。</param>
    public LanTransferStallTimer(CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }


    /// <summary>停滞或外部取消时触发。</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>因停滞而取消，不是外部取消。</summary>
    public bool IsStalled => _cts.IsCancellationRequested && !_cancellationToken.IsCancellationRequested;


    /// <summary>从现在起重新计时。</summary>
    public void Restart(TimeSpan timeout) => _cts.CancelAfter(timeout);

    /// <summary>暂停计时，用于不等待对方的阶段，如写磁盘。</summary>
    public void Pause() => _cts.CancelAfter(Timeout.InfiniteTimeSpan);


    public void Dispose() => _cts.Dispose();

}

using Microsoft.UI.Dispatching;
using System;
using System.Threading;

namespace Starward.Frameworks;

/// <summary>
/// UI 线程的同步上下文：async void 里漏接的异常只写日志，程序继续运行。
/// <para>
/// WindowsAppSDK 2.x 自带的 <see cref="DispatcherQueueSynchronizationContext"/> 遇到这种异常会直接结束进程，
/// 不触发任何未处理异常事件，日志里什么都没有（1.8 是写完日志再结束）。
/// </para>
/// </summary>
/// <param name="dispatcherQueue">UI 线程的队列。</param>
internal sealed class UIThreadSynchronizationContext(DispatcherQueue dispatcherQueue) : DispatcherQueueSynchronizationContext(dispatcherQueue)
{

    private readonly DispatcherQueue _dispatcherQueue = dispatcherQueue;


    public override void Post(SendOrPostCallback d, object? state)
    {
        // 返回 false 表示队列已随程序退出而关闭，此时不用再执行；自带的实现会抛异常，在后台线程上会变成崩溃
        _dispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                d(state);
            }
            catch (Exception ex)
            {
                App.WriteCrashLog("Unhandled Async Exception", ex);
            }
        });
    }


    public override SynchronizationContext CreateCopy() => new UIThreadSynchronizationContext(_dispatcherQueue);

}

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.GamepadControl;


/// <summary>一次按键操作的类型。</summary>
internal enum ButtonGesture
{
    Press,
    LongPress,
}


/// <summary>
/// 把一个按键的按下与松开识别成单击或长按。
/// 只有用得到长按时才等到松开，否则按下就立即触发单击。线程安全。
/// </summary>
/// <remarks>不识别双击：那样单击要等到确定没有第二次按下才能触发，截图会明显变慢。</remarks>
/// <param name="recognized">识别出操作后调用，所在线程不固定。</param>
/// <param name="schedule">隔一段时间后执行，测试时可替换；默认用线程池计时。</param>
internal sealed class ButtonGestureRecognizer(Action<ButtonGesture> recognized, Action<TimeSpan, Action>? schedule = null)
{

    /// <summary>按住多久算长按。</summary>
    public static readonly TimeSpan LongPressTime = TimeSpan.FromMilliseconds(600);


    private readonly Action<TimeSpan, Action> _schedule = schedule ?? ((delay, action) => _ = Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default));

    private readonly Lock _lock = new();

    /// <summary>已按下，等待松开或变成长按。为 false 时没有按下，或这次按下已经触发过操作。</summary>
    private bool _isWaiting;

    /// <summary>每次状态变化加一，过期的计时据此作废。</summary>
    private int _version;


    /// <summary>按键按下。</summary>
    /// <param name="hasLongPress">是否需要识别长按。需要时，单击要等到松开才触发。</param>
    public void Down(bool hasLongPress)
    {
        lock (_lock)
        {
            SetWaiting(hasLongPress);
            if (hasLongPress)
            {
                int version = _version;
                _schedule(LongPressTime, () => OnLongPressTimer(version));
                return;
            }
        }
        recognized(ButtonGesture.Press);
    }


    /// <summary>按键松开。</summary>
    public void Up()
    {
        lock (_lock)
        {
            if (!_isWaiting)
            {
                return;
            }
            SetWaiting(false);
        }
        recognized(ButtonGesture.Press);
    }


    /// <summary>长按计时到点，仍按着就是长按。</summary>
    /// <param name="version">开始计时时的 <see cref="_version"/>。</param>
    private void OnLongPressTimer(int version)
    {
        lock (_lock)
        {
            if (version != _version)
            {
                return;
            }
            SetWaiting(false);
        }
        recognized(ButtonGesture.LongPress);
    }


    private void SetWaiting(bool waiting)
    {
        _isWaiting = waiting;
        _version++;
    }


}

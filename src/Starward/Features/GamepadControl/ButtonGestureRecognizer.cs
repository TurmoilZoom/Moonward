using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.GamepadControl;


/// <summary>一次按键操作的类型。</summary>
internal enum ButtonGesture
{
    Press,
    DoublePress,
    LongPress,
}


/// <summary>
/// 把一个按键的按下与松开识别成单击、双击或长按。
/// 只有用得到双击或长按时才等待，否则按下就立即触发单击。线程安全。
/// </summary>
/// <param name="recognized">识别出操作后调用，所在线程不固定。</param>
/// <param name="schedule">隔一段时间后执行，测试时可替换；默认用线程池计时。</param>
internal sealed class ButtonGestureRecognizer(Action<ButtonGesture> recognized, Action<TimeSpan, Action>? schedule = null)
{

    /// <summary>按住多久算长按。</summary>
    public static readonly TimeSpan LongPressTime = TimeSpan.FromMilliseconds(600);

    /// <summary>松开后多久内再次按下算双击。</summary>
    public static readonly TimeSpan DoublePressInterval = TimeSpan.FromMilliseconds(300);


    private enum State
    {
        /// <summary>没有按下，或这次按下已经触发过操作。</summary>
        Idle,
        /// <summary>已按下，等待松开或变成长按。</summary>
        Pressed,
        /// <summary>已松开，等待第二次按下。</summary>
        WaitingSecondPress,
    }


    private readonly Action<TimeSpan, Action> _schedule = schedule ?? ((delay, action) => _ = Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default));

    private readonly Lock _lock = new();

    private State _state;

    private bool _hasDoublePress;

    /// <summary>每次状态变化加一，过期的计时据此作废。</summary>
    private int _version;


    /// <summary>按键按下。</summary>
    /// <param name="hasDoublePress">是否需要识别双击。需要时，单击要等到确定没有第二次按下才触发。</param>
    /// <param name="hasLongPress">是否需要识别长按。</param>
    public void Down(bool hasDoublePress, bool hasLongPress)
    {
        ButtonGesture gesture;
        lock (_lock)
        {
            if (_state is State.WaitingSecondPress)
            {
                SetState(State.Idle);
                gesture = ButtonGesture.DoublePress;
            }
            else if (hasDoublePress || hasLongPress)
            {
                _hasDoublePress = hasDoublePress;
                SetState(State.Pressed);
                if (hasLongPress)
                {
                    StartTimer(LongPressTime);
                }
                return;
            }
            else
            {
                SetState(State.Idle);
                gesture = ButtonGesture.Press;
            }
        }
        recognized(gesture);
    }


    /// <summary>按键松开。</summary>
    public void Up()
    {
        lock (_lock)
        {
            if (_state is not State.Pressed)
            {
                return;
            }
            if (_hasDoublePress)
            {
                SetState(State.WaitingSecondPress);
                StartTimer(DoublePressInterval);
                return;
            }
            SetState(State.Idle);
        }
        recognized(ButtonGesture.Press);
    }


    /// <summary>计时到点：仍按着就是长按，仍在等第二次按下就是单击。</summary>
    /// <param name="version">开始计时时的 <see cref="_version"/>。</param>
    private void OnTimer(int version)
    {
        ButtonGesture gesture;
        lock (_lock)
        {
            if (version != _version)
            {
                return;
            }
            gesture = _state is State.Pressed ? ButtonGesture.LongPress : ButtonGesture.Press;
            SetState(State.Idle);
        }
        recognized(gesture);
    }


    private void SetState(State state)
    {
        _state = state;
        _version++;
    }


    private void StartTimer(TimeSpan delay)
    {
        int version = _version;
        _schedule(delay, () => OnTimer(version));
    }


}

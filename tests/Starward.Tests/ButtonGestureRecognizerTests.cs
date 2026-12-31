using Starward.Features.GamepadControl;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;


/// <summary>手柄导航键的单击与长按识别。</summary>
public class ButtonGestureRecognizerTests
{

    private readonly List<ButtonGesture> _gestures = [];

    /// <summary>尚未到点的计时，由测试决定何时到点。</summary>
    private readonly List<(TimeSpan Delay, Action Action)> _timers = [];

    private readonly ButtonGestureRecognizer _recognizer;


    public ButtonGestureRecognizerTests()
    {
        _recognizer = new ButtonGestureRecognizer(_gestures.Add, (delay, action) => _timers.Add((delay, action)));
    }


    /// <summary>让目前所有计时到点，包括已经过期的。</summary>
    private void ElapseTimers()
    {
        var timers = _timers.ToArray();
        _timers.Clear();
        foreach (var timer in timers)
        {
            timer.Action();
        }
    }


    [Fact]
    public void Press_FiresOnDown_WhenLongPressIsNotMapped()
    {
        _recognizer.Down(false);
        Assert.Equal([ButtonGesture.Press], _gestures);
        _recognizer.Up();
        Assert.Empty(_timers);
        Assert.Single(_gestures);
    }


    [Fact]
    public void LongPress_FiresWhileHeld_AndReleaseIsIgnored()
    {
        _recognizer.Down(true);
        Assert.Equal(ButtonGestureRecognizer.LongPressTime, Assert.Single(_timers).Delay);
        ElapseTimers();
        Assert.Equal([ButtonGesture.LongPress], _gestures);
        _recognizer.Up();
        ElapseTimers();
        Assert.Single(_gestures);
    }


    [Fact]
    public void Press_FiresOnRelease_WhenLongPressIsMapped()
    {
        _recognizer.Down(true);
        Assert.Empty(_gestures);
        _recognizer.Up();
        Assert.Equal([ButtonGesture.Press], _gestures);
        ElapseTimers();
        Assert.Single(_gestures);
    }


    [Fact]
    public void QuickPresses_EachFire_AndExpiredTimersAreIgnored()
    {
        _recognizer.Down(true);
        _recognizer.Up();
        // 第二次按下时，第一次的长按计时还没到点，到点后不能把第二次算成长按
        _recognizer.Down(true);
        _timers[0].Action();
        Assert.Equal([ButtonGesture.Press], _gestures);
        _recognizer.Up();
        ElapseTimers();
        Assert.Equal([ButtonGesture.Press, ButtonGesture.Press], _gestures);
    }


    [Fact]
    public async Task DefaultTimer_RecognizesLongPress()
    {
        var source = new TaskCompletionSource<ButtonGesture>();
        var recognizer = new ButtonGestureRecognizer(source.SetResult);
        recognizer.Down(true);
        Assert.Equal(ButtonGesture.LongPress, await source.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }


}

using Starward.Features.GamepadControl;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;


/// <summary>手柄导航键的单击、双击与长按识别。</summary>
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
    public void Press_FiresOnDown_WhenNothingElseIsMapped()
    {
        _recognizer.Down(false, false);
        Assert.Equal([ButtonGesture.Press], _gestures);
        _recognizer.Up();
        Assert.Empty(_timers);
        Assert.Single(_gestures);
    }


    [Fact]
    public void Press_WaitsForSecondPress_WhenDoublePressIsMapped()
    {
        _recognizer.Down(true, false);
        _recognizer.Up();
        Assert.Empty(_gestures);
        Assert.Equal(ButtonGestureRecognizer.DoublePressInterval, Assert.Single(_timers).Delay);
        ElapseTimers();
        Assert.Equal([ButtonGesture.Press], _gestures);
    }


    [Fact]
    public void DoublePress_FiresOnce()
    {
        _recognizer.Down(true, true);
        _recognizer.Up();
        _recognizer.Down(true, true);
        Assert.Equal([ButtonGesture.DoublePress], _gestures);
        // 第二次按住不放也不能再算长按或单击
        ElapseTimers();
        _recognizer.Up();
        ElapseTimers();
        Assert.Single(_gestures);
    }


    [Fact]
    public void LongPress_FiresWhileHeld_AndReleaseIsIgnored()
    {
        _recognizer.Down(true, true);
        Assert.Equal(ButtonGestureRecognizer.LongPressTime, Assert.Single(_timers).Delay);
        ElapseTimers();
        Assert.Equal([ButtonGesture.LongPress], _gestures);
        _recognizer.Up();
        ElapseTimers();
        Assert.Single(_gestures);
    }


    [Fact]
    public void Press_FiresOnRelease_WhenOnlyLongPressIsMapped()
    {
        _recognizer.Down(false, true);
        Assert.Empty(_gestures);
        _recognizer.Up();
        Assert.Equal([ButtonGesture.Press], _gestures);
        ElapseTimers();
        Assert.Single(_gestures);
    }


    [Fact]
    public void ThreePresses_AreDoublePressAndPress()
    {
        for (int i = 0; i < 3; i++)
        {
            _recognizer.Down(true, false);
            _recognizer.Up();
        }
        ElapseTimers();
        Assert.Equal([ButtonGesture.DoublePress, ButtonGesture.Press], _gestures);
    }


    [Fact]
    public async Task DefaultTimer_RecognizesLongPress()
    {
        var source = new TaskCompletionSource<ButtonGesture>();
        var recognizer = new ButtonGestureRecognizer(source.SetResult);
        recognizer.Down(false, true);
        Assert.Equal(ButtonGesture.LongPress, await source.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }


}

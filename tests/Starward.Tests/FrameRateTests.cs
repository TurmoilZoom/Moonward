using Starward.Features.PerformanceOverlay;
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Starward.Tests;

public class FrameRateTests
{

    /// <summary>每秒 10000，一个单位是 0.1 毫秒。</summary>
    private const long Frequency = 10_000;


    /// <summary>从指定时间开始，按固定间隔加入若干帧。</summary>
    /// <returns>最后一帧的时间。</returns>
    private static long AddFrames(FrameRateCalculator calculator, ulong swapChain, long start, long interval, int count)
    {
        for (int i = 0; i < count; i++)
        {
            calculator.Add(swapChain, start + i * interval);
        }
        return start + (count - 1) * interval;
    }


    [Theory]
    [InlineData(20, 500)]
    [InlineData(100, 100)]
    [InlineData(500, 20)]
    [InlineData(2000, 5)]
    public void SteadyFrames(int interval, double expected)
    {
        var calculator = new FrameRateCalculator(Frequency);
        long end = AddFrames(calculator, 1, 1000, interval, 3000);
        (double? average, double? low) = calculator.Get(end);
        Assert.Equal(expected, average!.Value, 6);
        Assert.Equal(expected, low!.Value, 6);
    }


    [Fact]
    public void NoFrames_HaveNoResult()
    {
        var calculator = new FrameRateCalculator(Frequency);
        Assert.Equal((null, null), calculator.Get(0));
        calculator.Add(1, 100);
        Assert.Equal((null, null), calculator.Get(100));
        calculator.Add(1, 200);
        Assert.Equal((100.0, null), calculator.Get(200));
        calculator.Clear();
        Assert.Equal((null, null), calculator.Get(200));
    }


    [Fact]
    public void Low_NeedsAHundredFrames()
    {
        var calculator = new FrameRateCalculator(Frequency);
        long end = AddFrames(calculator, 1, 0, 100, 100);
        Assert.Null(calculator.Get(end).Low);
        calculator.Add(1, end + 100);
        Assert.Equal(100, calculator.Get(end + 100).Low!.Value, 6);
    }


    [Fact]
    public void Low_IsTheAverageOfTheSlowestFrames()
    {
        // 1000 帧里有 10 帧长 40 毫秒，正好是最慢的 1%；再多一帧稍慢的，不影响结果
        var calculator = new FrameRateCalculator(Frequency);
        long time = 0;
        calculator.Add(1, time);
        for (int i = 0; i < 1000; i++)
        {
            time += i % 100 == 50 ? 400 : i == 5 ? 150 : 100;
            calculator.Add(1, time);
        }
        (double? average, double? low) = calculator.Get(time);
        Assert.Equal(25, low!.Value, 6);
        Assert.InRange(average!.Value, 95, 100);
    }


    [Fact]
    public void Average_FollowsTheLastSecondOnly()
    {
        var calculator = new FrameRateCalculator(Frequency);
        long end = AddFrames(calculator, 1, 0, 50, 1000);
        end = AddFrames(calculator, 1, end + 200, 200, 100);
        (double? average, double? low) = calculator.Get(end);
        Assert.Equal(50, average!.Value, 6);
        Assert.Equal(50, low!.Value, 6);
    }


    [Fact]
    public void Low_ForgetsFramesOlderThanThirtySeconds()
    {
        var calculator = new FrameRateCalculator(Frequency);
        calculator.Add(1, 0);
        // 开头卡了一秒
        long end = AddFrames(calculator, 1, Frequency, 100, 2800);
        Assert.True(calculator.Get(end).Low < 30);
        end = AddFrames(calculator, 1, end + 100, 100, 400);
        Assert.Equal(100, calculator.Get(end).Low!.Value, 6);
    }


    [Fact]
    public void FramesOutOfOrder_AreSorted()
    {
        var calculator = new FrameRateCalculator(Frequency);
        long[] times = [.. Enumerable.Range(0, 300).Select(x => x * 100L)];
        // 每十帧倒着送来
        foreach (long time in times.Chunk(10).SelectMany(x => x.Reverse()))
        {
            calculator.Add(1, time);
        }
        (double? average, double? low) = calculator.Get(times[^1]);
        Assert.Equal((100.0, 100.0), (Math.Round(average!.Value, 6), Math.Round(low!.Value, 6)));
    }


    [Fact]
    public void TheBusiestSwapChainIsTheGame()
    {
        var calculator = new FrameRateCalculator(Frequency);
        AddFrames(calculator, 1, 0, 333, 60);
        long end = AddFrames(calculator, 2, 0, 100, 200);
        Assert.Equal(100, calculator.Get(end).Average!.Value, 6);
        // 换了窗口大小，画面改由新的交换链提交
        end = AddFrames(calculator, 3, end + 100, 50, 400);
        Assert.Equal(200, calculator.Get(end).Average!.Value, 6);
    }


    [Fact]
    public void StalledPicture_IsZero()
    {
        var calculator = new FrameRateCalculator(Frequency);
        long end = AddFrames(calculator, 1, 0, 100, 500);
        // 事件会晚一点送到，这点时间不算停住
        Assert.Equal(100, calculator.Get(end + Frequency).Average!.Value, 6);
        (double? average, double? low) = calculator.Get(end + 3 * Frequency);
        Assert.Equal(0, average);
        Assert.Equal(100, low!.Value, 6);
    }


    [Fact]
    public void TooManyFrames_KeepTheLatest()
    {
        var calculator = new FrameRateCalculator(Frequency);
        long end = AddFrames(calculator, 1, 0, 1, 200_000);
        Assert.Equal(Frequency, calculator.Get(end).Average!.Value, 6);
    }


    /// <summary>结构的大小与 Windows SDK 头文件里的一致（64 位）。写错了不会报错，只会读到乱的数据或写坏内存。</summary>
    [Fact]
    public void EventTraceStructures_MatchTheHeaders()
    {
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(120, Unsafe.SizeOf<EventTraceInterop.EVENT_TRACE_PROPERTIES>());
        Assert.Equal(48, Unsafe.SizeOf<EventTraceInterop.ENABLE_TRACE_PARAMETERS>());
        Assert.Equal(16, Unsafe.SizeOf<EventTraceInterop.EVENT_FILTER_DESCRIPTOR>());
        Assert.Equal(88, Unsafe.SizeOf<EventTraceInterop.EVENT_TRACE>());
        Assert.Equal(280, Unsafe.SizeOf<EventTraceInterop.TRACE_LOGFILE_HEADER>());
        Assert.Equal(448, Unsafe.SizeOf<EventTraceInterop.EVENT_TRACE_LOGFILE>());
        Assert.Equal(112, Unsafe.SizeOf<EventTraceInterop.EVENT_RECORD>());
    }

}

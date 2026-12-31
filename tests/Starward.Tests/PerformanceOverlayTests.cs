using Starward.Features.PerformanceOverlay;
using System;
using System.Linq;
using System.Numerics;
using Xunit;

namespace Starward.Tests;

public class PerformanceOverlayTests
{

    private const ulong GB = 1UL << 30;

    private static readonly PerformanceSnapshot FullSnapshot = new()
    {
        FrameRate = 117.4,
        FrameRateLow = 83.6,
        GpuUsage = 99.6,
        GpuTemperature = 54.4,
        GpuFanSpeed = 1602,
        GpuFanSpeedMax = 3600,
        GpuClock = 2985,
        GpuPower = 55.6,
        GpuMemoryUsed = 3 * GB + GB / 10,
        GpuMemoryTotal = 16 * GB,
        CpuUsage = 8.7,
        CpuCoreUsage = 71.2,
        CpuClock = 3954,
        CpuPower = 30.4,
        MemoryUsed = 18 * GB,
        MemoryTotal = 32 * GB,
    };


    [Fact]
    public void Entries_AreFormattedInDisplayOrder()
    {
        string[] values = [.. PerformanceOverlayText.GetEntries(FullSnapshot, PerformanceOverlayItems.All).Select(x => x.Value)];
        Assert.Equal(["117", "84", "100%", "54 °C", "1602 RPM", "2985 MHz", "56%", "3.1 / 16.0 GB", "9%", "71%", "3.95 GHz", "30 W", "18.0 / 32.0 GB"], values);
    }


    [Fact]
    public void Entries_ReservedWidthIsNotShorterThanTheValue()
    {
        Assert.All(PerformanceOverlayText.GetEntries(FullSnapshot, PerformanceOverlayItems.All), x => Assert.True(x.Template.Length >= x.Value.Length, x.ToString()));
    }


    [Fact]
    public void Entries_SkipUncheckedAndUnavailableItems()
    {
        PerformanceSnapshot snapshot = FullSnapshot with { CpuPower = null, GpuTemperature = null };
        PerformanceOverlayItems[] items = [.. PerformanceOverlayText.GetEntries(snapshot, PerformanceOverlayItems.All & ~PerformanceOverlayItems.GpuClock).Select(x => x.Item)];
        Assert.Equal([
            PerformanceOverlayItems.FrameRate,
            PerformanceOverlayItems.FrameRateLow,
            PerformanceOverlayItems.GpuUsage,
            PerformanceOverlayItems.GpuFan,
            PerformanceOverlayItems.GpuPower,
            PerformanceOverlayItems.GpuMemory,
            PerformanceOverlayItems.CpuUsage,
            PerformanceOverlayItems.CpuCoreUsage,
            PerformanceOverlayItems.CpuClock,
            PerformanceOverlayItems.Memory,
        ], items);
        Assert.Empty(PerformanceOverlayText.GetEntries(FullSnapshot, PerformanceOverlayItems.None));
        Assert.Empty(PerformanceOverlayText.GetEntries(new PerformanceSnapshot(), PerformanceOverlayItems.All));
    }


    [Fact]
    public void Entries_FollowTheCustomOrder()
    {
        PerformanceOverlayItems[] order = PerformanceOverlayOrder.Complete([PerformanceOverlayItems.Memory, PerformanceOverlayItems.CpuUsage, PerformanceOverlayItems.GpuUsage]);
        PerformanceOverlayItems[] items = [.. PerformanceOverlayText.GetEntries(FullSnapshot, PerformanceOverlayPresets.Compact | PerformanceOverlayItems.Memory, order).Select(x => x.Item)];
        Assert.Equal([PerformanceOverlayItems.Memory, PerformanceOverlayItems.CpuUsage, PerformanceOverlayItems.GpuUsage, PerformanceOverlayItems.GpuTemperature], items);
    }


    /// <summary>默认顺序要包含全部项目，漏掉的就永远排不出来。</summary>
    [Fact]
    public void Order_DefaultHasEveryItemOnce()
    {
        Assert.Equal(PerformanceOverlayItems.All, PerformanceOverlayOrder.Default.Aggregate((x, y) => x | y));
        Assert.Equal(PerformanceOverlayOrder.Default.Length, BitOperations.PopCount((uint)PerformanceOverlayItems.All));
        Assert.Null(PerformanceOverlayOrder.Serialize(PerformanceOverlayOrder.Parse(null)));
        Assert.Null(PerformanceOverlayOrder.Serialize(PerformanceOverlayOrder.Parse("")));
    }


    [Fact]
    public void Order_RoundTrips()
    {
        PerformanceOverlayItems[] order = [.. PerformanceOverlayOrder.Default.Reverse()];
        Assert.Equal(order, PerformanceOverlayOrder.Parse(PerformanceOverlayOrder.Serialize(order)));
    }


    [Theory]
    // 处理器整组移到最前，没勾选的频率、功耗跟着走
    [InlineData("CpuUsage,CpuCoreUsage,GpuUsage,GpuTemperature,GpuMemory,Memory", "FrameRate,FrameRateLow,CpuUsage,CpuCoreUsage,CpuClock,CpuPower,GpuUsage,GpuTemperature,GpuFan,GpuClock,GpuPower,GpuMemory,Memory")]
    // 组里的第一项没勾选时，排在同组的前面；整组都没勾选的，跟在默认顺序里的前一组后面
    [InlineData("CpuCoreUsage,GpuTemperature", "FrameRate,FrameRateLow,CpuUsage,CpuCoreUsage,CpuClock,CpuPower,Memory,GpuUsage,GpuTemperature,GpuFan,GpuClock,GpuPower,GpuMemory")]
    // 同一硬件被有意拆开时，保持拆开
    [InlineData("GpuUsage,CpuUsage,GpuTemperature", "FrameRate,FrameRateLow,GpuUsage,CpuUsage,CpuCoreUsage,CpuClock,CpuPower,Memory,GpuTemperature,GpuFan,GpuClock,GpuPower,GpuMemory")]
    // 不认识的、重复的、不是单独一项的名称都跳过
    [InlineData("Memory, Unknown,All,1,Memory,FrameRate", "Memory,FrameRate,FrameRateLow,GpuUsage,GpuTemperature,GpuFan,GpuClock,GpuPower,GpuMemory,CpuUsage,CpuCoreUsage,CpuClock,CpuPower")]
    public void Order_MissingItemsStayWithTheirHardware(string value, string expected)
    {
        Assert.Equal(expected, string.Join(',', PerformanceOverlayOrder.Parse(value)));
    }


    [Theory]
    [InlineData(0, "0", "000")]
    [InlineData(999.4, "999", "000")]
    [InlineData(999.5, "1000", "0000")]
    public void Entries_FrameRateReservesAFourthDigitOnlyWhenNeeded(double value, string text, string template)
    {
        PerformanceOverlayEntry entry = Assert.Single(PerformanceOverlayText.GetEntries(FullSnapshot with { FrameRate = value }, PerformanceOverlayItems.FrameRate));
        Assert.Equal((text, template, null), (entry.Value, entry.Template, entry.Maximum));
    }


    [Fact]
    public void Entries_GpuPowerPrefersWattsOverPercentage()
    {
        PerformanceOverlayEntry percentage = Assert.Single(PerformanceOverlayText.GetEntries(FullSnapshot, PerformanceOverlayItems.GpuPower));
        Assert.Equal(("56%", 55.6, 100.0), (percentage.Value, percentage.Number, percentage.Maximum));

        PerformanceSnapshot snapshot = FullSnapshot with { GpuPowerWatts = 100.1, GpuPowerLimitWatts = 180 };
        PerformanceOverlayEntry watts = Assert.Single(PerformanceOverlayText.GetEntries(snapshot, PerformanceOverlayItems.GpuPower));
        Assert.Equal(("100 W", 100.1, 180.0), (watts.Value, watts.Number, watts.Maximum));
        Assert.True(watts.Template.Length >= watts.Value.Length);

        // 读不到上限时照样显示瓦数，只是不画进度条
        Assert.Null(Assert.Single(PerformanceOverlayText.GetEntries(snapshot with { GpuPowerLimitWatts = null }, PerformanceOverlayItems.GpuPower)).Maximum);
    }


    [Fact]
    public void Entries_HideTheSmallVideoMemoryOfIntegratedGraphics()
    {
        PerformanceSnapshot snapshot = FullSnapshot with { GpuMemoryUsed = 50UL << 20, GpuMemoryTotal = 128UL << 20 };
        Assert.Empty(PerformanceOverlayText.GetEntries(snapshot, PerformanceOverlayItems.GpuMemory));
    }


    [Theory]
    [InlineData(1_000_000, 6_000_000, 1000, 50)]
    [InlineData(0, 11_000_000, 1000, 100)]
    [InlineData(6_000_000, 1_000_000, 1000, 0)]
    [InlineData(0, 1_000_000, 0, 0)]
    public void GetUsage(long previous, long current, int milliseconds, double expected)
    {
        Assert.Equal(expected, PerformanceOverlayText.GetUsage(previous, current, TimeSpan.FromMilliseconds(milliseconds)), 3);
    }


    [Fact]
    public void GetCpuClock_TakesTheFastestCoreIncludingTurbo()
    {
        // 小核固定报基准频率，汇总项是平均值，两者都不能影响结果
        (string, double)[] clocks = [("0,0", 3700), ("0,1", 3700), ("0,12", 3686), ("0,_Total", 9999), ("_Total", 9999)];
        (string, double)[] performance = [("0,0", 121.6), ("0,1", 90), ("0,12", 100), ("0,_Total", 200), ("_Total", 200)];
        Assert.Equal(4499.2, PerformanceOverlayText.GetCpuClock(clocks, performance)!.Value, 3);
        Assert.Null(PerformanceOverlayText.GetCpuClock([], performance));
        Assert.Null(PerformanceOverlayText.GetCpuClock(clocks, []));
        Assert.Null(PerformanceOverlayText.GetCpuClock([("0,0", 0)], [("0,0", 100)]));
    }


    [Fact]
    public void GetCpuUsage_TotalAndBusiestAgree()
    {
        // 四个核心各过了 1000：一个满载、一个三成、两个空闲
        CoreTimes[] previous = [new(500, 1000), new(0, 1000), new(700, 1000), new(900, 1000)];
        CoreTimes[] current = [new(500, 2000), new(700, 2000), new(1700, 2000), new(1900, 2000)];
        (double? total, double? busiest) = PerformanceOverlayText.GetCpuUsage(previous, current);
        Assert.Equal(32.5, total!.Value, 3);
        Assert.Equal(100, busiest!.Value, 3);
    }


    [Fact]
    public void GetCpuUsage_HandlesMissingAndOddData()
    {
        Assert.Equal((null, null), PerformanceOverlayText.GetCpuUsage([], []));
        Assert.Equal((null, null), PerformanceOverlayText.GetCpuUsage([], [new(0, 1000)]));
        Assert.Equal((null, null), PerformanceOverlayText.GetCpuUsage([new(0, 1000)], [new(0, 1000)]));
        // 空闲时间的统计可能稍早或稍晚，不能算出负数或超过 100
        Assert.Equal((0, 0), PerformanceOverlayText.GetCpuUsage([new(0, 1000)], [new(1010, 2000)]));
        Assert.Equal((100, 100), PerformanceOverlayText.GetCpuUsage([new(10, 1000)], [new(0, 2000)]));
    }


    [Theory]
    [InlineData(79.9, null, 87.0, PerformanceOverlayLevel.Normal)]
    [InlineData(80.0, null, 87.0, PerformanceOverlayLevel.Warning)]
    [InlineData(85.0, null, 87.0, PerformanceOverlayLevel.Critical)]
    [InlineData(82.0, 83.0, 95.0, PerformanceOverlayLevel.Normal)]
    [InlineData(83.0, 83.0, 95.0, PerformanceOverlayLevel.Warning)]
    [InlineData(99.0, null, null, PerformanceOverlayLevel.Normal)]
    [InlineData(null, null, 87.0, PerformanceOverlayLevel.Normal)]
    public void GetTemperatureLevel(double? temperature, double? warning, double? max, object expected)
    {
        Assert.Equal(expected, PerformanceOverlayText.GetTemperatureLevel(temperature, warning, max));
    }


    [Fact]
    public void Entries_OnlyTheTemperatureCarriesALevel()
    {
        PerformanceSnapshot snapshot = FullSnapshot with { GpuTemperatureLevel = PerformanceOverlayLevel.Critical };
        PerformanceOverlayItems[] items = [.. PerformanceOverlayText.GetEntries(snapshot, PerformanceOverlayItems.All).Where(x => x.Level is not PerformanceOverlayLevel.Normal).Select(x => x.Item)];
        Assert.Equal([PerformanceOverlayItems.GpuTemperature], items);
    }


    [Fact]
    public void Entries_StoppedFanIsShownButMissingFanIsNot()
    {
        PerformanceOverlayEntry stopped = Assert.Single(PerformanceOverlayText.GetEntries(FullSnapshot with { GpuFanSpeed = 0 }, PerformanceOverlayItems.GpuFan));
        Assert.Equal(("0 RPM", 3600.0), (stopped.Value, stopped.Maximum));
        Assert.Empty(PerformanceOverlayText.GetEntries(FullSnapshot with { GpuFanSpeed = null, GpuFanSpeedMax = null }, PerformanceOverlayItems.GpuFan));
    }


    [Fact]
    public void Entries_ThrottleIsAttachedToTheClock()
    {
        // 功耗限制只写在频率后面，不变色
        PerformanceOverlayEntry[] power = [.. PerformanceOverlayText.GetEntries(FullSnapshot with { GpuThrottle = GpuThrottle.Power }, PerformanceOverlayItems.All)];
        Assert.Equal([PerformanceOverlayItems.GpuClock], power.Where(x => x.Throttle is GpuThrottle.Power).Select(x => x.Item));
        Assert.All(power, x => Assert.Equal(PerformanceOverlayLevel.Normal, x.Level));

        // 温度限制时，没有给出温度上限的显卡也提醒
        PerformanceSnapshot hot = FullSnapshot with { GpuThrottle = GpuThrottle.Temperature };
        PerformanceOverlayEntry[] warned = [.. PerformanceOverlayText.GetEntries(hot, PerformanceOverlayItems.All).Where(x => x.Level is PerformanceOverlayLevel.Warning)];
        Assert.Equal([PerformanceOverlayItems.GpuTemperature, PerformanceOverlayItems.GpuClock], warned.Select(x => x.Item));

        // 温度本来已经是红色的，不能降回黄色
        PerformanceOverlayEntry temperature = Assert.Single(PerformanceOverlayText.GetEntries(hot with { GpuTemperatureLevel = PerformanceOverlayLevel.Critical }, PerformanceOverlayItems.GpuTemperature));
        Assert.Equal(PerformanceOverlayLevel.Critical, temperature.Level);
    }


    [Theory]
    [InlineData(0x0, GpuThrottle.None)]
    // 空闲、应用程序时钟、笼统的硬件降频、同步加速、显示时钟
    [InlineData(0x1 | 0x2 | 0x8 | 0x10 | 0x100, GpuThrottle.None)]
    [InlineData(0x4, GpuThrottle.Power)]
    [InlineData(0x88, GpuThrottle.Power)]
    [InlineData(0x20, GpuThrottle.Temperature)]
    [InlineData(0x48 | 0x4, GpuThrottle.Temperature)]
    public void Throttle_FromNvidia(ulong reasons, object expected)
    {
        Assert.Equal(expected, GpuThrottleCalculator.FromNvidia(reasons));
    }


    [Theory]
    [InlineData(1, 0, GpuThrottle.None)]
    [InlineData(1, 1, GpuThrottle.Power)]
    [InlineData(1, 4, GpuThrottle.Power)]
    [InlineData(1, 3, GpuThrottle.Temperature)]
    [InlineData(1, 8, GpuThrottle.None)]
    [InlineData(0, 2, null)]
    public void Throttle_FromAmd(int supported, int status, object? expected)
    {
        var sensors = new (int, int)[256];
        sensors[35] = (supported, status);
        Assert.Equal(expected, GpuThrottleCalculator.FromAmd(sensors));
        Assert.Null(GpuThrottleCalculator.FromAmd(sensors.AsSpan(0, 35)));
    }


    [Theory]
    // 偶尔闪过一次的不显示
    [InlineData("-P----P---", "----------")]
    // 连续出现时第三次开始显示，中间断一两次不消失，停下来后才取消
    [InlineData("PPPPP-P-PPPPP-----", "--PPPPPPPPPPPPPP--")]
    // 温度限制优先，过去之后回到功耗限制
    [InlineData("PPPTTTTTPPPPP", "--PPPTTTTTTPP")]
    public void ThrottleFilter_IgnoresFlickers(string samples, string expected)
    {
        var filter = new GpuThrottleFilter();
        Assert.Equal(expected, string.Concat(samples.Select(x => filter.Add(Parse(x)) switch { GpuThrottle.Power => 'P', GpuThrottle.Temperature => 'T', _ => '-' })));

        static GpuThrottle Parse(char value) => value switch { 'P' => GpuThrottle.Power, 'T' => GpuThrottle.Temperature, _ => GpuThrottle.None };
    }


    [Fact]
    public void ThrottleFilter_RestartsAfterInterruption()
    {
        var filter = new GpuThrottleFilter();
        for (int i = 0; i < 5; i++)
        {
            filter.Add(GpuThrottle.Temperature);
        }
        Assert.Equal(GpuThrottle.Temperature, filter.Add(GpuThrottle.None));
        Assert.Null(filter.Add(null));
        Assert.Equal(GpuThrottle.None, filter.Add(GpuThrottle.Temperature));
    }


    [Fact]
    public void Presets_AreRecognizedAndGrow()
    {
        for (int i = 0; i < PerformanceOverlayPresets.All.Length; i++)
        {
            Assert.Equal(i, PerformanceOverlayPresets.IndexOf(PerformanceOverlayPresets.All[i]));
            Assert.True(i == 0 || PerformanceOverlayPresets.All[i].HasFlag(PerformanceOverlayPresets.All[i - 1]));
            // 设置按名称保存，要能原样读回来
            Assert.Equal(PerformanceOverlayPresets.All[i], Enum.Parse<PerformanceOverlayItems>(PerformanceOverlayPresets.All[i].ToString()));
        }
        Assert.Equal(-1, PerformanceOverlayPresets.IndexOf(PerformanceOverlayItems.GpuUsage));
        Assert.Equal(-1, PerformanceOverlayPresets.IndexOf(PerformanceOverlayItems.None));
    }


    [Fact]
    public void GetPackagePower_SumsPackagesOnly()
    {
        Assert.Equal(75, PerformanceOverlayText.GetPackagePower([
            ("rapl_package0_dram", 0),
            ("rapl_package0_pkg", 45_000),
            ("RAPL_Package0_PP0", 30_000),
            ("RAPL_Package1_PKG", 30_000),
            ("_Total", 9_000),
        ]));
        Assert.Null(PerformanceOverlayText.GetPackagePower([]));
        Assert.Null(PerformanceOverlayText.GetPackagePower([("RAPL_Package0_PKG", 0)]));
    }


    [Fact]
    public void GetIntelIntegratedPower_TakesGraphicsChannelOnly()
    {
        Assert.Equal(12.5, GpuPowerCalculator.GetIntelIntegratedPower([
            ("rapl_package0_pkg", 45_000),
            ("RAPL_Package0_PP0", 30_000),
            ("rapl_package0_pp1", 12_500),
            ("_Total", 9_000),
        ]));
        // 没有核显的处理器也有这个通道
        Assert.Equal(0, GpuPowerCalculator.GetIntelIntegratedPower([("RAPL_Package0_PP1", 0)]));
        Assert.Null(GpuPowerCalculator.GetIntelIntegratedPower([("RAPL_Package0_PKG", 45_000)]));
    }


    [Fact]
    public void GetAmdPower_PrefersBoardAndExcludesProcessor()
    {
        var sensors = new (int Supported, int Value)[256];
        Assert.Null(GpuPowerCalculator.GetAmdPower(sensors, false));

        sensors[23] = (1, 190);
        Assert.Equal(190, GpuPowerCalculator.GetAmdPower(sensors, false));
        // 核显的芯片功耗包含处理器，宁可读不到
        Assert.Null(GpuPowerCalculator.GetAmdPower(sensors, true));

        sensors[30] = (1, 12);
        Assert.Equal(12, GpuPowerCalculator.GetAmdPower(sensors, true));

        sensors[73] = (1, 263);
        Assert.Equal(263, GpuPowerCalculator.GetAmdPower(sensors, false));

        // 标为不支持或明显有误的不用
        sensors[73] = (0, 263);
        Assert.Equal(190, GpuPowerCalculator.GetAmdPower(sensors, false));
        sensors[73] = (1, 65535);
        Assert.Equal(190, GpuPowerCalculator.GetAmdPower(sensors, false));
        Assert.Null(GpuPowerCalculator.GetAmdPower([], false));
    }


    [Theory]
    [InlineData(1000.0, 1075.0, 0.5, 150.0)]
    [InlineData(null, 1075.0, 0.5, null)]
    [InlineData(1000.0, null, 0.5, null)]
    [InlineData(1000.0, 1075.0, 0.0, null)]
    [InlineData(1000.0, 1000.0, 0.5, null)]
    [InlineData(1000.0, 3.0, 0.5, null)]
    [InlineData(0.0, 900000.0, 0.5, null)]
    public void GetAveragePower(double? previous, double? current, double seconds, double? expected)
    {
        Assert.Equal(expected, GpuPowerCalculator.GetAveragePower(previous, current, seconds));
    }


    [Theory]
    [InlineData(false)]
    [InlineData(false, "1.2.200.0")]
    [InlineData(false, "1.3.0.0", "1.4.10.0")]
    [InlineData(false, "1.2.269.269", "1.3.0.0")]
    [InlineData(false, "1.2.200.0", "1.2.300.0")]
    [InlineData(true, "1.2.269.268", "1.3.0.0")]
    [InlineData(true, "2.0.0.0", "1.1.0.0")]
    public void IsIntelControlLibraryMixed(bool expected, params string[] versions)
    {
        Assert.Equal(expected, GpuPowerCalculator.IsIntelControlLibraryMixed(versions.Select(Version.Parse)));
    }


    [Fact]
    public void GetAdapterInstancePrefix()
    {
        Assert.Equal("luid_0x00000000_0x0000BA8B_", PerformanceOverlayText.GetAdapterInstancePrefix(0xBA8B));
        Assert.Equal("luid_0x00000001_0xFFFFFFFE_", PerformanceOverlayText.GetAdapterInstancePrefix(0x1_FFFF_FFFE));
    }


    [Theory]
    [InlineData(PerformanceOverlayPosition.TopLeft, 0, 8, 8)]
    [InlineData(PerformanceOverlayPosition.TopCenter, 0, 860, 8)]
    [InlineData(PerformanceOverlayPosition.TopCenter, 30, 860, 38)]
    [InlineData(PerformanceOverlayPosition.TopRight, 30, 1712, 8)]
    [InlineData(PerformanceOverlayPosition.BottomLeft, 0, 8, 1052)]
    [InlineData(PerformanceOverlayPosition.BottomCenter, 30, 860, 1052)]
    [InlineData(PerformanceOverlayPosition.BottomRight, 0, 1712, 1052)]
    public void GetOffset(PerformanceOverlayPosition position, int reserved, int x, int y)
    {
        Assert.Equal((x, y), PerformanceOverlayPlacement.GetOffset(1920, 1080, 200, 20, 8, 8, position, reserved));
    }


    [Theory]
    [InlineData(PerformanceOverlayPosition.TopLeft, 300, 120, 300, 120)]
    [InlineData(PerformanceOverlayPosition.TopCenter, 300, 120, 860, 120)]
    [InlineData(PerformanceOverlayPosition.BottomRight, 300, 120, 1420, 940)]
    [InlineData(PerformanceOverlayPosition.TopLeft, 5000, 5000, 1720, 1060)]
    [InlineData(PerformanceOverlayPosition.BottomRight, 5000, 5000, 0, 0)]
    public void GetOffset_UsesSeparateMarginsAndStaysInside(PerformanceOverlayPosition position, int marginX, int marginY, int x, int y)
    {
        Assert.Equal((x, y), PerformanceOverlayPlacement.GetOffset(1920, 1080, 200, 20, marginX, marginY, position, 0));
    }


    [Theory]
    [InlineData(800, 20, 1000, 700, 1)]
    [InlineData(1000, 20, 500, 700, 0.5)]
    [InlineData(1000, 400, 500, 100, 0.25)]
    public void GetFitScale(double width, double height, double maxWidth, double maxHeight, double expected)
    {
        Assert.Equal(expected, PerformanceOverlayPlacement.GetFitScale(width, height, maxWidth, maxHeight));
    }


    [Fact]
    public void MissingItems_AreReportedOnceAfterFiveSamples()
    {
        PerformanceSnapshot snapshot = FullSnapshot with { CpuPower = null, GpuMemoryUsed = null, GpuFanSpeed = null };
        const PerformanceOverlayItems items = PerformanceOverlayItems.All & ~PerformanceOverlayItems.GpuFan;
        var missing = new PerformanceMissingItems();
        // 没有勾选的不算
        Assert.Equal([0, 0, 0, 0, PerformanceOverlayItems.CpuPower | PerformanceOverlayItems.GpuMemory], Add(5, snapshot));
        Assert.All(Add(10, snapshot), x => Assert.Equal(PerformanceOverlayItems.None, x));
        // 后来才读不到的另外返回
        Assert.Equal(PerformanceOverlayItems.GpuClock, Add(5, snapshot with { GpuClock = null })[^1]);
        missing.Reset();
        Assert.Equal(PerformanceOverlayItems.CpuPower | PerformanceOverlayItems.GpuMemory, Add(5, snapshot)[^1]);

        PerformanceOverlayItems[] Add(int count, PerformanceSnapshot value) => [.. Enumerable.Range(0, count).Select(_ => missing.Add(value, items))];
    }


    [Fact]
    public void MissingItems_IgnoreOccasionalGaps()
    {
        var missing = new PerformanceMissingItems();
        for (int i = 0; i < 50; i++)
        {
            Assert.Equal(PerformanceOverlayItems.None, missing.Add(i % 5 == 4 ? FullSnapshot : FullSnapshot with { GpuPower = null, CpuClock = null }, PerformanceOverlayItems.All));
        }
    }

}

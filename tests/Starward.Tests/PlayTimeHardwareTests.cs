using Starward.Features.PerformanceOverlay;
using Starward.Features.PlayTime;
using System.Text.Json;
using Xunit;

namespace Starward.Tests;

public class PlayTimeHardwareTests
{

    private static PerformanceSnapshot Snapshot(double seconds, double? gpuPower, double? cpuPower, bool isIntegrated = false)
    {
        return new PerformanceSnapshot
        {
            Seconds = seconds,
            GpuTemperature = 60,
            GpuUsage = 90,
            GpuPowerWatts = gpuPower,
            CpuUsage = 20,
            CpuPower = cpuPower,
            IsGpuPowerInCpuPower = isIntegrated,
        };
    }


    [Fact]
    public void Average_IsWeightedByTime()
    {
        var metric = new HardwareMetric();
        metric.Add(100, 1);
        metric.Add(40, 3);
        Assert.Equal(55, metric.Average, 9);
        Assert.Equal(100, metric.Maximum);
        Assert.Equal(4, metric.Seconds);
    }


    [Fact]
    public void MissingOrInvalidValue_DoesNotAffectAverage()
    {
        var metric = new HardwareMetric();
        metric.Add(null, 2);
        Assert.False(metric.HasValue());
        metric.Add(50, 2);
        metric.Add(null, 2);
        metric.Add(double.NaN, 2);
        metric.Add(double.PositiveInfinity, 2);
        metric.Add(90, 0);
        Assert.Equal(50, metric.Average);
        Assert.Equal(50, metric.Maximum);
        Assert.Equal(2, metric.Seconds);
    }


    [Fact]
    public void Energy_IsGpuPlusCpu()
    {
        var hardware = new PlayTimeHardware();
        for (int i = 0; i < 1800; i++)
        {
            hardware.Add(Snapshot(2, 200, 100));
        }
        Assert.Equal(0.3, hardware.GetEnergy()!.Value, 9);
    }


    [Fact]
    public void Energy_CountsIntegratedGpuOnce()
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(3600, 15, 45, isIntegrated: true));
        Assert.Equal(0.045, hardware.GetEnergy()!.Value, 9);
        Assert.Equal(15, hardware.GpuPower.Average);

        // 核显自己的功耗读不到时，处理器的读数里已经包含它
        hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(3600, null, 45, isIntegrated: true));
        Assert.Equal(0.045, hardware.GetEnergy()!.Value, 9);
    }


    [Theory]
    [InlineData(null, 100.0)]
    [InlineData(200.0, null)]
    [InlineData(null, null)]
    public void Energy_NeedsBothPowers(double? gpuPower, double? cpuPower)
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(2, gpuPower, cpuPower));
        Assert.Null(hardware.GetEnergy());
        Assert.True(hardware.HasData());
    }


    [Fact]
    public void ResumeFromSaved_EqualsUninterrupted()
    {
        var whole = new PlayTimeHardware();
        var resumed = new PlayTimeHardware();
        for (int i = 0; i < 100; i++)
        {
            PerformanceSnapshot snapshot = Snapshot(2 + i % 3, 150 + i, 60 + i % 7);
            whole.Add(snapshot);
            resumed.Add(snapshot);
            if (i % 40 == 0)
            {
                string json = JsonSerializer.Serialize(resumed, PlayTimeHardwareJsonContext.Default.PlayTimeHardware);
                resumed = JsonSerializer.Deserialize(json, PlayTimeHardwareJsonContext.Default.PlayTimeHardware)!;
            }
        }
        Assert.Equal(whole.GetEnergy()!.Value, resumed.GetEnergy()!.Value, 12);
        Assert.Equal(whole.GpuPower.Average, resumed.GpuPower.Average, 9);
        Assert.Equal(whole.GpuPower.Maximum, resumed.GpuPower.Maximum);
        Assert.Equal(whole.CpuPower.Seconds, resumed.CpuPower.Seconds);
    }


    [Fact]
    public void NothingReadable_HasNoData()
    {
        var hardware = new PlayTimeHardware();
        Assert.False(hardware.HasData());
        hardware.Add(new PerformanceSnapshot { Seconds = 2 });
        Assert.False(hardware.HasData());
        Assert.Null(hardware.GetEnergy());
    }


    [Fact]
    public void SessionItem_FormatsAverageAndMaximum()
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(1800, 200.4, 99.6));
        hardware.Add(new PerformanceSnapshot { Seconds = 1800, GpuTemperature = 71, GpuUsage = 99, GpuPowerWatts = 300, CpuUsage = 30, CpuPower = 120 });
        var item = SessionItem(hardware);
        Assert.Equal("66 / 71 °C", item.GpuTemperature);
        Assert.Equal("95 / 99%", item.GpuUsage);
        Assert.Equal("250 / 300 W", item.GpuPower);
        Assert.Equal("25 / 30%", item.CpuUsage);
        Assert.Equal("110 / 120 W", item.CpuPower);
        Assert.Equal("0.36 kWh", item.Energy);
    }


    private static PlayTimeSessionItem SessionItem(PlayTimeHardware? hardware, string status = "")
    {
        var item = new PlayTimeSessionItem(0, "2026-12-25 20:00");
        item.Update("1h", hardware, status);
        return item;
    }


    [Fact]
    public void SessionItem_UpdateReplacesEverythingAndNotifies()
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(1800, 200, 100));
        PlayTimeSessionItem item = SessionItem(hardware, "Recording");
        Assert.True(item.HasStatus);
        Assert.NotEqual("", item.Energy);

        int notified = 0;
        item.PropertyChanged += (_, e) => notified += string.IsNullOrEmpty(e.PropertyName) ? 1 : 0;
        item.Update("2h", null, "");
        Assert.Equal(1, notified);
        Assert.False(item.HasStatus);
        Assert.Equal(("2h", "", "", "", "", "", "", ""),
            (item.Duration, item.GpuTemperature, item.GpuThermalThrottling, item.GpuUsage, item.GpuPower, item.CpuUsage, item.CpuPower, item.Energy));
    }


    [Fact]
    public void SessionItem_DistinguishesMissingItemFromNoRecord()
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(Snapshot(2, null, 100));
        var item = SessionItem(hardware);
        Assert.Equal("-", item.GpuPower);
        Assert.Equal("-", item.Energy);
        Assert.Equal("100 / 100 W", item.CpuPower);

        item = SessionItem(null);
        Assert.Equal("", item.GpuPower);
        Assert.Equal("", item.Energy);
    }


    [Fact]
    public void ThermalThrottling_IsShareOfTime()
    {
        var hardware = new PlayTimeHardware();
        hardware.Add(new PerformanceSnapshot { Seconds = 30, GpuThrottle = GpuThrottle.Temperature });
        hardware.Add(new PerformanceSnapshot { Seconds = 60, GpuThrottle = GpuThrottle.Power });
        hardware.Add(new PerformanceSnapshot { Seconds = 110, GpuThrottle = GpuThrottle.None });
        // 读不到的时间不能算成没有降频
        hardware.Add(new PerformanceSnapshot { Seconds = 1000 });
        Assert.Equal(15, hardware.GpuThermalThrottling.Average, 9);
        Assert.Equal("15%", SessionItem(hardware).GpuThermalThrottling);
    }


    [Fact]
    public void ThermalThrottling_IsMissingInOldRecords()
    {
        PlayTimeHardware hardware = JsonSerializer.Deserialize("""{"GpuTemperature":{"Average":60,"Maximum":70,"Seconds":10}}""", PlayTimeHardwareJsonContext.Default.PlayTimeHardware)!;
        var item = SessionItem(hardware);
        Assert.Equal(("60 / 70 °C", "-"), (item.GpuTemperature, item.GpuThermalThrottling));
    }


    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.2, "< 1%")]
    [InlineData(1, "1%")]
    [InlineData(100, "100%")]
    public void ShareText(double percentage, string expected)
    {
        Assert.Equal(expected, PlayTimeSessionItem.GetShareText(percentage));
    }


    [Theory]
    [InlineData(0.004, "< 0.01 kWh")]
    [InlineData(0.01, "0.01 kWh")]
    [InlineData(1.236, "1.24 kWh")]
    [InlineData(123.4, "123.40 kWh")]
    public void EnergyText(double energy, string expected)
    {
        Assert.Equal(expected, PlayTimeSessionItem.GetEnergyText(energy));
    }

}

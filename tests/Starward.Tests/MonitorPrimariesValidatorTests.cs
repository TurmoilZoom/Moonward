using Starward.Features.Screenshot;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 显示器色域是否可用的判断（<see cref="MonitorPrimariesValidator"/>）。
/// </summary>
public class MonitorPrimariesValidatorTests
{

    [Theory]
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.329f)] // sRGB
    [InlineData(0.68f, 0.32f, 0.265f, 0.69f, 0.15f, 0.06f, 0.3127f, 0.329f)] // Display P3
    [InlineData(0.708f, 0.292f, 0.17f, 0.797f, 0.131f, 0.046f, 0.3127f, 0.329f)] // BT.2020
    [InlineData(0.59f, 0.35f, 0.33f, 0.555f, 0.153f, 0.119f, 0.313f, 0.329f)] // 45% NTSC 笔记本屏幕
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.2831f, 0.2971f)] // 偏冷的 9300K 白点
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3457f, 0.3585f)] // D50 白点
    public void RealMonitorsAreUsable(float rx, float ry, float gx, float gy, float bx, float by, float wx, float wy)
    {
        Assert.True(MonitorPrimariesValidator.IsUsable(new(rx, ry), new(gx, gy), new(bx, by), new(wx, wy)));
    }


    [Theory]
    [InlineData(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f)] // 全为 0
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0f, 0f)] // 没有白点
    [InlineData(float.NaN, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.329f)] // NaN
    [InlineData(0.0006246567f, 0.00032234192f, 0.00029277802f, 0.00058555603f, 0.00014686584f, 5.8174133E-05f, 0.00030517578f, 0.00032138824f)] // Windows 10 22H2 实测
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.6f, 0.38f)] // 白点在三角形外
    [InlineData(0.64f, 0.33f, 0.30f, 0.60f, 0.45f, 0.45f, 0.45f, 0.46f)] // 蓝色坐标错误
    [InlineData(0.3f, 0.3f, 0.3f, 0.3f, 0.3f, 0.3f, 0.3f, 0.3f)] // 三原色重合
    public void ImpossiblePrimariesAreRejected(float rx, float ry, float gx, float gy, float bx, float by, float wx, float wy)
    {
        Assert.False(MonitorPrimariesValidator.IsUsable(new(rx, ry), new(gx, gy), new(bx, by), new(wx, wy)));
    }

}

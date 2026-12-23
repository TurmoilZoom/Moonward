using System;
using System.Collections.Generic;

namespace Starward.Features.GameRecord.ZZZ;

/// <summary>
/// 折线图的坐标轴范围：<see cref="Min"/> 到 <see cref="Max"/> 恰好是 <see cref="Step"/> 的整数倍。
/// </summary>
public readonly record struct LineChartAxis(double Min, double Max, double Step)
{

    /// <summary>刻度间隔的数量，刻度线比它多一条。</summary>
    public int IntervalCount => (int)Math.Round((Max - Min) / Step);

}


/// <summary>
/// 折线图的纯计算部分：坐标轴取整与平滑曲线。
/// </summary>
public static class LineChartMath
{


    /// <summary>
    /// 取能容纳全部数据的坐标轴范围，刻度取 1、2、2.5、5 乘以 10 的整数次幂。
    /// </summary>
    /// <param name="min">数据最小值</param>
    /// <param name="max">数据最大值</param>
    /// <param name="maxIntervals">最多分成几格</param>
    public static LineChartAxis CreateAxis(double min, double max, int maxIntervals = 4)
    {
        if (max <= min)
        {
            // 只有一个值时上下各留一点，免得范围为 0
            double padding = max == 0 ? 1 : Math.Abs(max) * 0.1;
            (min, max) = (min - (min == 0 ? 0 : padding), max + padding);
        }
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10((max - min) / maxIntervals)));
        while (true)
        {
            foreach (double factor in (ReadOnlySpan<double>)[1, 2, 2.5, 5])
            {
                double step = factor * magnitude;
                double low = Math.Floor(min / step), high = Math.Ceiling(max / step);
                if (high - low <= maxIntervals)
                {
                    return new LineChartAxis(low * step, high * step, step);
                }
            }
            magnitude *= 10;
        }
    }


    /// <summary>
    /// 单调三次插值的切线斜率（Fritsch–Carlson）。曲线经过每个数据点，相邻两点之间不会超出这两点的范围，
    /// 不会画出数据里没有的峰谷。
    /// </summary>
    /// <param name="points">按 X 严格递增的数据点</param>
    /// <returns>每个点处的斜率</returns>
    public static double[] GetMonotoneTangents(IReadOnlyList<(double X, double Y)> points)
    {
        int count = points.Count;
        double[] tangents = new double[count];
        if (count < 2)
        {
            return tangents;
        }
        double[] slopes = new double[count - 1];
        for (int i = 0; i < count - 1; i++)
        {
            slopes[i] = (points[i + 1].Y - points[i].Y) / (points[i + 1].X - points[i].X);
        }
        tangents[0] = slopes[0];
        tangents[count - 1] = slopes[count - 2];
        for (int i = 1; i < count - 1; i++)
        {
            // 两侧方向相反或有一侧持平，这里是峰谷，切线取水平
            tangents[i] = slopes[i - 1] * slopes[i] <= 0 ? 0 : (slopes[i - 1] + slopes[i]) / 2;
        }
        for (int i = 0; i < count - 1; i++)
        {
            if (slopes[i] == 0)
            {
                tangents[i] = tangents[i + 1] = 0;
                continue;
            }
            double a = tangents[i] / slopes[i], b = tangents[i + 1] / slopes[i];
            double length = Math.Sqrt(a * a + b * b);
            if (length > 3)
            {
                tangents[i] = 3 * a / length * slopes[i];
                tangents[i + 1] = 3 * b / length * slopes[i];
            }
        }
        return tangents;
    }


}

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Starward.Controls;
using Starward.Features.PlayTime;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;

namespace Starward.Features.GameRecord.ZZZ;

/// <summary>
/// 折线图的一条线。
/// </summary>
internal sealed class LineChartSeries
{

    public required Brush Stroke { get; init; }

    /// <summary>数据点画成空心圆，与实心的那条线区分，不只靠颜色。</summary>
    public bool IsHollow { get; init; }

    /// <summary>与 <see cref="LineChartData.Dates"/> 一一对应；null 表示缺数据，线在此处断开。</summary>
    public required IReadOnlyList<double?> Values { get; init; }

}


/// <summary>
/// 折线图的全部数据。
/// </summary>
internal sealed class LineChartData
{

    /// <summary>各点的日期，严格递增；横向间距按日期比例。</summary>
    public required IReadOnlyList<DateTime> Dates { get; init; }

    /// <summary>各点的悬停提示，与 <see cref="Dates"/> 一一对应。</summary>
    public required IReadOnlyList<string> Tooltips { get; init; }

    public required IReadOnlyList<LineChartSeries> Series { get; init; }

    public required LineChartAxis Axis { get; init; }

    /// <summary>数值越小越靠上（排名）。</summary>
    public bool IsInverted { get; init; }

    public required Func<double, string> FormatAxisLabel { get; init; }

}


/// <summary>
/// 按日期排列的折线图：平滑曲线、数据点、纵轴网格线，悬停时显示所在日期的竖线与即时提示。
/// </summary>
public sealed partial class LineChart : Grid
{

    /// <summary>数据点半径。</summary>
    private const double MarkerRadius = 4;

    /// <summary>数据点比这更密时缩小，免得连成一片。</summary>
    private const double DenseSpacing = 14;

    /// <summary>相邻横轴标签之间至少留出的空隙。</summary>
    private const double DateLabelGap = 10;

    /// <summary>绘图区上下留白，容纳最高点的圆点与刻度文字的上半截。</summary>
    private const double PlotInset = 8;

    /// <summary>横轴标签占用的高度。</summary>
    private const double DateLabelHeight = 20;


    private readonly Canvas _canvas = new();

    private LineChartData? _data;

    private double _renderedWidth;


    public LineChart()
    {
        Children.Add(_canvas);
        // 布局回调里不能同步改布局，推到本轮布局之后再画
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width != _renderedWidth)
            {
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Render);
            }
        };
    }


    /// <summary>
    /// 换一份数据并重绘。不做成属性：XAML 类型信息会给公开属性的类型生成无参构造，与 required 成员冲突。
    /// </summary>
    /// <param name="data">图表数据，为 null 时清空</param>
    internal void SetData(LineChartData? data)
    {
        _data = data;
        Render();
    }



    private void Render()
    {
        _canvas.Children.Clear();
        _renderedWidth = ActualWidth;
        if (_data is not { Dates.Count: > 0 } data || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        Brush secondary = ChartHelpers.GetResource<Brush>("TextFillColorSecondaryBrush");
        Brush divider = ChartHelpers.GetResource<Brush>("DividerStrokeColorDefaultBrush");

        // 纵轴：刻度文字右对齐，绘图区从最长的文字右侧开始
        var axisLabels = Enumerable.Range(0, data.Axis.IntervalCount + 1)
            .Select(i => data.Axis.Min + i * data.Axis.Step)
            .Select(value => (Value: value, Text: CreateLabel(data.FormatAxisLabel(value), secondary)))
            .ToList();
        double axisWidth = axisLabels.Max(x => x.Text.DesiredSize.Width);
        double plotTop = PlotInset, plotBottom = ActualHeight - DateLabelHeight - PlotInset;
        double plotLeft = axisWidth + 8 + MarkerRadius * 2, plotRight = ActualWidth - MarkerRadius * 4;

        double GetY(double value)
        {
            double ratio = (value - data.Axis.Min) / (data.Axis.Max - data.Axis.Min);
            return data.IsInverted ? plotTop + ratio * (plotBottom - plotTop) : plotBottom - ratio * (plotBottom - plotTop);
        }

        foreach (var (value, text) in axisLabels)
        {
            double y = GetY(value);
            Place(text, axisWidth - text.DesiredSize.Width, y - text.DesiredSize.Height / 2);
            Place(new Rectangle { Width = ActualWidth - axisWidth - 8, Height = 1, Fill = divider }, axisWidth + 8, Math.Round(y));
        }

        // 横轴：按日期比例；只有一期时放在正中
        DateTime firstDate = data.Dates[0];
        double totalDays = (data.Dates[^1] - firstDate).TotalDays;
        double[] xs = [.. data.Dates.Select(x => totalDays > 0
            ? plotLeft + (x - firstDate).TotalDays / totalDays * (plotRight - plotLeft)
            : (plotLeft + plotRight) / 2)];
        RenderDateLabels(data.Dates, xs, plotBottom + PlotInset, secondary);

        // 悬停竖线垫在曲线下面
        var crosshair = new Rectangle { Width = 1, Height = plotBottom - plotTop, Fill = secondary, Opacity = 0.6, Visibility = Visibility.Collapsed };
        Place(crosshair, 0, plotTop);

        double markerRadius = xs.Length > 1 && (xs[^1] - xs[0]) / (xs.Length - 1) < DenseSpacing ? MarkerRadius / 2 : MarkerRadius;
        foreach (LineChartSeries series in data.Series)
        {
            RenderSeries(series, xs, GetY, plotBottom, markerRadius);
        }

        // 命中区：每个点占到与左右相邻点的中线，整列都能触发
        for (int i = 0; i < xs.Length; i++)
        {
            double left = i == 0 ? axisWidth + 8 : (xs[i - 1] + xs[i]) / 2;
            double right = i == xs.Length - 1 ? ActualWidth : (xs[i] + xs[i + 1]) / 2;
            var hit = new Rectangle
            {
                Width = right - left,
                Height = plotBottom + PlotInset,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            };
            InstantTooltip.SetPlacement(hit, InstantTooltipPlacement.Top);
            InstantTooltip.SetText(hit, data.Tooltips[i]);
            double x = xs[i];
            hit.PointerEntered += (_, _) =>
            {
                Canvas.SetLeft(crosshair, Math.Round(x));
                crosshair.Visibility = Visibility.Visible;
            };
            hit.PointerExited += (_, _) => crosshair.Visibility = Visibility.Collapsed;
            Place(hit, left, 0);
        }
    }


    /// <summary>
    /// 画横轴日期。放不下时隔几个显示一个，从最近一期往前数，保证最近一期总有标签。
    /// </summary>
    private void RenderDateLabels(IReadOnlyList<DateTime> dates, double[] xs, double top, Brush foreground)
    {
        bool multipleYears = dates[0].Year != dates[^1].Year;
        double nextLeft = double.PositiveInfinity;
        for (int i = dates.Count - 1; i >= 0; i--)
        {
            TextBlock label = CreateLabel(dates[i].ToString(multipleYears ? "yy-MM-dd" : "MM-dd"), foreground);
            double left = Math.Min(xs[i] - label.DesiredSize.Width / 2, ActualWidth - label.DesiredSize.Width);
            if (left + label.DesiredSize.Width + DateLabelGap <= nextLeft)
            {
                Place(label, left, top);
                nextLeft = left;
            }
        }
    }


    /// <summary>
    /// 画一条线：缺数据处断开，每一段各画曲线，实心的线下方铺一层很淡的底色。
    /// </summary>
    private void RenderSeries(LineChartSeries series, double[] xs, Func<double, double> getY, double plotBottom, double markerRadius)
    {
        var segment = new List<(double X, double Y)>();
        for (int i = 0; i <= xs.Length; i++)
        {
            if (i < xs.Length && series.Values[i] is double value)
            {
                segment.Add((xs[i], getY(value)));
                continue;
            }
            if (segment.Count > 1)
            {
                if (!series.IsHollow)
                {
                    _canvas.Children.Add(new Path { Data = CreateCurve(segment, plotBottom), Fill = series.Stroke, Opacity = 0.1 });
                }
                _canvas.Children.Add(new Path
                {
                    Data = CreateCurve(segment, null),
                    Stroke = series.Stroke,
                    StrokeThickness = 2,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                });
            }
            foreach (var (x, y) in segment)
            {
                Place(new Ellipse
                {
                    Width = markerRadius * 2,
                    Height = markerRadius * 2,
                    Fill = series.IsHollow ? ChartHelpers.GetResource<Brush>("SolidBackgroundFillColorBaseBrush") : series.Stroke,
                    Stroke = series.Stroke,
                    StrokeThickness = series.IsHollow ? 2 : 0,
                }, x - markerRadius, y - markerRadius);
            }
            segment.Clear();
        }
    }


    /// <summary>
    /// 过所有点的单调三次曲线。
    /// </summary>
    /// <param name="points">至少两个点</param>
    /// <param name="closeAt">不为 null 时向下封闭到这个高度，用于填充</param>
    private static PathGeometry CreateCurve(List<(double X, double Y)> points, double? closeAt)
    {
        double[] tangents = LineChartMath.GetMonotoneTangents(points);
        var figure = new PathFigure { StartPoint = new Point(points[0].X, points[0].Y), IsFilled = closeAt.HasValue, IsClosed = closeAt.HasValue };
        for (int i = 0; i < points.Count - 1; i++)
        {
            var (from, to) = (points[i], points[i + 1]);
            double third = (to.X - from.X) / 3;
            figure.Segments.Add(new BezierSegment
            {
                Point1 = new Point(from.X + third, from.Y + tangents[i] * third),
                Point2 = new Point(to.X - third, to.Y - tangents[i + 1] * third),
                Point3 = new Point(to.X, to.Y),
            });
        }
        if (closeAt is double bottom)
        {
            figure.Segments.Add(new LineSegment { Point = new Point(points[^1].X, bottom) });
            figure.Segments.Add(new LineSegment { Point = new Point(points[0].X, bottom) });
        }
        return new PathGeometry { Figures = { figure } };
    }


    /// <summary>创建并量好尺寸的坐标轴文字。</summary>
    private static TextBlock CreateLabel(string text, Brush foreground)
    {
        var label = new TextBlock { Text = text, FontSize = 11, Foreground = foreground, IsTextScaleFactorEnabled = false };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return label;
    }


    private void Place(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        _canvas.Children.Add(element);
    }


}

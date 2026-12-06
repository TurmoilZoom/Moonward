using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;


namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>
/// 活动日历的等宽多列面板：按可用宽度定列数（每列不窄于 <see cref="MinColumnWidth"/>，最多 <see cref="MaxColumns"/> 列），
/// 行优先排列，同一行的项拉到该行最高项的高度。卡池、活动、挑战都铺满整页宽度，不再左右两栏长短不一。
/// </summary>
/// <remarks>
/// 列数只在测量 / 排列里按传入宽度现算，不回写任何依赖属性（布局回调里改布局属性会再触发布局）。条目有限，不做虚拟化。
/// </remarks>
public sealed partial class ActivityCalendarGridPanel : Panel
{

    /// <summary>每列最小宽度。</summary>
    public double MinColumnWidth { get; set; } = 340;

    /// <summary>最多列数。</summary>
    public int MaxColumns { get; set; } = 3;

    public double ColumnSpacing { get; set; } = 10;

    public double RowSpacing { get; set; } = 10;



    /// <summary>按列宽测量子元素，高度为各行最高项之和加行距。</summary>
    /// <param name="availableSize">可用尺寸；外层 ScrollViewer 禁用了横向滚动，宽度有限。</param>
    /// <returns>期望尺寸。</returns>
    protected override Size MeasureOverride(Size availableSize)
    {
        (int columns, double columnWidth) = GetColumns(availableSize.Width);
        var childSize = new Size(columnWidth, double.PositiveInfinity);
        foreach (UIElement child in Children)
        {
            child.Measure(childSize);
        }
        double height = 0;
        int rows = 0;
        ForEachRow(columns, (start, end) =>
        {
            height += GetRowHeight(start, end);
            rows++;
        });
        if (rows > 1)
        {
            height += (rows - 1) * RowSpacing;
        }
        double width = double.IsInfinity(availableSize.Width)
            ? columns * columnWidth + (columns - 1) * ColumnSpacing
            : availableSize.Width;
        return new Size(width, height);
    }



    /// <summary>行优先排列，每项占满所在格子（宽为列宽，高为该行最高项）。</summary>
    /// <param name="finalSize">最终尺寸。</param>
    /// <returns>最终尺寸。</returns>
    protected override Size ArrangeOverride(Size finalSize)
    {
        (int columns, double columnWidth) = GetColumns(finalSize.Width);
        double y = 0;
        ForEachRow(columns, (start, end) =>
        {
            double rowHeight = GetRowHeight(start, end);
            for (int i = start; i < end; i++)
            {
                double x = (i - start) * (columnWidth + ColumnSpacing);
                Children[i].Arrange(new Rect(x, y, columnWidth, rowHeight));
            }
            y += rowHeight + RowSpacing;
        });
        return finalSize;
    }



    /// <summary>
    /// 按宽度算列数与列宽。
    /// </summary>
    /// <param name="width">可用宽度；无限宽时按一列、最小列宽。</param>
    /// <returns>列数与列宽。</returns>
    private (int Columns, double ColumnWidth) GetColumns(double width)
    {
        if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0)
        {
            return (1, MinColumnWidth);
        }
        int columns = (int)Math.Floor((width + ColumnSpacing) / (MinColumnWidth + ColumnSpacing));
        columns = Math.Clamp(columns, 1, Math.Max(1, MaxColumns));
        double columnWidth = Math.Max(0, (width - (columns - 1) * ColumnSpacing) / columns);
        return (columns, columnWidth);
    }



    /// <summary>
    /// 按列数逐行回调子元素下标区间 [start, end)。
    /// </summary>
    private void ForEachRow(int columns, Action<int, int> action)
    {
        int count = Children.Count;
        for (int start = 0; start < count; start += columns)
        {
            action(start, Math.Min(start + columns, count));
        }
    }



    /// <summary>
    /// 一行的高度：该行已测量子元素的最大期望高度。
    /// </summary>
    private double GetRowHeight(int start, int end)
    {
        double height = 0;
        for (int i = start; i < end; i++)
        {
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }
        return height;
    }


}

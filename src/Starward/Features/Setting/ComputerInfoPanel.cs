using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;


namespace Starward.Features.Setting;

/// <summary>
/// 「我的配置」卡片里各项硬件的排列：只有一项时占满整行，多项时分两列等宽排列，免得硬盘多的电脑把卡片拉得很长。
/// 工具箱的入口卡片也用它排列。
/// </summary>
/// <remarks>
/// 不用工具包的 <c>UniformGrid</c>：它先用更窄的宽度测量子元素，较长的型号会按折成两行计算高度，下面的说明文字被挤出格子裁掉。
/// </remarks>
public sealed partial class ComputerInfoPanel : Panel
{

    /// <summary>两列之间的间距。</summary>
    public double ColumnSpacing { get; set; } = 16;

    /// <summary>行与行之间的间距。</summary>
    public double RowSpacing { get; set; } = 10;


    private int ColumnCount => Children.Count > 1 ? 2 : 1;


    protected override Size MeasureOverride(Size availableSize)
    {
        double columnWidth = GetColumnWidth(availableSize.Width);
        double maxWidth = 0;
        foreach (UIElement child in Children)
        {
            child.Measure(new Size(columnWidth, double.PositiveInfinity));
            maxWidth = Math.Max(maxWidth, child.DesiredSize.Width);
        }
        double height = 0;
        for (int i = 0; i < Children.Count; i += ColumnCount)
        {
            height += GetRowHeight(i) + (i > 0 ? RowSpacing : 0);
        }
        return new Size(maxWidth * ColumnCount + ColumnSpacing * (ColumnCount - 1), height);
    }


    protected override Size ArrangeOverride(Size finalSize)
    {
        double columnWidth = GetColumnWidth(finalSize.Width);
        double y = 0;
        for (int i = 0; i < Children.Count; i += ColumnCount)
        {
            double rowHeight = GetRowHeight(i);
            for (int j = 0; j < ColumnCount && i + j < Children.Count; j++)
            {
                Children[i + j].Arrange(new Rect(j * (columnWidth + ColumnSpacing), y, columnWidth, rowHeight));
            }
            y += rowHeight + RowSpacing;
        }
        return finalSize;
    }


    private double GetColumnWidth(double width)
    {
        return Math.Max(0, (width - ColumnSpacing * (ColumnCount - 1)) / ColumnCount);
    }


    /// <summary>
    /// 一行的高度，取该行各项里最高的。
    /// </summary>
    /// <param name="start">该行第一项的序号</param>
    private double GetRowHeight(int start)
    {
        double height = 0;
        for (int i = start; i < start + ColumnCount && i < Children.Count; i++)
        {
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }
        return height;
    }

}

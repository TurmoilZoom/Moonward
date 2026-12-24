using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;


namespace Starward.Features.Gacha;


/// <summary>
/// 抽卡统计卡片标题行（卡池名 + 连歪 / 连中胶囊 + 抽数）的两种排法：
/// 放得下时同一行；译文较长的语言放不下时，卡池名独占第一行，胶囊与抽数换到第二行。
/// <para>是否换行由页面统一决定，全部卡片一致，免得相邻卡片下方的统计行高低错开。</para>
/// </summary>
internal static class GachaStatsCardTitleLayout
{

    /// <summary>卡片左右内边距之和</summary>
    private const double CardHorizontalPadding = 24;

    /// <summary>标题行各列间距</summary>
    private const double ColumnSpacing = 8;

    /// <summary>卡池名与抽数的字号</summary>
    private const double TitleFontSize = 16;

    /// <summary>独占一行仍放不下时，卡池名缩小的下限；再放不下才用省略号</summary>
    private const double TitleMinFontSize = 12;

    /// <summary>胶囊的字号</summary>
    private const double CapsuleFontSize = 11;

    /// <summary>胶囊左右内边距之和</summary>
    private const double CapsulePadding = 12;

    /// <summary>换行后第二行与卡池名的间距</summary>
    private const double SecondRowSpacing = 2;


    /// <summary>
    /// 卡片宽度下标题行能否排在同一行。只看文字本身的宽度，与卡片当前是哪种排法无关。
    /// </summary>
    /// <param name="stats">卡片对应的卡池统计</param>
    /// <param name="cardWidth">卡片宽度</param>
    /// <returns>放不下、需要换行时为 <see langword="true"/></returns>
    public static bool NeedsStacking(GachaTypeStats stats, double cardWidth)
    {
        // 四列之间共三个间距：Grid 对收起的胶囊仍计列间距
        double width = MeasureText(stats.GachaTypeText, TitleFontSize).Width + MeasureText(stats.Count.ToString(), TitleFontSize).Width + ColumnSpacing * 3;
        if (stats.ShowFiftyFiftyUpStreakCapsule)
        {
            width += MeasureText(stats.MaxFiftyFiftyUpStreakText, CapsuleFontSize).Width + CapsulePadding;
        }
        if (stats.ShowFiftyFiftyMissStreakCapsule)
        {
            width += MeasureText(stats.MaxFiftyFiftyMissStreakText, CapsuleFontSize).Width + CapsulePadding;
        }
        return width > cardWidth - CardHorizontalPadding;
    }


    /// <summary>
    /// 切换标题行排法
    /// </summary>
    /// <param name="stacked">卡池名是否独占一行</param>
    /// <param name="cardWidth">卡片宽度，换行后据此决定卡池名是否要缩小字号</param>
    /// <param name="title">卡池名</param>
    /// <param name="others">胶囊与抽数，换行后移到第二行</param>
    public static void Apply(bool stacked, double cardWidth, TextBlock title, params FrameworkElement[] others)
    {
        Grid.SetColumnSpan(title, stacked ? others.Length + 1 : 1);
        double titleWidth = stacked ? MeasureText(title.Text, TitleFontSize).Width : 0;
        double available = cardWidth - CardHorizontalPadding;
        // 向下取到 0.5，避免四舍五入后又差一点点放不下
        bool shrink = titleWidth > available;
        // 缩小字号的卡片保持原来的行高，否则下方各行会比相邻卡片高出一两个像素
        title.MinHeight = shrink ? MeasureText(title.Text, TitleFontSize).Height : 0;
        title.FontSize = shrink ? Math.Max(TitleMinFontSize, Math.Floor(TitleFontSize * available / titleWidth * 2) / 2) : TitleFontSize;
        foreach (FrameworkElement element in others)
        {
            Grid.SetRow(element, stacked ? 1 : 0);
            element.Margin = new Thickness(0, stacked ? SecondRowSpacing : 0, 0, 0);
        }
    }


    /// <summary>
    /// 单行文字的自然大小
    /// </summary>
    /// <param name="text">文字</param>
    /// <param name="fontSize">字号</param>
    /// <returns>大小（DIP）</returns>
    private static Size MeasureText(string? text, double fontSize)
    {
        TextBlock textBlock = new() { Text = text ?? "", FontSize = fontSize };
        textBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return textBlock.DesiredSize;
    }

}

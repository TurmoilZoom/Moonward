using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Starward.Controls;

/// <summary>
/// 文字被省略号截断时，悬停用 <see cref="InstantTooltip"/> 显示全文；没有截断时不显示提示。
/// <para>
/// 用于列宽固定、又没有地方换行的单行文字（侧栏导航、表格列等），各语言译文长度不一时兜底。
/// 提示方位照常用 <c>sc:InstantTooltip.Placement</c> 设置。
/// </para>
/// <para>
/// XAML 用法：<c>&lt;TextBlock sc:TrimmedTextTooltip.IsEnabled="True" Text="{x:Bind …}" TextTrimming="CharacterEllipsis" /&gt;</c>。
/// 全文在代码里写给 <see cref="InstantTooltip"/>，不会遇到同一元素 x:Bind 两个 Text 的重名问题（CS0102）。
/// </para>
/// </summary>
public static class TrimmedTextTooltip
{

    /// <summary>
    /// 是否启用。只在 <see cref="TextBlock"/> 上有效；在 XAML 里设一次即可，不支持再改回 <see langword="false"/>。
    /// </summary>
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(TrimmedTextTooltip),
            new PropertyMetadata(false, OnIsEnabledChanged));


    /// <summary>读取 <see cref="IsEnabledProperty"/>。</summary>
    /// <param name="element">目标元素。</param>
    /// <returns>是否启用。</returns>
    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);


    /// <summary>设置 <see cref="IsEnabledProperty"/>。</summary>
    /// <param name="element">目标元素。</param>
    /// <param name="value">是否启用。</param>
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);


    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock textBlock && e.NewValue is true)
        {
            textBlock.IsTextTrimmedChanged += (sender, _) => Update(sender);
            // 换了文字但仍是截断状态时不会触发 IsTextTrimmedChanged，提示内容要另外跟着换
            textBlock.RegisterPropertyChangedCallback(TextBlock.TextProperty, (sender, _) => Update((TextBlock)sender));
        }
    }


    /// <summary>
    /// 按当前是否截断设置或清除提示
    /// </summary>
    /// <param name="textBlock">目标文字</param>
    private static void Update(TextBlock textBlock)
    {
        InstantTooltip.SetText(textBlock, textBlock.IsTextTrimmed ? textBlock.Text : null);
    }

}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;


namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>
/// 卡池卡片 / 活动行按是否有详情选模板：有详情用可点开弹出层的按钮，没有用普通卡片。
/// </summary>
/// <remarks>
/// 不在同一个按钮上用 <c>IsHitTestVisible=false</c> 关掉点击：那样整张卡片的子元素也收不到指针，绝区零图标的名称提示会失效。
/// </remarks>
public sealed partial class ActivityCalendarTemplateSelector : DataTemplateSelector
{

    /// <summary>有详情（可点击）时的模板。</summary>
    public DataTemplate? Clickable { get; set; }

    /// <summary>没有详情时的模板。</summary>
    public DataTemplate? Plain { get; set; }



    /// <summary>按数据项是否有详情选模板。</summary>
    /// <param name="item">卡池或活动行数据。</param>
    /// <returns>对应模板。</returns>
    protected override DataTemplate? SelectTemplateCore(object item)
    {
        bool hasDetail = item switch
        {
            ActivityCalendarPoolView pool => pool.HasDetail,
            ActivityCalendarActivityView activity => activity.HasDetail,
            _ => false,
        };
        return hasDetail ? Clickable : Plain;
    }



    /// <summary>与 <see cref="SelectTemplateCore(object)"/> 相同（ItemsControl 调用的是带容器的重载）。</summary>
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container)
    {
        return SelectTemplateCore(item);
    }


}

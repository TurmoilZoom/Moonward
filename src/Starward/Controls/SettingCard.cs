using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Starward.Controls;

/// <summary>
/// 设置页的一行卡片：前导图标 · 标题与说明 · 右侧操作（<see cref="ContentControl.Content"/>）。
/// 外观见 SettingCardStyle.xaml；一组卡片放在 <c>Spacing="8"</c> 的面板里，并标上 <see cref="EntranceAnimation.CascadeItemsProperty"/> 才会逐张入场。
/// </summary>
public sealed partial class SettingCard : ContentControl
{

    private const string DescriptionPresenterName = "DescriptionPresenter";

    private ContentPresenter? _descriptionPresenter;


    /// <summary>前导图标的字形。</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary><see cref="Glyph"/> 的依赖属性。</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingCard), new PropertyMetadata(""));


    /// <summary>前导图标的字体，默认 Segoe Fluent Icons。</summary>
    public FontFamily? IconFontFamily
    {
        get => (FontFamily?)GetValue(IconFontFamilyProperty);
        set => SetValue(IconFontFamilyProperty, value);
    }

    /// <summary><see cref="IconFontFamily"/> 的依赖属性。</summary>
    public static readonly DependencyProperty IconFontFamilyProperty =
        DependencyProperty.Register(nameof(IconFontFamily), typeof(FontFamily), typeof(SettingCard), new PropertyMetadata(null));


    /// <summary>标题：文本，或需要多种颜色、链接时的自定义元素。</summary>
    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary><see cref="Header"/> 的依赖属性。</summary>
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(object), typeof(SettingCard), new PropertyMetadata(null));


    /// <summary>
    /// 标题下的说明：文本，或多行、带链接时的自定义元素。为空时不占高度。
    /// 自定义元素里的 TextBlock 要自己套 SettingCardDescriptionStyle（换行不会从外层继承）。
    /// </summary>
    public object? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary><see cref="Description"/> 的依赖属性。</summary>
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(object), typeof(SettingCard), new PropertyMetadata(null, (d, _) => ((SettingCard)d).UpdateDescriptionVisibility()));


    /// <inheritdoc/>
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _descriptionPresenter = GetTemplateChild(DescriptionPresenterName) as ContentPresenter;
        UpdateDescriptionVisibility();
    }


    /// <summary>没有说明时收起说明行，否则标题下会多出一段行距，标题偏上。</summary>
    private void UpdateDescriptionVisibility()
    {
        if (_descriptionPresenter is not null)
        {
            _descriptionPresenter.Visibility = Description is null or "" ? Visibility.Collapsed : Visibility.Visible;
        }
    }

}

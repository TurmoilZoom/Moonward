using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Features.ComputerInfo;
using System.Collections.Generic;


namespace Starward.Features.Setting;

/// <summary>
/// 「我的配置」页里一个类别的卡片，如处理器、显卡。
/// </summary>
public sealed partial class ComputerInfoCard : UserControl
{

    public ComputerInfoCard()
    {
        InitializeComponent();
    }


    /// <summary>
    /// 类别图标
    /// </summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(ComputerInfoCard), new PropertyMetadata(""));


    /// <summary>
    /// 类别名称
    /// </summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(nameof(Header), typeof(string), typeof(ComputerInfoCard), new PropertyMetadata(""));


    /// <summary>
    /// 该类别下的各项硬件，读取完成前为 null
    /// </summary>
    public List<ComputerInfoItem>? Items
    {
        get => (List<ComputerInfoItem>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(List<ComputerInfoItem>), typeof(ComputerInfoCard), new PropertyMetadata(null));

}

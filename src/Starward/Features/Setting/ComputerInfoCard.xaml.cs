using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Features.ComputerInfo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;


namespace Starward.Features.Setting;

/// <summary>
/// 「我的配置」页里一个类别的卡片，如处理器、显卡。
/// </summary>
public sealed partial class ComputerInfoCard : UserControl
{

    /// <summary>
    /// 超过这段时间还没读完才显示加载动画：平时很快就能读完，一开始就显示只会闪一下
    /// </summary>
    private static readonly TimeSpan LoadingRingDelay = TimeSpan.FromMilliseconds(300);


    private readonly ILogger<ComputerInfoCard> _logger = AppConfig.GetLogger<ComputerInfoCard>();


    public ComputerInfoCard()
    {
        InitializeComponent();
        Loaded += ComputerInfoCard_Loaded;
    }


    /// <summary>
    /// 读取较慢时显示加载动画，例如机械硬盘休眠后要等它转起来才有响应。
    /// </summary>
    private async void ComputerInfoCard_Loaded(object sender, RoutedEventArgs e)
    {
        await Task.Delay(LoadingRingDelay);
        // 等待期间可能已经离开页面
        ProgressRing_Loading.IsActive = IsLoaded && Items is null;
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

    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(List<ComputerInfoItem>), typeof(ComputerInfoCard), new PropertyMetadata(null, OnItemsChanged));


    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not null)
        {
            ((ComputerInfoCard)d).ProgressRing_Loading.IsActive = false;
        }
    }


    /// <summary>
    /// 能更改这些内容的 Windows 设置页，如 <c>ms-settings:display</c>；没有时不显示跳转按钮
    /// </summary>
    public string? SettingsUri
    {
        get => (string?)GetValue(SettingsUriProperty);
        set => SetValue(SettingsUriProperty, value);
    }

    public static readonly DependencyProperty SettingsUriProperty = DependencyProperty.Register(nameof(SettingsUri), typeof(string), typeof(ComputerInfoCard), new PropertyMetadata(null));


    /// <summary>
    /// 跳转按钮的悬停说明，写明过去能改什么
    /// </summary>
    public string SettingsDescription
    {
        get => (string)GetValue(SettingsDescriptionProperty);
        set => SetValue(SettingsDescriptionProperty, value);
    }

    public static readonly DependencyProperty SettingsDescriptionProperty = DependencyProperty.Register(nameof(SettingsDescription), typeof(string), typeof(ComputerInfoCard), new PropertyMetadata(""));


    private Visibility GetSettingsVisibility(List<ComputerInfoItem>? items)
    {
        return SettingsUri is not null && items?.Any(x => x.IsConfigurable) is true ? Visibility.Visible : Visibility.Collapsed;
    }


    private async void Button_Settings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await Launcher.LaunchUriAsync(new Uri(SettingsUri!)))
            {
                _logger.LogWarning("Cannot open {Uri}", SettingsUri);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open {Uri}", SettingsUri);
        }
    }

}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 用示例数值显示一个样式。底图从亮到暗，看得出半透明的面板在不同画面上是否清楚；面板放不下时整体缩小。
/// </summary>
public sealed partial class PerformanceOverlayPreview : Grid
{

    private readonly PerformanceOverlayPanel _panel = new();


    public PerformanceOverlayPreview()
    {
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(12);
        IsHitTestVisible = false;
        Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Offset = 0, Color = Color.FromArgb(255, 0xBF, 0xE0, 0xF2) },
                new GradientStop { Offset = 0.45, Color = Color.FromArgb(255, 0x6F, 0xA0, 0x8A) },
                new GradientStop { Offset = 1, Color = Color.FromArgb(255, 0x1E, 0x2B, 0x2E) },
            },
        };
        Children.Add(new Viewbox
        {
            Child = _panel,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
    }


    /// <summary>显示一个样式。</summary>
    /// <param name="items">要显示的项目，没有时面板不出现，与游戏里一样。</param>
    /// <param name="style">样式。内容改了要换一个新的对象。</param>
    /// <param name="fontSize">文字大小（逻辑像素）。</param>
    /// <param name="opacity">背景不透明度（%）。</param>
    /// <param name="order">全部项目的顺序，为 null 时按默认顺序。</param>
    internal void Show(PerformanceOverlayItems items, PerformanceOverlayStyle style, double fontSize, int opacity, PerformanceOverlayItems[]? order = null)
    {
        _panel.Visibility = items is PerformanceOverlayItems.None ? Visibility.Collapsed : Visibility.Visible;
        if (items is not PerformanceOverlayItems.None)
        {
            _panel.ShowSample(items, style, fontSize, opacity, order);
        }
    }

}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Controls;
using Starward.Features.PerformanceOverlay;

namespace Starward.Features.Setting;

/// <summary>
/// 调整监控项顺序的对话框里的一行。
/// </summary>
public sealed partial class PerformanceOverlayOrderRow : UserControl, IDragReorderRow
{

    /// <param name="item">监控项。</param>
    public PerformanceOverlayOrderRow(PerformanceOverlayItems item)
    {
        InitializeComponent();
        Item = item;
        TextBlock_Name.Text = PerformanceOverlayPanel.GetItemName(item);
    }


    /// <summary>这一行对应的监控项。</summary>
    public PerformanceOverlayItems Item { get; }


    /// <inheritdoc/>
    public void SetDragging(bool dragging)
    {
        Grid_Root.Background = dragging ? (Brush)Application.Current.Resources["CustomOverlayAcrylicBrush"] : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Grid_Root.BorderBrush = dragging ? (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"] : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

}

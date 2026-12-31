using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Starward.Controls;
using Starward.Features.PerformanceOverlay;
using System;
using System.Linq;

namespace Starward.Features.Setting;

/// <summary>
/// 拖动调整性能监控面板各项目的顺序，只列出勾选了的。改动立即保存，正在显示的面板跟着变。
/// </summary>
public sealed partial class PerformanceOverlayOrderDialog : ContentDialog
{

    /// <summary>主体的最小高度，项目少时预览也不会太扁。</summary>
    private const double MinBodyHeight = 240;

    private readonly RowDragReorder _dragReorder;

    /// <summary>勾选的项目，对话框打开期间不会变。</summary>
    private readonly PerformanceOverlayItems _items = AppConfig.PerformanceOverlayItems;


    public PerformanceOverlayOrderDialog()
    {
        InitializeComponent();
        _dragReorder = new RowDragReorder(StackPanel_Items, OnRowsReordered);
        LoadRows();
        Unloaded += (_, _) => ClearRows();
    }


    /// <summary>按现在的顺序生成各行。</summary>
    private void LoadRows()
    {
        ClearRows();
        foreach (PerformanceOverlayItems item in PerformanceOverlayOrder.Parse(AppConfig.PerformanceOverlayItemOrder).Where(x => _items.HasFlag(x)))
        {
            var row = new PerformanceOverlayOrderRow(item);
            _dragReorder.Attach(row);
            StackPanel_Items.Children.Add(row);
        }
        // 每行 34、行间距 2，加上卡片的内边距和描边
        Grid_Body.Height = Math.Max(MinBodyHeight, StackPanel_Items.Children.Count * 36 + 8);
        OnOrderChanged();
    }


    private void ClearRows()
    {
        foreach (PerformanceOverlayOrderRow row in StackPanel_Items.Children.OfType<PerformanceOverlayOrderRow>())
        {
            _dragReorder.Detach(row);
        }
        StackPanel_Items.Children.Clear();
    }


    /// <summary>拖动换位后，面板子元素已是新的先后。</summary>
    private void OnRowsReordered()
    {
        PerformanceOverlayItems[] order = PerformanceOverlayOrder.Complete(StackPanel_Items.Children.OfType<PerformanceOverlayOrderRow>().Select(x => x.Item));
        AppConfig.PerformanceOverlayItemOrder = PerformanceOverlayOrder.Serialize(order);
        OnOrderChanged();
    }


    private void OnOrderChanged()
    {
        Button_Reset.IsEnabled = AppConfig.PerformanceOverlayItemOrder is not null;
        Preview_Order.Show(_items, PerformanceOverlayStyleStore.Current.Style, AppConfig.PerformanceOverlayFontSize, AppConfig.PerformanceOverlayOpacity, PerformanceOverlayOrder.Parse(AppConfig.PerformanceOverlayItemOrder));
    }


    private void Button_Reset_Click(object sender, RoutedEventArgs e)
    {
        AppConfig.PerformanceOverlayItemOrder = null;
        LoadRows();
    }


    private void Button_Close_Click(object sender, RoutedEventArgs e) => Hide();

}

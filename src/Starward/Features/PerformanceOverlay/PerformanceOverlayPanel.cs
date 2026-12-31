using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 面板的内容：按样式排版并更新数值。游戏里的面板、设置页的缩略图和编辑样式时的预览都用它。
/// </summary>
internal sealed partial class PerformanceOverlayPanel : Grid
{

    /// <summary>曲线画多少个点，每秒一个。</summary>
    public const int HistoryLength = 60;

    /// <summary>画面太小时文字最多缩到多小，再小就看不清了。</summary>
    private const double MinFontSize = 8;

    /// <summary>每一项的图示和数值，与上一次排版时的项目一一对应。</summary>
    private readonly List<(OverlayText Value, Action<PerformanceOverlayEntry, Brush>? UpdateIndicator)> _items = [];

    private readonly Dictionary<PerformanceOverlayItems, List<double>> _history = [];

    /// <summary>用过的画刷，换样式时清空。</summary>
    private readonly Dictionary<OverlayColor, Brush> _brushes = [];

    private PerformanceOverlayStyle _style = new();

    /// <summary>当前排版的依据，与 <see cref="_style"/> 有一个变了就重新排版。</summary>
    private string? _layoutKey;

    /// <summary>当前排版的大小（逻辑像素）。</summary>
    private Size _contentSize;

    private int _opacity = -1;


    public PerformanceOverlayPanel()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        // 颜色全部来自样式，不跟随系统的深浅色
        RequestedTheme = ElementTheme.Dark;
        IsHitTestVisible = false;
    }


    /// <summary>记下一次采样的数值，用来画曲线。</summary>
    public void AddHistory(List<PerformanceOverlayEntry> entries)
    {
        foreach (PerformanceOverlayEntry entry in entries)
        {
            if (!_history.TryGetValue(entry.Item, out List<double>? values))
            {
                _history[entry.Item] = values = [];
            }
            values.Add(entry.Number);
            if (values.Count > HistoryLength)
            {
                values.RemoveAt(0);
            }
        }
    }


    /// <summary>清空曲线。中断过采样后，前后两段不能连在一起。</summary>
    public void ClearHistory() => _history.Clear();


    /// <summary>显示固定的示例数值，用于预览。</summary>
    /// <returns>面板的大小（逻辑像素）。</returns>
    public Size ShowSample(PerformanceOverlayItems items, PerformanceOverlayStyle style, double fontSize, int opacity, PerformanceOverlayItems[]? order)
    {
        List<PerformanceOverlayEntry> entries = PerformanceOverlayText.GetEntries(PerformanceOverlaySample.Snapshot, items, order);
        foreach (PerformanceOverlayEntry entry in entries)
        {
            _history[entry.Item] = PerformanceOverlaySample.GetHistory(entry);
        }
        return Update(entries, style, fontSize, opacity, double.PositiveInfinity, double.PositiveInfinity);
    }


    /// <summary>
    /// 更新数值；样式、文字大小、显示的项目或界面语言变化时重新排版。
    /// </summary>
    /// <param name="entries">要显示的项目。</param>
    /// <param name="style">样式。内容改了要换一个新的对象，同一个对象不会重新排版。</param>
    /// <param name="fontSize">文字大小（逻辑像素）。</param>
    /// <param name="opacity">背景不透明度（%）。</param>
    /// <param name="maxWidth">可用宽度（逻辑像素），放不下时缩小文字。</param>
    /// <param name="maxHeight">可用高度（逻辑像素）。</param>
    /// <returns>面板的大小（逻辑像素）。</returns>
    public Size Update(List<PerformanceOverlayEntry> entries, PerformanceOverlayStyle style, double fontSize, int opacity, double maxWidth, double maxHeight)
    {
        string key = $"{fontSize}|{maxWidth}|{maxHeight}|{string.Join('|', entries.Select(x => $"{GetLabel(x.Item, style.Layout)}:{GetText(x, x.Template)}"))}";
        if (style != _style || key != _layoutKey)
        {
            if (style != _style)
            {
                _style = style;
                _opacity = -1;
                _brushes.Clear();
            }
            _contentSize = Build(entries, fontSize);
            double fit = PerformanceOverlayPlacement.GetFitScale(_contentSize.Width, _contentSize.Height, maxWidth, maxHeight);
            if (fit < 1)
            {
                _contentSize = Build(entries, Math.Max(MinFontSize, fontSize * fit));
            }
            _layoutKey = key;
        }
        opacity = Math.Clamp(opacity, 0, 100);
        if (opacity != _opacity)
        {
            _opacity = opacity;
            Background = new SolidColorBrush(ToColor(new OverlayColor(style.BackgroundColor.Argb | 0xFF000000).WithOpacity(opacity / 100.0)));
        }
        for (int i = 0; i < entries.Count; i++)
        {
            _items[i].Value.Update(GetText(entries[i], entries[i].Value), GetBrush(style.GetValueColor(entries[i].Item, entries[i].Level)));
            _items[i].UpdateIndicator?.Invoke(entries[i], GetBrush(style.GetIndicatorColor(entries[i].Item, entries[i].Level)));
        }
        return _contentSize;
    }


    /// <summary>重新生成内容。</summary>
    /// <returns>面板需要的大小（逻辑像素）。</returns>
    private Size Build(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        _items.Clear();
        Children.Clear();
        Children.Add(_style.Layout switch
        {
            PerformanceOverlayLayout.List => BuildList(entries, fontSize),
            PerformanceOverlayLayout.Rows => BuildRows(entries, fontSize),
            PerformanceOverlayLayout.Tiles => BuildTiles(entries, fontSize),
            _ => BuildLine(entries, fontSize),
        });
        CornerRadius = new CornerRadius(Math.Round(fontSize * _style.CornerRadius));
        Padding = new Thickness(Math.Round(fontSize * _style.PaddingX), Math.Round(fontSize * _style.PaddingY), Math.Round(fontSize * _style.PaddingX), Math.Round(fontSize * _style.PaddingY));
        BorderBrush = _style.BorderColor is OverlayColor border ? GetBrush(border) : null;
        BorderThickness = new Thickness(_style.BorderColor is null ? 0 : _style.BorderWidth);
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return DesiredSize;
    }


    /// <summary>全部排在一行：同一硬件的数值跟在一个名称后面，不同硬件之间用竖线隔开。</summary>
    private StackPanel BuildLine(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        var root = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Math.Round(fontSize * _style.ItemSpacing * 4 / 3) };
        foreach (List<PerformanceOverlayEntry> hardware in GroupByHardware(entries))
        {
            if (root.Children.Count > 0 && _style.DividerColor is OverlayColor divider)
            {
                root.Children.Add(new Border { Width = 1, Margin = new Thickness(0, Math.Round(fontSize * 0.25), 0, Math.Round(fontSize * 0.25)), Background = GetBrush(divider) });
            }
            StackPanel values = BuildHardwareValues(hardware, fontSize);
            values.Children.Insert(0, CreateLabel(GetHardwareName(hardware[0].Item), hardware[0].Item, fontSize));
            root.Children.Add(values);
        }
        return root;
    }


    /// <summary>每个硬件一行，名称在左，数值依次排在右边。</summary>
    private Grid BuildRows(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        Grid root = CreateColumns(2, fontSize);
        foreach (List<PerformanceOverlayEntry> hardware in GroupByHardware(entries))
        {
            AddRow(root, CreateLabel(GetHardwareName(hardware[0].Item), hardware[0].Item, fontSize), BuildHardwareValues(hardware, fontSize));
        }
        return root;
    }


    /// <summary>每项一行，名称在左，图示在中间，数值靠右对齐。</summary>
    private Grid BuildList(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        bool hasIndicator = _style.Indicator is not PerformanceOverlayIndicator.None;
        Grid root = CreateColumns(hasIndicator ? 3 : 2, fontSize);
        foreach (PerformanceOverlayEntry entry in entries)
        {
            Grid label = CreateLabel(GetItemName(entry.Item), entry.Item, fontSize);
            (FrameworkElement? indicator, Action<PerformanceOverlayEntry, Brush>? update) = CreateIndicator(entry, fontSize, Math.Round(fontSize * 5), Math.Round(fontSize * 1.1));
            Grid value = CreateValue(entry, fontSize, update);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            if (hasIndicator)
            {
                // 没有上限的项目画不了进度条，空着
                AddRow(root, label, indicator, value);
            }
            else
            {
                AddRow(root, label, value);
            }
        }
        return root;
    }


    /// <summary>每项一个方块，名称在上，数值在下，再下面是图示。方块一样大。</summary>
    private Grid BuildTiles(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        double padding = Math.Round(fontSize * 0.5);
        double spacing = Math.Round(fontSize * _style.ItemSpacing);
        int columns = _style.Columns == 0 ? entries.Count : Math.Min(_style.Columns, entries.Count);
        var root = new Grid { ColumnSpacing = spacing, RowSpacing = Math.Round(fontSize * _style.LineSpacing) };
        var tiles = new List<StackPanel>();
        // 先按文字定出宽度，图示再照这个宽度画
        double width = _style.Indicator is PerformanceOverlayIndicator.None ? 0 : Math.Round(fontSize * 7);
        foreach (PerformanceOverlayEntry entry in entries)
        {
            var tile = new StackPanel { Spacing = Math.Round(fontSize * 0.1) };
            tile.Children.Add(CreateLabel(GetItemName(entry.Item), entry.Item, fontSize));
            tile.Children.Add(CreateValue(entry, fontSize, null));
            tile.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width = Math.Max(width, Math.Ceiling(tile.DesiredSize.Width));
            tiles.Add(tile);
        }
        for (int i = 0; i < entries.Count; i++)
        {
            (FrameworkElement? indicator, Action<PerformanceOverlayEntry, Brush>? update) = CreateIndicator(entries[i], fontSize, width, Math.Round(fontSize * 1.6));
            if (indicator is not null)
            {
                indicator.Margin = new Thickness(0, Math.Round(fontSize * 0.2), 0, Math.Round(fontSize * 0.1));
                tiles[i].Children.Add(indicator);
                _items[i] = (_items[i].Value, update);
            }
            if (i < columns)
            {
                root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
            if (i % columns == 0)
            {
                root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            tiles[i].Width = width;
            var border = new Border
            {
                Child = tiles[i],
                Padding = _style.TileColor is null ? new Thickness(0) : new Thickness(padding, Math.Round(padding * 0.6), padding, Math.Round(padding * 0.6)),
                // 没有底色时也没有内边距，圆角会把文字裁掉一角
                CornerRadius = new CornerRadius(_style.TileColor is null ? 0 : Math.Round(fontSize * _style.CornerRadius * 0.7)),
                Background = _style.TileColor is OverlayColor tileColor ? GetBrush(tileColor) : null,
            };
            SetColumn(border, i % columns);
            SetRow(border, i / columns);
            root.Children.Add(border);
        }
        return root;
    }


    /// <summary>同一硬件的各个数值，横着排。</summary>
    private StackPanel BuildHardwareValues(List<PerformanceOverlayEntry> entries, double fontSize)
    {
        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Math.Round(fontSize * _style.ItemSpacing) };
        bool hasLabel = false;
        foreach (PerformanceOverlayEntry entry in entries)
        {
            string label = GetLabel(entry.Item, _style.Layout);
            // 调整过顺序时，帧率、占用可能排在 1% Low、最忙核心后面，不写名称会被当成前一项的数值
            if (label != GetHardwareName(entry.Item) || (hasLabel && entry.Item is PerformanceOverlayItems.FrameRate or PerformanceOverlayItems.GpuUsage or PerformanceOverlayItems.CpuUsage))
            {
                values.Children.Add(CreateLabel(label, entry.Item, fontSize));
                hasLabel = true;
            }
            values.Children.Add(CreateValue(entry, fontSize, null));
        }
        return values;
    }


    /// <summary>相邻的、属于同一硬件的项目归在一起。</summary>
    private static List<List<PerformanceOverlayEntry>> GroupByHardware(List<PerformanceOverlayEntry> entries)
    {
        var groups = new List<List<PerformanceOverlayEntry>>();
        foreach (PerformanceOverlayEntry entry in entries)
        {
            if (groups.Count == 0 || GetHardwareName(groups[^1][0].Item) != GetHardwareName(entry.Item))
            {
                groups.Add([]);
            }
            groups[^1].Add(entry);
        }
        return groups;
    }


    private Grid CreateColumns(int count, double fontSize)
    {
        var grid = new Grid { ColumnSpacing = Math.Round(fontSize * _style.ItemSpacing), RowSpacing = Math.Round(fontSize * _style.LineSpacing) };
        for (int i = 0; i < count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        return grid;
    }


    private static void AddRow(Grid grid, params ReadOnlySpan<FrameworkElement?> cells)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] is FrameworkElement cell)
            {
                SetRow(cell, grid.RowDefinitions.Count);
                SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }


    private Grid CreateLabel(string text, PerformanceOverlayItems item, double fontSize)
    {
        var label = new OverlayText(this, fontSize * _style.LabelScale, _style.LabelWeight);
        label.Update(text, GetBrush(_style.GetLabelColor(item)));
        return label.Root;
    }


    /// <summary>数值文本，用一份看不见的最宽文本撑住宽度，免得位数变化时面板跟着抖动。</summary>
    private Grid CreateValue(PerformanceOverlayEntry entry, double fontSize, Action<PerformanceOverlayEntry, Brush>? updateIndicator)
    {
        var value = new OverlayText(this, fontSize * _style.ValueScale, _style.ValueWeight, GetText(entry, entry.Template));
        // 方块里的数值跟名称一样靠左
        value.Alignment = _style.Layout is PerformanceOverlayLayout.Tiles ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _items.Add((value, updateIndicator));
        return value.Root;
    }


    /// <summary>
    /// 生成进度条或曲线。
    /// </summary>
    /// <returns>图示和更新它的方法；样式不要图示，或这一项画不了时都为 null。</returns>
    private (FrameworkElement? Element, Action<PerformanceOverlayEntry, Brush>? Update) CreateIndicator(PerformanceOverlayEntry entry, double fontSize, double width, double height)
    {
        Brush track = GetBrush(_style.TrackColor);
        if (_style.Indicator is PerformanceOverlayIndicator.Bar && entry.Maximum is not null)
        {
            double barHeight = Math.Max(3, Math.Round(fontSize * 0.3));
            var radius = new CornerRadius(_style.CornerRadius > 0 ? barHeight / 2 : 0);
            var fill = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = radius };
            var bar = new Grid { Width = width, Height = barHeight, VerticalAlignment = VerticalAlignment.Center, Background = track, CornerRadius = radius };
            bar.Children.Add(fill);
            return (bar, (current, brush) =>
            {
                fill.Background = brush;
                fill.Width = current.Maximum is > 0 ? Math.Round(width * Math.Clamp(current.Number / current.Maximum.Value, 0, 1), 1) : 0;
            });
        }
        if (_style.Indicator is PerformanceOverlayIndicator.Graph)
        {
            var area = new Polygon { Opacity = 0.25 };
            var line = new Polyline { StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round };
            var graph = new Grid { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center, Background = track, CornerRadius = new CornerRadius(_style.CornerRadius > 0 ? 2 : 0) };
            graph.Children.Add(area);
            graph.Children.Add(line);
            return (graph, (current, brush) =>
            {
                // 最新的点贴着右边，还没攒够一分钟时左边空着
                double[] heights = PerformanceOverlayText.GetGraphHeights(_history.GetValueOrDefault(current.Item) ?? [], current.Maximum);
                var linePoints = new PointCollection();
                var areaPoints = new PointCollection();
                double step = width / (HistoryLength - 1);
                for (int i = 0; i < heights.Length; i++)
                {
                    var point = new Point(width - (heights.Length - 1 - i) * step, 1 + (height - 2) * (1 - heights[i]));
                    linePoints.Add(point);
                    areaPoints.Add(point);
                }
                if (heights.Length > 0)
                {
                    areaPoints.Add(new Point(width, height));
                    areaPoints.Add(new Point(linePoints[0].X, height));
                }
                line.Points = linePoints;
                line.Stroke = brush;
                area.Points = areaPoints;
                area.Fill = brush;
            });
        }
        return (null, null);
    }


    private Brush GetBrush(OverlayColor color)
    {
        if (!_brushes.TryGetValue(color, out Brush? brush))
        {
            _brushes[color] = brush = new SolidColorBrush(ToColor(color));
        }
        return brush;
    }


    public static Color ToColor(OverlayColor color) => Color.FromArgb((byte)(color.Argb >> 24), (byte)(color.Argb >> 16), (byte)(color.Argb >> 8), (byte)color.Argb);


    /// <summary>项目所属硬件的名称，横条和分行的样式里只在开头写一次。</summary>
    private static string GetHardwareName(PerformanceOverlayItems item) => item switch
    {
        PerformanceOverlayItems.FrameRate or PerformanceOverlayItems.FrameRateLow => "FPS",
        PerformanceOverlayItems.GpuMemory => Lang.PerformanceOverlay_VideoMemory,
        PerformanceOverlayItems.Memory => Lang.PerformanceOverlay_Memory,
        PerformanceOverlayItems.CpuUsage or PerformanceOverlayItems.CpuCoreUsage or PerformanceOverlayItems.CpuClock or PerformanceOverlayItems.CpuPower => "CPU",
        _ => "GPU",
    };


    /// <summary>数值加上后面的降频原因。不预留它的位置：平时用不到，出现和消失时重新排版。</summary>
    /// <param name="entry">项目。</param>
    /// <param name="value">数值，或该项最宽时的样子。</param>
    private static string GetText(PerformanceOverlayEntry entry, string value) => entry.Throttle switch
    {
        GpuThrottle.Power => $"{value} ({Lang.PerformanceOverlay_PowerLimited})",
        GpuThrottle.Temperature => $"{value} ({Lang.PerformanceOverlay_TemperatureLimited})",
        _ => value,
    };


    /// <summary>
    /// 数值前面的名称。同一硬件的数值排在一起时，单位已经能区分大多数项目，只有与占用同为百分比的显卡功耗、最忙核心，以及没有单位的 1% Low 要另外写明。
    /// </summary>
    private static string GetLabel(PerformanceOverlayItems item, PerformanceOverlayLayout layout)
    {
        if (layout is PerformanceOverlayLayout.List or PerformanceOverlayLayout.Tiles)
        {
            return GetItemName(item);
        }
        return item switch
        {
            PerformanceOverlayItems.FrameRateLow => GetItemName(item),
            PerformanceOverlayItems.GpuPower => Lang.PerformanceOverlay_Power,
            PerformanceOverlayItems.CpuCoreUsage => Lang.PerformanceOverlay_MaxCore,
            _ => GetHardwareName(item),
        };
    }


    /// <summary>项目的完整名称，也用于设置页。</summary>
    public static string GetItemName(PerformanceOverlayItems item) => item switch
    {
        PerformanceOverlayItems.FrameRate => Lang.PerformanceOverlay_FrameRate,
        // 各语言都直接用这个说法
        PerformanceOverlayItems.FrameRateLow => "1% Low",
        PerformanceOverlayItems.GpuUsage => Lang.PerformanceOverlay_GpuUsage,
        PerformanceOverlayItems.GpuTemperature => Lang.PerformanceOverlay_GpuTemperature,
        PerformanceOverlayItems.GpuFan => Lang.PerformanceOverlay_GpuFan,
        PerformanceOverlayItems.GpuClock => Lang.PerformanceOverlay_GpuClock,
        PerformanceOverlayItems.GpuPower => Lang.PerformanceOverlay_GpuPower,
        PerformanceOverlayItems.GpuMemory => Lang.PerformanceOverlay_VideoMemory,
        PerformanceOverlayItems.CpuUsage => Lang.PerformanceOverlay_CpuUsage,
        PerformanceOverlayItems.CpuCoreUsage => Lang.PerformanceOverlay_CpuCoreUsage,
        PerformanceOverlayItems.CpuClock => Lang.PerformanceOverlay_CpuClock,
        PerformanceOverlayItems.CpuPower => Lang.PerformanceOverlay_CpuPower,
        PerformanceOverlayItems.Memory => Lang.PerformanceOverlay_Memory,
        _ => "",
    };


    /// <summary>
    /// 一段文字，样式有描边时带描边。
    /// WinUI 的文本没有描边，用八份错开一点的同样文字垫在下面代替。
    /// </summary>
    private sealed class OverlayText
    {

        private readonly TextBlock _text;

        private readonly TextBlock[] _outline = [];

        /// <param name="panel">所在的面板，字体和描边按它的样式。</param>
        /// <param name="fontSize">文字大小。</param>
        /// <param name="weight">粗细。</param>
        /// <param name="template">最宽时的文字，用来撑住宽度。</param>
        public OverlayText(PerformanceOverlayPanel panel, double fontSize, int weight, string? template = null)
        {
            PerformanceOverlayStyle style = panel._style;
            if (template is not null)
            {
                TextBlock placeholder = Create();
                placeholder.Text = template;
                placeholder.Opacity = 0;
                Root.Children.Add(placeholder);
            }
            if (style.OutlineColor is OverlayColor outline && style.OutlineWidth > 0)
            {
                _outline = new TextBlock[8];
                for (int i = 0; i < _outline.Length; i++)
                {
                    (double sin, double cos) = Math.SinCos(i * Math.PI / 4);
                    _outline[i] = Create();
                    _outline[i].Foreground = panel.GetBrush(outline);
                    _outline[i].RenderTransform = new TranslateTransform { X = cos * style.OutlineWidth, Y = sin * style.OutlineWidth };
                    Root.Children.Add(_outline[i]);
                }
            }
            _text = Create();
            Root.Children.Add(_text);

            TextBlock Create()
            {
                var textBlock = new TextBlock
                {
                    FontSize = fontSize,
                    FontWeight = new FontWeight((ushort)weight),
                    VerticalAlignment = VerticalAlignment.Center,
                    IsTextScaleFactorEnabled = false,
                };
                if (style.FontFamily is not null)
                {
                    textBlock.FontFamily = new FontFamily(style.FontFamily);
                }
                Typography.SetNumeralAlignment(textBlock, FontNumeralAlignment.Tabular);
                return textBlock;
            }
        }


        public Grid Root { get; } = new() { VerticalAlignment = VerticalAlignment.Center };


        /// <summary>文字比预留的宽度短时靠哪边。</summary>
        public HorizontalAlignment Alignment
        {
            set
            {
                _text.HorizontalAlignment = value;
                foreach (TextBlock outline in _outline)
                {
                    outline.HorizontalAlignment = value;
                }
            }
        }


        public void Update(string text, Brush foreground)
        {
            _text.Foreground = foreground;
            if (_text.Text != text)
            {
                _text.Text = text;
                foreach (TextBlock outline in _outline)
                {
                    outline.Text = text;
                }
            }
        }

    }

}

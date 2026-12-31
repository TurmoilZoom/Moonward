using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Starward.Features.PerformanceOverlay;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Windows.System;
using Windows.UI;

namespace Starward.Features.Setting;

/// <summary>
/// 编辑性能监控面板的样式。内置样式不能改，编辑时另存为新的；点保存才写入文件。
/// 改动同时交给 <see cref="PerformanceOverlayService.EditingStyle"/>，让正在显示的面板跟着变，对话框关闭后由打开它的页面清除。
/// </summary>
public sealed partial class PerformanceOverlayStyleDialog : ContentDialog
{

    private readonly ILogger<PerformanceOverlayStyleDialog> _logger = AppConfig.GetLogger<PerformanceOverlayStyleDialog>();

    private readonly PerformanceOverlayStyle _style;

    /// <summary>正在编辑的用户样式，另存内置样式时为 null。</summary>
    private readonly string? _id;

    /// <summary>各组设置，每一项带一个判断，为 false 时与当前排列方式无关、不显示。</summary>
    private readonly List<(Grid Grid, List<(FrameworkElement Element, Func<bool>? IsAvailable)> Options)> _groups = [];

    private readonly Flyout _colorFlyout;

    /// <summary>取色器正在改的颜色，没打开时为 null。</summary>
    private Action<OverlayColor?>? _setColor;


    internal PerformanceOverlayStyleDialog(PerformanceOverlayStyleItem item)
    {
        InitializeComponent();
        _colorFlyout = (Flyout)Resources["Flyout_Color"];
        _style = item.Style.Clone();
        // 选用样式后可能又调整过，以现在看到的为准
        _style.BackgroundOpacity = Math.Clamp(AppConfig.PerformanceOverlayOpacity, 0, 100);
        if (item.IsCustom)
        {
            _id = item.Id;
        }
        else
        {
            // 保存时本来就是另存
            Button_SaveAsNew.Visibility = Visibility.Collapsed;
            _style.Name = Lang.PerformanceOverlay_StyleNewName;
        }
        TextBox_Name.MaxLength = PerformanceOverlayStyle.MaxNameLength;
        TextBox_Name.Text = _style.Name;
        InitializeOptions();
        OnOptionChanged();
    }


    /// <summary>保存后的样式，取消时为 null。</summary>
    internal PerformanceOverlayStyleItem? SavedStyle { get; private set; }


    private void InitializeOptions()
    {
        bool IsTiles() => _style.Layout is PerformanceOverlayLayout.Tiles;
        bool HasIndicator() => _style.Indicator is not PerformanceOverlayIndicator.None && CanShowIndicator();
        bool CanShowIndicator() => _style.Layout is PerformanceOverlayLayout.List or PerformanceOverlayLayout.Tiles;

        AddGroup(null);
        // 顺序与 PerformanceOverlayLayout、PerformanceOverlayIndicator 一致
        AddChoice(Lang.PerformanceOverlay_StyleArrangement, [Lang.PerformanceOverlay_LayoutLine, Lang.PerformanceOverlay_LayoutList, Lang.PerformanceOverlay_LayoutRows, Lang.PerformanceOverlay_LayoutTiles], (int)_style.Layout, x => _style.Layout = (PerformanceOverlayLayout)x);
        AddChoice(Lang.PerformanceOverlay_Indicator, [Lang.PerformanceOverlay_ColorNone, Lang.PerformanceOverlay_IndicatorBar, Lang.PerformanceOverlay_IndicatorGraph], (int)_style.Indicator, x => _style.Indicator = (PerformanceOverlayIndicator)x, CanShowIndicator);
        AddChoice(Lang.PerformanceOverlay_Columns, [Lang.PerformanceOverlay_ColumnsSingleRow, .. Enumerable.Range(1, 10).Select(x => x.ToString())], _style.Columns, x => _style.Columns = x, IsTiles);

        AddGroup(Lang.PerformanceOverlay_StyleText);
        AddFont();
        AddWeight(Lang.PerformanceOverlay_LabelWeight, _style.LabelWeight, x => _style.LabelWeight = x);
        AddWeight(Lang.PerformanceOverlay_ValueWeight, _style.ValueWeight, x => _style.ValueWeight = x);
        AddPercent(Lang.PerformanceOverlay_LabelScale, 50, 300, _style.LabelScale, x => _style.LabelScale = x);
        AddPercent(Lang.PerformanceOverlay_ValueScale, 50, 300, _style.ValueScale, x => _style.ValueScale = x);

        AddGroup(Lang.PerformanceOverlay_StyleColors);
        AddColor(Lang.PerformanceOverlay_ColorBackground, null, () => _style.BackgroundColor, x => _style.BackgroundColor = x!.Value, isAlphaEnabled: false);
        AddSlider(Lang.PerformanceOverlay_Opacity, 0, 100, 5, _style.BackgroundOpacity, x => $"{x:0}%", x => _style.BackgroundOpacity = (int)x);
        AddColor(Lang.PerformanceOverlay_ColorLabel, Lang.PerformanceOverlay_ColorFollowHardware, () => _style.LabelColor, x => _style.LabelColor = x);
        AddColor(Lang.PerformanceOverlay_ColorValue, Lang.PerformanceOverlay_ColorFollowHardware, () => _style.ValueColor, x => _style.ValueColor = x);
        AddColor("GPU", null, () => _style.GpuColor, x => _style.GpuColor = x!.Value);
        AddColor(Lang.PerformanceOverlay_VideoMemory, Lang.PerformanceOverlay_ColorSameAsGpu, () => _style.VideoMemoryColor, x => _style.VideoMemoryColor = x);
        AddColor("CPU", null, () => _style.CpuColor, x => _style.CpuColor = x!.Value);
        AddColor(Lang.PerformanceOverlay_Memory, null, () => _style.MemoryColor, x => _style.MemoryColor = x!.Value);
        AddColor(Lang.PerformanceOverlay_ColorWarning, null, () => _style.WarningColor, x => _style.WarningColor = x!.Value);
        AddColor(Lang.PerformanceOverlay_ColorCritical, null, () => _style.CriticalColor, x => _style.CriticalColor = x!.Value);
        AddColor(Lang.PerformanceOverlay_Indicator, Lang.PerformanceOverlay_ColorFollowHardware, () => _style.IndicatorColor, x => _style.IndicatorColor = x, isAvailable: HasIndicator);
        AddColor(Lang.PerformanceOverlay_ColorTrack, null, () => _style.TrackColor, x => _style.TrackColor = x!.Value, isAvailable: HasIndicator);
        AddColor(Lang.PerformanceOverlay_ColorTile, Lang.PerformanceOverlay_ColorNone, () => _style.TileColor, x => _style.TileColor = x, isAvailable: IsTiles);
        AddColor(Lang.PerformanceOverlay_ColorDivider, Lang.PerformanceOverlay_ColorNone, () => _style.DividerColor, x => _style.DividerColor = x, isAvailable: () => _style.Layout is PerformanceOverlayLayout.Line);

        AddGroup(Lang.PerformanceOverlay_StyleBorder);
        AddColor(Lang.PerformanceOverlay_ColorOutline, Lang.PerformanceOverlay_ColorNone, () => _style.OutlineColor, x => _style.OutlineColor = x);
        AddPixels(Lang.PerformanceOverlay_OutlineWidth, _style.OutlineWidth, x => _style.OutlineWidth = x, () => _style.OutlineColor is not null);
        AddColor(Lang.PerformanceOverlay_ColorBorder, Lang.PerformanceOverlay_ColorNone, () => _style.BorderColor, x => _style.BorderColor = x);
        AddPixels(Lang.PerformanceOverlay_BorderWidth, _style.BorderWidth, x => _style.BorderWidth = x, () => _style.BorderColor is not null);
        AddPercent(Lang.PerformanceOverlay_CornerRadius, 0, 400, _style.CornerRadius, x => _style.CornerRadius = x);

        AddGroup(Lang.PerformanceOverlay_StyleSpacing);
        AddPercent(Lang.PerformanceOverlay_PaddingX, 0, 400, _style.PaddingX, x => _style.PaddingX = x);
        AddPercent(Lang.PerformanceOverlay_PaddingY, 0, 400, _style.PaddingY, x => _style.PaddingY = x);
        AddPercent(Lang.PerformanceOverlay_ItemSpacing, 0, 400, _style.ItemSpacing, x => _style.ItemSpacing = x);
        AddPercent(Lang.PerformanceOverlay_LineSpacing, 0, 400, _style.LineSpacing, x => _style.LineSpacing = x, () => _style.Layout is not PerformanceOverlayLayout.Line);
    }


    /// <summary>改了任何一项后调用：更新预览，并把与当前排列方式无关的设置收起来。</summary>
    private void OnOptionChanged()
    {
        foreach ((Grid grid, var options) in _groups)
        {
            int count = 0;
            foreach ((FrameworkElement element, Func<bool>? isAvailable) in options)
            {
                bool visible = isAvailable is null || isAvailable();
                element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible)
                {
                    Grid.SetRow(element, count / 2);
                    Grid.SetColumn(element, count % 2);
                    count++;
                }
            }
        }
        PerformanceOverlayStyle style = _style.Clone();
        PerformanceOverlayItems items = AppConfig.PerformanceOverlayItems;
        // 一项都没勾选时也要看得到样式
        Preview_Style.Show(items is PerformanceOverlayItems.None ? PerformanceOverlayPresets.Standard : items, style, AppConfig.PerformanceOverlayFontSize, style.BackgroundOpacity, PerformanceOverlayOrder.Parse(AppConfig.PerformanceOverlayItemOrder));
        PerformanceOverlayService.EditingStyle = style;
    }


    #region 生成各项设置


    /// <param name="title">标题，不需要时为 null。</param>
    private void AddGroup(string? title)
    {
        var grid = new Grid { ColumnSpacing = 32, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (title is not null)
        {
            StackPanel_Options.Children.Add(new TextBlock
            {
                Text = title,
                Margin = new Thickness(0, 12, 0, 0),
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            });
        }
        StackPanel_Options.Children.Add(grid);
        _groups.Add((grid, []));
    }


    /// <summary>加一项到最后一组，名称在左、控件在右。</summary>
    /// <param name="label">名称。</param>
    /// <param name="control">可以操作的控件。</param>
    /// <param name="isAvailable">是否与当前排列方式有关，一直显示的为 null。</param>
    /// <param name="container">控件外面还有别的内容时，最外层的容器。</param>
    private void AddOption(string label, FrameworkElement control, Func<bool>? isAvailable, FrameworkElement? container = null)
    {
        AutomationProperties.SetName(control, label);
        var element = new Grid { MinHeight = 36, ColumnSpacing = 12 };
        element.ColumnDefinitions.Add(new ColumnDefinition());
        element.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(184) });
        element.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        FrameworkElement cell = container ?? control;
        Grid.SetColumn(cell, 1);
        element.Children.Add(cell);
        (Grid grid, var options) = _groups[^1];
        if (options.Count % 2 == 0)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        grid.Children.Add(element);
        options.Add((element, isAvailable));
    }


    private void AddChoice(string label, IEnumerable<string> choices, int selectedIndex, Action<int> set, Func<bool>? isAvailable = null)
    {
        var comboBox = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
        foreach (string choice in choices)
        {
            comboBox.Items.Add(choice);
        }
        comboBox.SelectedIndex = selectedIndex;
        comboBox.SelectionChanged += (_, _) =>
        {
            if (comboBox.SelectedIndex >= 0)
            {
                set(comboBox.SelectedIndex);
                OnOptionChanged();
            }
        };
        AddOption(label, comboBox, isAvailable);
    }


    private void AddWeight(string label, int weight, Action<int> set)
    {
        int[] weights = [300, 400, 600, 700];
        // 导入的样式可能写了别的粗细，显示成最接近的，不改的话保持原样
        int index = Array.IndexOf(weights, weights.MinBy(x => Math.Abs(x - weight)));
        AddChoice(label, [Lang.PerformanceOverlay_WeightLight, Lang.PerformanceOverlay_WeightRegular, Lang.PerformanceOverlay_WeightSemiBold, Lang.PerformanceOverlay_WeightBold], index, x => set(weights[x]));
    }


    private void AddFont()
    {
        List<string> fonts = [];
        try
        {
            // 按界面语言取名称，中文字体显示中文名
            fonts.AddRange(CanvasTextFormat.GetSystemFontFamilies([CultureInfo.CurrentUICulture.Name]).Distinct().Order(StringComparer.CurrentCultureIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Get system fonts");
        }
        if (_style.FontFamily is string current && !fonts.Contains(current))
        {
            // 可能写了几个备选，或者本机没有这个字体
            fonts.Insert(0, current);
        }
        fonts.Insert(0, Lang.PerformanceOverlay_FontDefault);
        int index = _style.FontFamily is null ? 0 : fonts.IndexOf(_style.FontFamily, 1);
        AddChoice(Lang.PerformanceOverlay_Font, fonts, index, x => _style.FontFamily = x == 0 ? null : fonts[x]);
    }


    private void AddSlider(string label, double minimum, double maximum, double step, double value, Func<double, string> format, Action<double> set, Func<bool>? isAvailable = null)
    {
        var slider = new Slider
        {
            Minimum = minimum,
            Maximum = maximum,
            StepFrequency = step,
            SmallChange = step,
            LargeChange = step * 4,
            Value = value,
            VerticalAlignment = VerticalAlignment.Center,
            IsThumbToolTipEnabled = false,
        };
        var text = new TextBlock { Text = format(value), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) =>
        {
            text.Text = format(e.NewValue);
            set(e.NewValue);
            OnOptionChanged();
        };
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(slider);
        grid.Children.Add(text);
        AddOption(label, slider, isAvailable, grid);
    }


    /// <summary>相对文字大小的长度，显示成百分比。</summary>
    private void AddPercent(string label, double minimum, double maximum, double value, Action<double> set, Func<bool>? isAvailable = null)
    {
        AddSlider(label, minimum, maximum, 5, Math.Round(value * 100), x => $"{x:0}%", x => set(Math.Round(x) / 100), isAvailable);
    }


    private void AddPixels(string label, double value, Action<double> set, Func<bool>? isAvailable = null)
    {
        AddSlider(label, 0.5, 4, 0.5, value, x => $"{x:0.#}", x => set(Math.Round(x, 1)), isAvailable);
    }


    /// <summary>
    /// 加一项颜色。
    /// </summary>
    /// <param name="label">名称。</param>
    /// <param name="emptyText">可以不单独设置颜色时，不设置的说法；必须有颜色的为 null。</param>
    /// <param name="get">取现在的颜色。</param>
    /// <param name="set">改颜色，<paramref name="emptyText"/> 为 null 时不会传入 null。</param>
    /// <param name="isAlphaEnabled">是否可以调透明度。</param>
    /// <param name="isAvailable">是否与当前排列方式有关。</param>
    private void AddColor(string label, string? emptyText, Func<OverlayColor?> get, Action<OverlayColor?> set, bool isAlphaEnabled = true, Func<bool>? isAvailable = null)
    {
        var swatch = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"] };
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(text, 1);
        var content = new Grid { ColumnSpacing = 8, Children = { swatch, text } };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition());
        var button = new Button { Content = content, Padding = new Thickness(6, 5, 11, 5), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        Refresh();
        button.Click += (_, _) =>
        {
            // 先断开再改取色器，免得把上一项的颜色写进这一项
            _setColor = null;
            CheckBox_NoColor.Visibility = emptyText is null ? Visibility.Collapsed : Visibility.Visible;
            CheckBox_NoColor.Content = emptyText;
            CheckBox_NoColor.IsChecked = get() is null;
            ColorPicker_Color.IsAlphaEnabled = isAlphaEnabled;
            ColorPicker_Color.Color = PerformanceOverlayPanel.ToColor(get() ?? new OverlayColor(0xFFFFFFFF));
            _setColor = color =>
            {
                set(color);
                Refresh();
                OnOptionChanged();
            };
            _colorFlyout.ShowAt(button);
        };
        AddOption(label, button, isAvailable);

        void Refresh()
        {
            OverlayColor? color = get();
            swatch.Visibility = color is null ? Visibility.Collapsed : Visibility.Visible;
            swatch.Background = color is null ? null : new SolidColorBrush(PerformanceOverlayPanel.ToColor(color.Value));
            text.Text = color?.ToString() ?? emptyText;
            AutomationProperties.SetHelpText(button, text.Text);
        }
    }


    #endregion


    private void ColorPicker_Color_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_setColor is not null)
        {
            // 选了颜色就是要单独设置
            CheckBox_NoColor.IsChecked = false;
            _setColor(ToOverlayColor(args.NewColor));
        }
    }


    private void CheckBox_NoColor_Click(object sender, RoutedEventArgs e)
    {
        _setColor?.Invoke(CheckBox_NoColor.IsChecked is true ? null : ToOverlayColor(ColorPicker_Color.Color));
    }


    private void Flyout_Color_Closed(object sender, object e)
    {
        _setColor = null;
    }


    private static OverlayColor ToOverlayColor(Color color) => new((uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B));


    private void TextBox_Name_TextChanged(object sender, TextChangedEventArgs e)
    {
        Button_Save.IsEnabled = Button_SaveAsNew.IsEnabled = !string.IsNullOrWhiteSpace(TextBox_Name.Text);
    }


    private void TextBox_Name_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter && Button_Save.IsEnabled)
        {
            e.Handled = true;
            Save(_id);
        }
    }


    private void Button_Cancel_Click(object sender, RoutedEventArgs e) => Hide();


    private void Button_SaveAsNew_Click(object sender, RoutedEventArgs e) => Save(null);


    private void Button_Save_Click(object sender, RoutedEventArgs e) => Save(_id);


    /// <summary>保存并关闭；没保存成功时不关闭，错误显示在对话框里。</summary>
    /// <param name="id">要覆盖的样式，另存为新的时为 null。</param>
    private void Save(string? id)
    {
        try
        {
            _style.Name = TextBox_Name.Text.Trim();
            SavedStyle = PerformanceOverlayStyleStore.Save(_style, id);
            Hide();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save performance overlay style");
            InfoBar_Error.Message = ex.Message;
            InfoBar_Error.IsOpen = true;
        }
    }

}

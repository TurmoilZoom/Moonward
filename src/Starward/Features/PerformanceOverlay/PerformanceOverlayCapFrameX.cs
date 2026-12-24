using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using static Starward.Features.PerformanceOverlay.PerformanceOverlayImport;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 把 CapFrameX 的叠加层设计换成面板样式，新旧两种格式都支持。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>
/// 新格式是自由摆放的画布，<c>theme</c> 只是默认值，真正显示的颜色大多写在各个数据项上；颜色写作 #RRGGBB 或 #RRGGBBAA。
/// 旧格式是一张项目表（<c>OverlayEntries</c>），由 RTSS 显示，只有名称和数值的颜色，写作 RRGGBB 或 AARRGGBB。
/// </remarks>
internal static class PerformanceOverlayCapFrameX
{

    /// <summary>宽度是高度的多少倍以上时，当成排在一行的。</summary>
    private const double LineRatio = 5;


    /// <summary>转换。</summary>
    /// <returns>不是 CapFrameX 的文件时为 null。</returns>
    /// <exception cref="PerformanceOverlayStyleException">里面没有可以用的外观设置。</exception>
    public static PerformanceOverlayStyle? Parse(JsonElement root)
    {
        if (Get(root, "theme").ValueKind is JsonValueKind.Object && Get(root, "root").ValueKind is JsonValueKind.Object)
        {
            return ParseDesign(root);
        }
        return Get(root, "OverlayEntries").ValueKind is JsonValueKind.Array ? ParseEntries(root) : null;
    }


    private static PerformanceOverlayStyle ParseDesign(JsonElement root)
    {
        JsonElement theme = Get(root, "theme");
        JsonElement editor = Get(root, "editor");
        List<(JsonElement Element, OverlayColor? Panel)> nodes = [];
        AddNodes(Get(root, "root"), null, nodes);
        OverlayColor text = GetColor(theme, "text") ?? new(0xFFFFFFFF);
        OverlayColor subtext = GetColor(theme, "subtext") ?? text;

        var style = new PerformanceOverlayStyle { Name = GetString(root, "name") ?? "", FontFamily = GetFontFamily(GetString(theme, "fontFamily")) };
        var colors = new PerformanceOverlayColorCollector();
        var tracks = new List<OverlayColor>();
        var tiles = new List<OverlayColor?>();
        int metricCount = 0;
        foreach ((JsonElement node, OverlayColor? panel) in nodes)
        {
            string? type = GetString(node, "type");
            if (type is not ("metric" or "bar" or "gauge") || GetString(node, "key") is not string key || GetHardware(key) is not PerformanceOverlayItems hardware)
            {
                continue;
            }
            if (type is "metric")
            {
                string? position = GetString(node, "labelPosition");
                metricCount++;
                if (position is "top" or "bottom")
                {
                    tiles.Add(panel);
                }
                colors.Add(hardware, position is "none" ? null : GetColor(node, "labelColor") ?? subtext, GetColor(node, "valueColor") ?? GetColor(node, "color") ?? text);
            }
            else if (key.StartsWith("role:", StringComparison.Ordinal))
            {
                // 每个核心一条的进度条，本软件没有对应的项目，数量又多，文字颜色算进去会盖过真正的数据项
                colors.Add(hardware, null, null, GetColor(node, "color"));
            }
            else
            {
                colors.Add(hardware, GetColor(node, "labelColor") ?? subtext, GetColor(node, "valueColor") ?? text, GetColor(node, "color"));
                style.Indicator = PerformanceOverlayIndicator.Bar;
                if (GetColor(node, "trackColor") is OverlayColor track)
                {
                    tracks.Add(track);
                }
            }
        }
        colors.Apply(style, subtext, text);
        if (tracks.Count > 0)
        {
            style.TrackColor = tracks[0];
        }
        ApplyBackground(style, theme, nodes);

        bool isLine = GetNumber(editor, "width") is double width && GetNumber(editor, "canvasHeight") is double height && height > 0 && width / height >= LineRatio;
        if (style.Indicator is PerformanceOverlayIndicator.None && isLine)
        {
            style.Layout = PerformanceOverlayLayout.Line;
            style.PaddingY = 0.25;
            style.DividerColor = style.LabelColor?.WithOpacity(0.4);
        }
        else if (style.Indicator is PerformanceOverlayIndicator.None && tiles.Count * 2 > metricCount)
        {
            style.Layout = PerformanceOverlayLayout.Tiles;
            style.Columns = 3;
            style.LabelScale = 0.85;
            style.ValueScale = 1.2;
            style.ValueWeight = 600;
            style.PaddingX = style.PaddingY = style.ItemSpacing = style.LineSpacing = 0.4;
            // 各项下面有单独的底色时才画方块
            style.TileColor = tiles.GroupBy(x => x).MaxBy(x => x.Count())?.Key is OverlayColor tile && tile.Argb >> 24 > 0 && (tile.Argb | 0xFF000000) != style.BackgroundColor.Argb ? tile : null;
        }
        else
        {
            style.Layout = PerformanceOverlayLayout.List;
            style.ItemSpacing = 1.2;
            style.LineSpacing = 0.2;
        }
        return style;
    }


    /// <summary>背景、边框和圆角。画布本身没有背景，由里面的一块块面板拼成。</summary>
    private static void ApplyBackground(PerformanceOverlayStyle style, JsonElement theme, List<(JsonElement Element, OverlayColor? Panel)> nodes)
    {
        OverlayColor? themeColor = GetColor(theme, "panel");
        var panels = nodes.Select(x => x.Element).Where(IsPanel)
            .Select(x => (Color: GetColor(x, "color") ?? themeColor, Border: GetNumber(x, "borderWidth") is > 0 ? GetColor(x, "borderColor") : null, BorderWidth: GetNumber(x, "borderWidth") ?? 0, Area: (GetNumber(x, "frameWidth") ?? 0) * (GetNumber(x, "frameHeight") ?? 0)))
            .Where(x => IsVisible(x.Color)).ToList();
        OverlayColor? background = IsVisible(themeColor) ? themeColor : panels.GroupBy(x => x.Color).MaxBy(x => x.Sum(y => y.Area))?.Key;
        if (background is OverlayColor color)
        {
            style.BackgroundColor = new(color.Argb | 0xFF000000);
            style.BackgroundOpacity = (int)Math.Round((color.Argb >> 24) / 255.0 * 100);
        }
        else
        {
            // 没有背景时加上描边，否则在亮的画面上看不清
            style.BackgroundOpacity = 0;
            style.OutlineColor = new(0xE0000000);
        }

        // 各块面板的边框颜色不一样时，没有哪个适合用在整个面板上
        var border = panels.Where(x => IsVisible(x.Border)).GroupBy(x => x.Border).MaxBy(x => x.Sum(y => y.Area));
        if (border is not null && border.Sum(x => x.Area) * 2 > panels.Sum(x => x.Area))
        {
            style.BorderColor = border.Key;
            style.BorderWidth = Math.Clamp(Math.Round(border.First().BorderWidth, 1), 0.5, 4);
        }
        double fontSize = GetNumber(theme, "fontSize") is double size and > 0 ? size : 14;
        style.CornerRadius = Math.Clamp(Math.Round((GetNumber(theme, "radius") ?? 0) / fontSize, 2), 0, 4);

        static bool IsVisible(OverlayColor? color) => color?.Argb >> 24 > 0;
    }


    private static PerformanceOverlayStyle ParseEntries(JsonElement root)
    {
        List<JsonElement> entries = [.. GetArray(root, "OverlayEntries").Where(x => GetEntryColor(x, "Color") is not null)];
        if (entries.Exists(IsShown))
        {
            entries.RemoveAll(x => !IsShown(x));
        }
        if (entries.Count == 0)
        {
            throw new PerformanceOverlayStyleException(null, null);
        }
        // RTSS 直接把文字画在游戏画面上，没有背景
        var style = new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            BackgroundColor = new(0xFF000000),
            BackgroundOpacity = 0,
            OutlineColor = new(0xE0000000),
            PaddingX = 0.3,
            PaddingY = 0.2,
            ItemSpacing = 1,
            LabelWeight = 600,
            ValueWeight = 600,
        };
        var colors = new PerformanceOverlayColorCollector();
        foreach (JsonElement entry in entries)
        {
            colors.Add(GetEntryHardware(entry), GetEntryColor(entry, "GroupColor"), GetEntryColor(entry, "Color"));
        }
        colors.Apply(style, new(0xFFFFFFFF), new(0xFFFFFFFF));
        return style;

        static bool IsShown(JsonElement entry) => Get(entry, "ShowOnOverlay").ValueKind is JsonValueKind.True;
    }


    /// <summary>旧格式的标识是传感器的路径，例如 /gpu-nvidia/0/load/0、/amdcpu/0/power/0、/ram/data/0。</summary>
    private static PerformanceOverlayItems GetEntryHardware(JsonElement entry)
    {
        string id = GetString(entry, "Identifier") ?? "";
        string group = GetString(entry, "GroupName") ?? "";
        return id.Contains("gpu", StringComparison.OrdinalIgnoreCase)
            ? group.Contains("vram", StringComparison.OrdinalIgnoreCase) ? PerformanceOverlayItems.GpuMemory : PerformanceOverlayItems.GpuUsage
            : id.Contains("cpu", StringComparison.OrdinalIgnoreCase) ? PerformanceOverlayItems.CpuUsage
            : id.Contains("ram", StringComparison.OrdinalIgnoreCase) && !id.Contains("frame", StringComparison.OrdinalIgnoreCase) || id.Contains("memory", StringComparison.OrdinalIgnoreCase) ? PerformanceOverlayItems.Memory
            : PerformanceOverlayItems.None;
    }


    /// <summary>新格式的数据项名称，例如 gpuLoad、vramUsed、role:cpu-loads/1。</summary>
    /// <returns>硬件；型号和驱动版本这些写在标题栏里的为 null，颜色与数值不同，不能算进去。</returns>
    private static PerformanceOverlayItems? GetHardware(string key)
    {
        if (key.Contains("Name", StringComparison.Ordinal) || key.Contains("Driver", StringComparison.Ordinal))
        {
            return null;
        }
        key = key.StartsWith("role:", StringComparison.Ordinal) ? key[5..] : key;
        return key.StartsWith("vram", StringComparison.Ordinal) ? PerformanceOverlayItems.GpuMemory
            : key.StartsWith("gpu", StringComparison.Ordinal) ? PerformanceOverlayItems.GpuUsage
            : key.StartsWith("cpu", StringComparison.Ordinal) ? PerformanceOverlayItems.CpuUsage
            : key.StartsWith("ram", StringComparison.Ordinal) ? PerformanceOverlayItems.Memory
            : PerformanceOverlayItems.None;
    }


    /// <summary>
    /// 展开布局树。
    /// </summary>
    /// <param name="node">节点。</param>
    /// <param name="panel">所在面板的颜色，没有单独写颜色时为 null。</param>
    /// <param name="nodes">结果。</param>
    private static void AddNodes(JsonElement node, OverlayColor? panel, List<(JsonElement Element, OverlayColor? Panel)> nodes)
    {
        nodes.Add((node, panel));
        panel = IsPanel(node) ? GetColor(node, "color") : panel;
        foreach (JsonElement child in GetArray(node, "children"))
        {
            AddNodes(child, panel, nodes);
        }
    }


    /// <summary>是不是画了背景的面板，没有背景的只用来排列里面的内容。</summary>
    private static bool IsPanel(JsonElement node)
    {
        return GetString(node, "type") is "panel" && Get(node, "background").ValueKind is JsonValueKind.True;
    }


    private static string? GetFontFamily(string? name)
    {
        // 与样式文件的要求一致，带路径的字体名不能用
        return name is { Length: > 0 and <= 200 } && name.IndexOfAny(['/', '\\', ':', '#']) < 0 && !name.Any(char.IsControl) ? name : null;
    }


    /// <summary>取颜色，透明度写在最后。写得不对时当作没有。</summary>
    private static OverlayColor? GetColor(JsonElement element, string name)
    {
        string? text = GetString(element, name);
        if (text?.Length == 9)
        {
            text = $"#{text[7..]}{text[1..7]}";
        }
        return OverlayColor.TryParse(text, out OverlayColor color) ? color : null;
    }


    /// <summary>取旧格式的颜色，没有 # 号，透明度写在最前。</summary>
    private static OverlayColor? GetEntryColor(JsonElement element, string name)
    {
        return OverlayColor.TryParse("#" + GetString(element, name), out OverlayColor color) ? color : null;
    }

}

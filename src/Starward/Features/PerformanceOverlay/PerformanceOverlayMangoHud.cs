using System;
using System.Collections.Generic;
using System.Globalization;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 把 MangoHud 的配置文件（MangoHud.conf）换成面板样式。
/// </summary>
/// <remarks>
/// 只取外观：排列方式、颜色、透明度、圆角和描边。显示哪些项目、位置和文字大小由用户在本软件里设置；
/// 自定义字体是文件路径，不读取。没写的项目按 MangoHud 自己的默认值。只做纯计算，单元测试直接链接本文件。
/// </remarks>
internal static class PerformanceOverlayMangoHud
{

    /// <summary>MangoHud 默认的文字大小，圆角、描边这些像素值按它换算成相对大小。</summary>
    private const double DefaultFontSize = 24;


    /// <summary>
    /// 读取配置文件的内容。
    /// </summary>
    /// <param name="text">文件内容，每行一项，写作 <c>名称=值</c> 或单独一个名称，<c>#</c> 开头的是注释。</param>
    /// <exception cref="PerformanceOverlayStyleException">里面没有任何外观设置，或者值不正确。</exception>
    public static PerformanceOverlayStyle Parse(string text)
    {
        var options = new Dictionary<string, (string Value, int Line)>(StringComparer.OrdinalIgnoreCase);
        int line = 0;
        foreach (string raw in text.Split('\n'))
        {
            line++;
            string content = raw.Split('#')[0].Trim();
            if (content.Length > 0)
            {
                // 同一项写了几次时，MangoHud 用最后一次
                string[] parts = content.Split('=', 2, StringSplitOptions.TrimEntries);
                options[parts[0]] = (parts.Length == 2 ? parts[1] : "1", line);
            }
        }

        double fontSize = GetNumber("font_size", DefaultFontSize, 1, 1000);
        // 文字大小只用来换算，只写了它的文件没有可以导入的外观
        bool found = false;
        double alpha = GetNumber("alpha", 1, 0, 1);
        bool horizontal = GetSwitch("horizontal", false);
        bool outline = GetSwitch("text_outline", true);
        var style = new PerformanceOverlayStyle
        {
            Layout = horizontal ? PerformanceOverlayLayout.Line : PerformanceOverlayLayout.Rows,
            BackgroundColor = GetColor("background_color", 0x020202),
            BackgroundOpacity = (int)Math.Round(GetNumber("background_alpha", 0.5, 0, 1) * 100),
            CornerRadius = Math.Min(4, GetNumber("round_corners", 0, 0, 1000) / fontSize),
            PaddingX = 0.5,
            PaddingY = 0.3,
            ItemSpacing = 0.8,
            ValueColor = GetColor("text_color", 0xFFFFFF).WithOpacity(alpha),
            GpuColor = GetColor("gpu_color", 0x2E9762).WithOpacity(alpha),
            VideoMemoryColor = GetColor("vram_color", 0xAD64C1).WithOpacity(alpha),
            CpuColor = GetColor("cpu_color", 0x2E97CB).WithOpacity(alpha),
            MemoryColor = GetColor("ram_color", 0xC26693).WithOpacity(alpha),
            DividerColor = horizontal ? GetColor("horizontal_separator_color", 0xAD64C1).WithOpacity(alpha) : null,
        };
        OverlayColor outlineColor = GetColor("text_outline_color", 0x000000);
        // 换算到面板默认的文字大小（13），太细时看不出来
        double outlineWidth = Math.Clamp(Math.Round(GetNumber("text_outline_thickness", 1.5, 0, 1000) / fontSize * 13, 1), 0.5, 4);
        if (outline)
        {
            style.OutlineColor = outlineColor.WithOpacity(alpha);
            style.OutlineWidth = outlineWidth;
        }
        return found ? style : throw new PerformanceOverlayStyleException(null, null);


        bool GetSwitch(string key, bool defaultValue)
        {
            if (!options.TryGetValue(key, out (string Value, int Line) option))
            {
                return defaultValue;
            }
            found = true;
            return option.Value != "0";
        }

        double GetNumber(string key, double defaultValue, double min, double max)
        {
            if (!options.TryGetValue(key, out (string Value, int Line) option))
            {
                return defaultValue;
            }
            found = true;
            return double.TryParse(option.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value >= min && value <= max
                ? value
                : throw new PerformanceOverlayStyleException(key, option.Line);
        }

        OverlayColor GetColor(string key, uint defaultRgb)
        {
            if (!options.TryGetValue(key, out (string Value, int Line) option))
            {
                return new OverlayColor(0xFF000000 | defaultRgb);
            }
            found = true;
            return option.Value.Length == 6 && OverlayColor.TryParse("#" + option.Value, out OverlayColor color)
                ? color
                : throw new PerformanceOverlayStyleException(key, option.Line);
        }
    }

}

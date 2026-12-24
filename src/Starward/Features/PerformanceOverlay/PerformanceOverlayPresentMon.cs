using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using static Starward.Features.PerformanceOverlay.PerformanceOverlayImport;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 把 Intel PresentMon 的叠加层配置（loadout）换成面板样式。只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>
/// 里面是从上到下排列的一个个小部件，每个是一条曲线或一行数值，颜色都写在部件上，写作 <c>{ r, g, b, a }</c>，a 为 0～1。
/// </remarks>
internal static class PerformanceOverlayPresentMon
{

    /// <summary>整个叠加层的背景。PresentMon 把它和字体存在另一份偏好设置里，这里用它的默认值。</summary>
    private static readonly OverlayColor OverlayBackground = new(0xDC32395B);


    /// <summary>转换。</summary>
    /// <returns>不是 PresentMon 的配置时为 null。</returns>
    /// <exception cref="PerformanceOverlayStyleException">里面没有可以用的外观设置。</exception>
    public static PerformanceOverlayStyle? Parse(JsonElement root)
    {
        if (GetString(Get(root, "signature"), "code") is not "p2c-cap-load")
        {
            return null;
        }
        var style = new PerformanceOverlayStyle { Layout = PerformanceOverlayLayout.List, CornerRadius = 0, ItemSpacing = 1, LineSpacing = 0.2, FontFamily = "Verdana" };
        var colors = new PerformanceOverlayColorCollector();
        var backgrounds = new List<OverlayColor>();
        foreach (JsonElement widget in GetArray(root, "widgets"))
        {
            // 0 为曲线，1 为数值
            bool isGraph = GetNumber(widget, "widgetType") is 0;
            OverlayColor? label = GetColor(widget, isGraph ? "textColor" : "fontColor");
            OverlayColor? value = GetColor(widget, "valueTextColor") ?? label;
            if (isGraph)
            {
                style.Indicator = PerformanceOverlayIndicator.Graph;
            }
            if (GetColor(widget, "backgroundColor") is OverlayColor background)
            {
                backgrounds.Add(background);
            }
            foreach (JsonElement metric in GetArray(widget, "metrics"))
            {
                colors.Add(GetHardware(GetNumber(Get(metric, "metric"), "metricId")), label, value, isGraph ? GetColor(metric, "lineColor") : null);
            }
        }
        if (backgrounds.Count == 0)
        {
            throw new PerformanceOverlayStyleException(null, null);
        }
        var white = new OverlayColor(0xFFFFFFFF);
        colors.Apply(style, white, white);
        OverlayColor panel = Blend(backgrounds.GroupBy(x => x).MaxBy(x => x.Count())!.Key, OverlayBackground);
        style.BackgroundColor = new(panel.Argb | 0xFF000000);
        style.BackgroundOpacity = (int)Math.Round((panel.Argb >> 24) / 255.0 * 100);
        return style;
    }


    /// <summary>按 PresentMonAPI.h 里 PM_METRIC 的编号判断硬件，编号只增不改。</summary>
    private static PerformanceOverlayItems GetHardware(double? metricId) => metricId switch
    {
        >= 26 and <= 39 or 68 or 69 or >= 71 and <= 75 => PerformanceOverlayItems.GpuUsage,
        >= 40 and <= 55 or 70 => PerformanceOverlayItems.GpuMemory,
        >= 56 and <= 61 or 94 => PerformanceOverlayItems.CpuUsage,
        _ => PerformanceOverlayItems.None,
    };


    private static OverlayColor? GetColor(JsonElement element, string name)
    {
        JsonElement color = Get(element, name);
        return GetNumber(color, "r") is double r && GetNumber(color, "g") is double g && GetNumber(color, "b") is double b
            ? FromComponents((GetNumber(color, "a") ?? 1) * 255, r, g, b)
            : null;
    }


    /// <summary>把上面一层叠到下面一层上，换成看起来一样的一个颜色。</summary>
    private static OverlayColor Blend(OverlayColor top, OverlayColor bottom)
    {
        double topAlpha = (top.Argb >> 24) / 255.0;
        double bottomAlpha = (bottom.Argb >> 24) / 255.0 * (1 - topAlpha);
        double alpha = topAlpha + bottomAlpha;
        return FromComponents(alpha * 255, Mix(16), Mix(8), Mix(0));

        double Mix(int shift) => alpha > 0 ? ((top.Argb >> shift & 0xFF) * topAlpha + (bottom.Argb >> shift & 0xFF) * bottomAlpha) / alpha : 0;
    }


    private static OverlayColor FromComponents(double a, double r, double g, double b)
    {
        return new(ToByte(a) << 24 | ToByte(r) << 16 | ToByte(g) << 8 | ToByte(b));

        static uint ToByte(double value) => (uint)Math.Round(Math.Clamp(value, 0, 255));
    }

}

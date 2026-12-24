using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 把要导入的文件换成面板样式：本软件自己的样式文件，或别的监控软件的文件。
/// 只做纯计算，单元测试直接链接本文件。
/// </summary>
/// <remarks>
/// 监控软件之间没有通用的样式格式，别的软件的文件只能取外观里对得上的部分：排列方式、字体、各处颜色、圆角和边框。
/// 显示哪些项目、位置和文字大小由用户在本软件里设置，图片和自由摆放的布局换不过来。
/// </remarks>
internal static class PerformanceOverlayImport
{

    /// <summary>文件的大小上限（字节）。CapFrameX 的设计把图片写在文件里，常有几百 KB。</summary>
    public const int MaxFileSize = 16 << 20;


    /// <summary>
    /// 按扩展名和内容判断是哪个软件的文件并转换。
    /// </summary>
    /// <param name="content">文件内容。</param>
    /// <param name="fileName">文件名，文件里没有写样式名称时用它。</param>
    /// <exception cref="PerformanceOverlayStyleException">不认识，或者内容不正确。</exception>
    public static PerformanceOverlayStyle Parse(ReadOnlyMemory<byte> content, string fileName)
    {
        if (content.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }
        string name = Path.GetFileNameWithoutExtension(fileName);
        PerformanceOverlayStyle? style = null;
        if (string.Equals(Path.GetExtension(fileName), ".conf", StringComparison.OrdinalIgnoreCase))
        {
            style = PerformanceOverlayMangoHud.Parse(Encoding.UTF8.GetString(content.Span));
        }
        else
        {
            try
            {
                using var document = JsonDocument.Parse(content, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                style = PerformanceOverlayCapFrameX.Parse(document.RootElement) ?? PerformanceOverlayPresentMon.Parse(document.RootElement);
            }
            catch (JsonException)
            {
                // 不是合法的 JSON，下面按自己的样式文件读取时会报出行号
            }
        }
        if (style is null)
        {
            return content.Length <= PerformanceOverlayStyle.MaxFileSize ? PerformanceOverlayStyle.Parse(content.Span) : throw new PerformanceOverlayStyleException(null, null);
        }

        if (string.IsNullOrWhiteSpace(style.Name))
        {
            style.Name = name;
        }
        style.Name = string.Concat(style.Name.Where(x => !char.IsControl(x))).Trim();
        style.Name = style.Name[..Math.Min(style.Name.Length, PerformanceOverlayStyle.MaxNameLength)];
        if (style.BackgroundOpacity >= 50 && IsLight(style.BackgroundColor))
        {
            // 这几项别的软件没有对应的设置，默认值是给深色背景用的
            style.WarningColor = new(0xFF9A5B00);
            style.CriticalColor = new(0xFFC42B1C);
            style.TrackColor = style.TrackColor == new PerformanceOverlayStyle().TrackColor ? new(0x20000000) : style.TrackColor;
        }
        return style;
    }


    private static bool IsLight(OverlayColor color)
    {
        uint argb = color.Argb;
        return (argb >> 16 & 0xFF) * 0.299 + (argb >> 8 & 0xFF) * 0.587 + (argb & 0xFF) * 0.114 > 150;
    }


    /// <summary>取对象里的一项。</summary>
    /// <returns>不是对象或没有这一项时，返回的 <see cref="JsonElement.ValueKind"/> 为 <see cref="JsonValueKind.Undefined"/>。</returns>
    public static JsonElement Get(JsonElement element, string name)
    {
        return element.ValueKind is JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : default;
    }


    /// <summary>取对象里的一段文本，没有时为 null。</summary>
    public static string? GetString(JsonElement element, string name)
    {
        JsonElement value = Get(element, name);
        return value.ValueKind is JsonValueKind.String ? value.GetString() : null;
    }


    /// <summary>取对象里的一个数，没有时为 null。</summary>
    public static double? GetNumber(JsonElement element, string name)
    {
        JsonElement value = Get(element, name);
        return value.ValueKind is JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null;
    }


    /// <summary>取对象里的一个数组，没有时为空。</summary>
    public static IEnumerable<JsonElement> GetArray(JsonElement element, string name)
    {
        JsonElement value = Get(element, name);
        return value.ValueKind is JsonValueKind.Array ? value.EnumerateArray() : [];
    }

}


/// <summary>别的软件给每一项单独设置颜色时，收集起来归纳成样式里的几个颜色。</summary>
internal sealed class PerformanceOverlayColorCollector
{

    private readonly List<(PerformanceOverlayItems Hardware, OverlayColor? Label, OverlayColor? Value, OverlayColor? Indicator)> _entries = [];


    /// <summary>
    /// 记下一项的颜色。
    /// </summary>
    /// <param name="hardware">所属硬件，用 GpuUsage、GpuMemory、CpuUsage、Memory 表示；帧率这类与硬件无关的为 None。</param>
    /// <param name="label">名称的颜色，没有时为 null，后两个同理。</param>
    /// <param name="value">数值的颜色。</param>
    /// <param name="indicator">进度条或曲线的颜色。</param>
    public void Add(PerformanceOverlayItems hardware, OverlayColor? label, OverlayColor? value, OverlayColor? indicator = null)
    {
        _entries.Add((hardware, label, value, indicator));
    }


    /// <summary>
    /// 把收集到的颜色写进样式。显卡和处理器用了不同颜色的那一处（数值优先，其次名称，再次进度条）决定各硬件的颜色，其余取最常用的。
    /// </summary>
    /// <param name="style">样式。</param>
    /// <param name="defaultLabel">没有收集到名称的颜色时用的颜色。</param>
    /// <param name="defaultValue">没有收集到数值的颜色时用的颜色。</param>
    public void Apply(PerformanceOverlayStyle style, OverlayColor defaultLabel, OverlayColor defaultValue)
    {
        if (_entries.Exists(x => x.Hardware is not PerformanceOverlayItems.None))
        {
            // 帧率这些本软件不显示的项目，常用特别醒目的颜色
            _entries.RemoveAll(x => x.Hardware is PerformanceOverlayItems.None);
        }
        bool valuesDiffer = IsDifferent(x => x.Value);
        bool labelsDiffer = !valuesDiffer && IsDifferent(x => x.Label);
        style.ValueColor = valuesDiffer ? null : Find(x => x.Value) ?? defaultValue;
        style.LabelColor = labelsDiffer ? null : Find(x => x.Label) ?? defaultLabel;

        Func<(PerformanceOverlayItems Hardware, OverlayColor? Label, OverlayColor? Value, OverlayColor? Indicator), OverlayColor?> source = valuesDiffer ? x => x.Value : labelsDiffer ? x => x.Label : x => x.Indicator;
        style.GpuColor = Find(source, PerformanceOverlayItems.GpuUsage) ?? Find(source) ?? defaultValue;
        style.CpuColor = Find(source, PerformanceOverlayItems.CpuUsage) ?? style.GpuColor;
        style.MemoryColor = Find(source, PerformanceOverlayItems.Memory) ?? style.CpuColor;
        style.VideoMemoryColor = Find(source, PerformanceOverlayItems.GpuMemory) is OverlayColor color && color != style.GpuColor ? color : null;
        if ((valuesDiffer || labelsDiffer) && Find(x => x.Indicator, PerformanceOverlayItems.GpuUsage) is OverlayColor indicator && indicator == Find(x => x.Indicator, PerformanceOverlayItems.CpuUsage))
        {
            style.IndicatorColor = indicator;
        }

        bool IsDifferent(Func<(PerformanceOverlayItems Hardware, OverlayColor? Label, OverlayColor? Value, OverlayColor? Indicator), OverlayColor?> selector)
        {
            return Find(selector, PerformanceOverlayItems.GpuUsage) is OverlayColor gpu && Find(selector, PerformanceOverlayItems.CpuUsage) is OverlayColor cpu && gpu != cpu;
        }

        // 用得最多的颜色，一样多时取先出现的
        OverlayColor? Find(Func<(PerformanceOverlayItems Hardware, OverlayColor? Label, OverlayColor? Value, OverlayColor? Indicator), OverlayColor?> selector, PerformanceOverlayItems? hardware = null)
        {
            return _entries.Where(x => hardware is null || x.Hardware == hardware).Select(selector).OfType<OverlayColor>().GroupBy(x => x).MaxBy(x => x.Count())?.Key;
        }
    }

}

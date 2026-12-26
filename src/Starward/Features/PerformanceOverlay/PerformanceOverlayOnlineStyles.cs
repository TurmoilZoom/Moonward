using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Features.PerformanceOverlay;

/// <summary>在线列表里的一个样式。</summary>
/// <param name="Id">标识，存进设置。与内置样式相同时替换它的内容。</param>
/// <param name="Style">样式内容。</param>
/// <param name="Names">各界面语言的名称，可能不全。</param>
internal sealed record PerformanceOverlayOnlineStyle(string Id, PerformanceOverlayStyle Style, IReadOnlyDictionary<string, string> Names)
{

    /// <summary>取指定语言的名称；没有时用同一种语言在其他地区的，再没有就用样式里的名称。</summary>
    /// <param name="culture">界面语言，如 zh-CN。</param>
    public string GetName(string culture)
    {
        if (Names.TryGetValue(culture, out string? name))
        {
            return name;
        }
        string language = culture.Split('-')[0];
        return Names.FirstOrDefault(x => string.Equals(x.Key.Split('-')[0], language, StringComparison.OrdinalIgnoreCase)).Value ?? Style.Name;
    }

}


/// <summary>
/// 在线样式列表（Moonward-Assets 的 <c>app/performance-overlay/styles.json</c>），不更新软件也能增加样式。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class PerformanceOverlayOnlineStyles
{

    /// <summary>文件的大小上限（字节）。</summary>
    public const int MaxFileSize = 1 << 20;

    /// <summary>最多用多少个，免得列表出错时卡住界面。</summary>
    private const int MaxCount = 200;


    /// <summary>
    /// 读取列表。读不懂的样式跳过，不影响其他的：新增的内容可能要更新软件才支持。
    /// </summary>
    /// <param name="utf8Json">文件内容。</param>
    /// <param name="skipped">跳过了哪些，写日志用。</param>
    /// <exception cref="JsonException">整个文件都不对，例如下载到的是网页。</exception>
    public static List<PerformanceOverlayOnlineStyle> Parse(ReadOnlySpan<byte> utf8Json, out List<string> skipped)
    {
        List<PerformanceOverlayOnlineStyleItem> items = JsonSerializer.Deserialize(utf8Json, PerformanceOverlayOnlineStylesJsonContext.Default.PerformanceOverlayOnlineStyleList)?.Styles
            ?? throw new JsonException("No styles.");
        List<PerformanceOverlayOnlineStyle> styles = [];
        skipped = [];
        foreach (PerformanceOverlayOnlineStyleItem item in items.Take(MaxCount))
        {
            if (!IsValidId(item?.Id) || styles.Exists(x => string.Equals(x.Id, item!.Id, StringComparison.OrdinalIgnoreCase)) || item!.Style.ValueKind is not JsonValueKind.Object)
            {
                skipped.Add(item?.Id ?? "");
                continue;
            }
            try
            {
                PerformanceOverlayStyle style = PerformanceOverlayStyle.Parse(Encoding.UTF8.GetBytes(item.Style.GetRawText()));
                var names = (item.Names ?? []).Where(x => PerformanceOverlayStyle.IsValidName(x.Value)).ToDictionary(x => x.Key, x => x.Value.Trim(), StringComparer.OrdinalIgnoreCase);
                styles.Add(new PerformanceOverlayOnlineStyle(item.Id, style, names));
            }
            catch (PerformanceOverlayStyleException ex)
            {
                skipped.Add($"{item.Id} ({(ex.IsNewerVersion ? "newer version" : ex.Property)})");
            }
        }
        return styles;
    }


    /// <summary>只能用字母、数字和 - _，不会与用户样式的标识（带冒号）混淆。</summary>
    private static bool IsValidId(string? id) => id is { Length: > 0 and <= 40 } && id.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_');

}


/// <summary>在线样式列表文件。</summary>
internal sealed class PerformanceOverlayOnlineStyleList
{
    public List<PerformanceOverlayOnlineStyleItem>? Styles { get; set; }
}


internal sealed class PerformanceOverlayOnlineStyleItem
{
    public string Id { get; set; } = "";

    public Dictionary<string, string>? Names { get; set; }

    /// <summary>内容与样式文件相同，逐个用 <see cref="PerformanceOverlayStyle.Parse"/> 读取和检查。</summary>
    public JsonElement Style { get; set; }
}


[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(PerformanceOverlayOnlineStyleList))]
internal partial class PerformanceOverlayOnlineStylesJsonContext : JsonSerializerContext;

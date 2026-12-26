using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Features.PerformanceOverlay;

/// <summary>面板的排列方式，名称写进样式文件，不要改名。顺序与编辑样式的选项一致。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PerformanceOverlayLayout>))]
public enum PerformanceOverlayLayout
{
    /// <summary>全部排在一行，同一硬件的数值跟在一个名称后面。</summary>
    Line,
    /// <summary>每项一行，名称在左，数值在右。</summary>
    List,
    /// <summary>每个硬件一行。</summary>
    Rows,
    /// <summary>每项一个方块，名称在上，数值在下。</summary>
    Tiles,
}


/// <summary>数值旁边的图示，只用于 <see cref="PerformanceOverlayLayout.List"/> 和 <see cref="PerformanceOverlayLayout.Tiles"/>。顺序与编辑样式的选项一致。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<PerformanceOverlayIndicator>))]
public enum PerformanceOverlayIndicator
{
    None,
    /// <summary>进度条，没有上限的项目（频率、CPU 功耗）不画。</summary>
    Bar,
    /// <summary>最近一分钟的曲线。</summary>
    Graph,
}


/// <summary>写成小写开头的名称；读取时不分大小写，不接受数字。</summary>
internal sealed class CamelCaseEnumConverter<T>() : JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) where T : struct, Enum;


/// <summary>样式文件里的颜色，写作 <c>#RRGGBB</c> 或 <c>#AARRGGBB</c>。</summary>
/// <param name="Argb">透明度在最高字节。</param>
[JsonConverter(typeof(OverlayColorJsonConverter))]
public readonly record struct OverlayColor(uint Argb)
{

    /// <summary>解析颜色文本。</summary>
    /// <returns>格式不对时为 false。</returns>
    public static bool TryParse(string? text, out OverlayColor color)
    {
        color = default;
        if (text is null || text.Length is not (7 or 9) || text[0] != '#' || !uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
        {
            return false;
        }
        color = new OverlayColor(text.Length == 7 ? 0xFF000000 | value : value);
        return true;
    }


    /// <summary>同一颜色，换一个透明度。</summary>
    /// <param name="factor">0～1，乘在原来的透明度上。</param>
    public OverlayColor WithOpacity(double factor) => new((uint)Math.Round((Argb >> 24) * factor) << 24 | (Argb & 0xFFFFFF));


    public override string ToString() => Argb >> 24 == 0xFF ? $"#{Argb & 0xFFFFFF:X6}" : $"#{Argb:X8}";

}


internal sealed class OverlayColorJsonConverter : JsonConverter<OverlayColor>
{
    public override OverlayColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // 出错的位置由序列化器补上
        return reader.TokenType is JsonTokenType.String && OverlayColor.TryParse(reader.GetString(), out OverlayColor color) ? color : throw new JsonException();
    }

    public override void Write(Utf8JsonWriter writer, OverlayColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}


/// <summary>
/// 面板的外观，内置样式和导入的样式文件都是它。只含颜色、字体、间距这些值，不能带图片、网址或脚本，导入别人的文件没有风险。
/// </summary>
/// <remarks>
/// 长度都以文字大小为 1，跟着「文字大小」设置一起缩放。
/// 属性的默认值就是样式文件里没写时的值，说明见 docs/PerformanceOverlayStyle.md，改动时一起改。只做纯计算，单元测试直接链接本文件。
/// </remarks>
public sealed class PerformanceOverlayStyle
{

    /// <summary>目前支持的格式版本。以后加了旧版本读不懂的内容才增加。</summary>
    public const int CurrentVersion = 1;

    /// <summary>样式文件的大小上限（字节）。</summary>
    public const int MaxFileSize = 64 << 10;

    public const int MaxNameLength = 60;

    /// <summary>中文原样写出，不转成 \uXXXX。</summary>
    private static readonly PerformanceOverlayStyleJsonContext JsonContext = new(new JsonSerializerOptions(PerformanceOverlayStyleJsonContext.Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });


    public int Version { get; set; } = CurrentVersion;

    /// <summary>名称。内置样式的名称跟随界面语言，不看这一项。</summary>
    public string Name { get; set; } = "";

    public string? Author { get; set; }


    public PerformanceOverlayLayout Layout { get; set; }

    /// <summary>方块排成几列，0 为全部排在一行。</summary>
    public int Columns { get; set; }

    public PerformanceOverlayIndicator Indicator { get; set; }


    /// <summary>字体名，可以用逗号写几个备选；不写时用系统界面字体。</summary>
    public string? FontFamily { get; set; }

    /// <summary>名称的粗细，400 为常规，700 为粗体。</summary>
    public int LabelWeight { get; set; } = 400;

    public int ValueWeight { get; set; } = 400;

    /// <summary>名称的字号倍数。</summary>
    public double LabelScale { get; set; } = 1;

    public double ValueScale { get; set; } = 1;


    /// <summary>背景颜色，透明度用 <see cref="BackgroundOpacity"/>。</summary>
    public OverlayColor BackgroundColor { get; set; } = new(0xFF202020);

    /// <summary>选用这个样式时，「背景不透明度」设置改成多少（%）。</summary>
    public int BackgroundOpacity { get; set; } = 80;

    /// <summary>边框，不写时没有。</summary>
    public OverlayColor? BorderColor { get; set; }

    /// <summary>边框粗细（像素）。</summary>
    public double BorderWidth { get; set; } = 1;

    public double CornerRadius { get; set; } = 0.5;

    public double PaddingX { get; set; } = 0.8;

    public double PaddingY { get; set; } = 0.5;

    /// <summary>左右相邻两项的间距。</summary>
    public double ItemSpacing { get; set; } = 0.6;

    /// <summary>上下相邻两行的间距。</summary>
    public double LineSpacing { get; set; } = 0.1;

    /// <summary>每个方块的底色。</summary>
    public OverlayColor? TileColor { get; set; }

    /// <summary>一行里不同硬件之间的竖线，不写时没有。</summary>
    public OverlayColor? DividerColor { get; set; }

    /// <summary>文字描边，不写时没有。没有背景的样式靠它在亮色画面上看清文字。</summary>
    public OverlayColor? OutlineColor { get; set; }

    /// <summary>描边粗细（像素）。</summary>
    public double OutlineWidth { get; set; } = 1;


    /// <summary>名称的颜色，不写时用所属硬件的颜色。</summary>
    public OverlayColor? LabelColor { get; set; }

    /// <summary>数值的颜色，不写时用所属硬件的颜色。</summary>
    public OverlayColor? ValueColor { get; set; }

    /// <summary>进度条和曲线的颜色，不写时用所属硬件的颜色。</summary>
    public OverlayColor? IndicatorColor { get; set; }

    /// <summary>进度条没填满的部分和曲线的底色。</summary>
    public OverlayColor TrackColor { get; set; } = new(0x30FFFFFF);

    public OverlayColor GpuColor { get; set; } = new(0xFFFFFFFF);

    /// <summary>显存的颜色，不写时与显卡相同。</summary>
    public OverlayColor? VideoMemoryColor { get; set; }

    public OverlayColor CpuColor { get; set; } = new(0xFFFFFFFF);

    public OverlayColor MemoryColor { get; set; } = new(0xFFFFFFFF);

    /// <summary>数值偏高时的颜色。</summary>
    public OverlayColor WarningColor { get; set; } = new(0xFFFFD04A);

    /// <summary>数值到上限附近时的颜色。</summary>
    public OverlayColor CriticalColor { get; set; } = new(0xFFFF7B72);


    /// <summary>名称的颜色。</summary>
    public OverlayColor GetLabelColor(PerformanceOverlayItems item) => LabelColor ?? GetHardwareColor(item);


    /// <summary>数值的颜色。</summary>
    internal OverlayColor GetValueColor(PerformanceOverlayItems item, PerformanceOverlayLevel level) => GetLevelColor(level) ?? ValueColor ?? GetHardwareColor(item);


    /// <summary>进度条和曲线的颜色。</summary>
    internal OverlayColor GetIndicatorColor(PerformanceOverlayItems item, PerformanceOverlayLevel level) => GetLevelColor(level) ?? IndicatorColor ?? GetHardwareColor(item);


    private OverlayColor? GetLevelColor(PerformanceOverlayLevel level) => level switch
    {
        PerformanceOverlayLevel.Critical => CriticalColor,
        PerformanceOverlayLevel.Warning => WarningColor,
        _ => null,
    };


    private OverlayColor GetHardwareColor(PerformanceOverlayItems item) => item switch
    {
        PerformanceOverlayItems.GpuMemory => VideoMemoryColor ?? GpuColor,
        PerformanceOverlayItems.Memory => MemoryColor,
        PerformanceOverlayItems.CpuUsage or PerformanceOverlayItems.CpuCoreUsage or PerformanceOverlayItems.CpuClock or PerformanceOverlayItems.CpuPower => CpuColor,
        _ => GpuColor,
    };


    /// <summary>
    /// 读取样式文件的内容。
    /// </summary>
    /// <param name="utf8Json">文件内容，允许带 BOM、注释和末尾多余的逗号。</param>
    /// <returns>各项都在允许范围内的样式。</returns>
    /// <exception cref="PerformanceOverlayStyleException">内容不正确，附带出错的位置。</exception>
    public static PerformanceOverlayStyle Parse(ReadOnlySpan<byte> utf8Json)
    {
        ReadOnlySpan<byte> bom = Encoding.UTF8.Preamble;
        if (utf8Json.StartsWith(bom))
        {
            utf8Json = utf8Json[bom.Length..];
        }
        PerformanceOverlayStyle? style;
        try
        {
            style = JsonSerializer.Deserialize(utf8Json, JsonContext.PerformanceOverlayStyle);
        }
        catch (JsonException ex)
        {
            if (IsForNewerVersion(utf8Json))
            {
                throw new PerformanceOverlayStyleException(null, null, ex) { IsNewerVersion = true };
            }
            // 路径形如 $.labelColor，整体不是合法的 JSON 时只有行号
            string? property = ex.Path?.TrimStart('$', '.');
            throw new PerformanceOverlayStyleException(string.IsNullOrEmpty(property) ? null : property, ex.LineNumber + 1, ex);
        }
        if (style is null)
        {
            throw new PerformanceOverlayStyleException(null, 1);
        }
        style.Validate();
        return style;
    }


    /// <summary>读不懂的文件是不是给更新的版本用的：那样的文件多半带有现在不认识的项目，要提示更新软件，而不是说它写错了。</summary>
    private static bool IsForNewerVersion(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            return document.RootElement.ValueKind is JsonValueKind.Object
                && document.RootElement.TryGetProperty("version", out JsonElement version)
                && version.ValueKind is JsonValueKind.Number
                && version.TryGetInt32(out int number)
                && number > CurrentVersion;
        }
        catch (JsonException)
        {
            return false;
        }
    }


    /// <summary>复制一份，改动互不影响。</summary>
    public PerformanceOverlayStyle Clone() => (PerformanceOverlayStyle)MemberwiseClone();


    /// <summary>写成样式文件，每一项都写出来，方便照着改。</summary>
    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, JsonContext.PerformanceOverlayStyle);


    /// <summary>可以用作名称：不是空的、不太长、没有换行这类字符。</summary>
    public static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= MaxNameLength && !name.Any(char.IsControl);


    /// <summary>检查各项的取值，超出范围会让面板撑满屏幕或完全看不见。</summary>
    private void Validate()
    {
        if (Version > CurrentVersion)
        {
            throw new PerformanceOverlayStyleException(null, null) { IsNewerVersion = true };
        }
        Name = Name?.Trim() ?? "";
        Author = string.IsNullOrWhiteSpace(Author) ? null : Author.Trim();
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? null : FontFamily.Trim();
        Check(Version == CurrentVersion, nameof(Version));
        Check(IsValidName(Name), nameof(Name));
        Check(Author is null || Author.Length <= MaxNameLength && !Author.Any(char.IsControl), nameof(Author));
        // 字体名里带路径时，系统会去读那个文件，网络路径还会连到别人的电脑
        Check(FontFamily is null || FontFamily.Length <= 200 && FontFamily.IndexOfAny(['/', '\\', ':', '#']) < 0 && !FontFamily.Any(char.IsControl), nameof(FontFamily));
        Check(Enum.IsDefined(Layout), nameof(Layout));
        Check(Enum.IsDefined(Indicator), nameof(Indicator));
        Check(Columns is >= 0 and <= 10, nameof(Columns));
        Check(LabelWeight is >= 100 and <= 900, nameof(LabelWeight));
        Check(ValueWeight is >= 100 and <= 900, nameof(ValueWeight));
        Check(LabelScale is >= 0.5 and <= 3, nameof(LabelScale));
        Check(ValueScale is >= 0.5 and <= 3, nameof(ValueScale));
        Check(BackgroundOpacity is >= 0 and <= 100, nameof(BackgroundOpacity));
        Check(BorderWidth is >= 0 and <= 4, nameof(BorderWidth));
        Check(OutlineWidth is >= 0 and <= 4, nameof(OutlineWidth));
        Check(CornerRadius is >= 0 and <= 4, nameof(CornerRadius));
        Check(PaddingX is >= 0 and <= 4, nameof(PaddingX));
        Check(PaddingY is >= 0 and <= 4, nameof(PaddingY));
        Check(ItemSpacing is >= 0 and <= 4, nameof(ItemSpacing));
        Check(LineSpacing is >= 0 and <= 4, nameof(LineSpacing));

        static void Check(bool valid, string property)
        {
            if (!valid)
            {
                throw new PerformanceOverlayStyleException(JsonNamingPolicy.CamelCase.ConvertName(property), null);
            }
        }
    }

}


/// <summary>样式文件的内容不正确。</summary>
/// <param name="property">有问题的那一项，整个文件都读不懂时为 null。</param>
/// <param name="line">出错的行，从 1 开始；只是数值超出范围时为 null。</param>
/// <param name="innerException">原始异常。</param>
internal sealed class PerformanceOverlayStyleException(string? property, long? line, Exception? innerException = null)
    : Exception($"Invalid performance overlay style, property: {property}, line: {line}.", innerException)
{

    public string? Property { get; } = property;

    public long? Line { get; } = line;

    /// <summary>文件是给更新的版本用的。</summary>
    public bool IsNewerVersion { get; init; }

}


// 不认识的项目要报错：多半是拼错了，悄悄忽略的话看不出为什么没有效果
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    WriteIndented = true)]
[JsonSerializable(typeof(PerformanceOverlayStyle))]
internal partial class PerformanceOverlayStyleJsonContext : JsonSerializerContext;

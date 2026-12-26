using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Starward.Features.ComputerInfo;

/// <summary>
/// 把系统返回的硬件原始文本整理成便于阅读的写法。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static partial class ComputerInfoText
{

    private const double GB = 1L << 30;


    /// <summary>主板厂商没有填写 BIOS 字段时留下的占位文字。</summary>
    private static readonly string[] PlaceholderTexts =
    [
        "To Be Filled By O.E.M.",
        "System Product Name",
        "System manufacturer",
        "Default string",
        "Not Applicable",
        "Not Specified",
        "Undefined",
        "Unknown",
        "INVALID",
        "O.E.M.",
        "OEM",
        "None",
        "N/A",
    ];


    /// <summary>
    /// 去掉处理器名称里的商标符号、多余空格和末尾的标称频率（频率另外显示）。
    /// </summary>
    /// <param name="name">注册表里的处理器名称，如 <c>Intel(R) Core(TM) i7-9750H CPU @ 2.60GHz</c></param>
    /// <returns>例如 <c>Intel Core i7-9750H</c>；没有名称时为空字符串</returns>
    public static string CleanProcessorName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }
        return RemoveTrademarks(NominalFrequencyRegex().Replace(name, ""));
    }


    /// <summary>
    /// 去掉名称里的商标符号和多余空格。
    /// </summary>
    /// <param name="name">如 <c>Intel(R) UHD Graphics</c></param>
    /// <returns>例如 <c>Intel UHD Graphics</c></returns>
    public static string RemoveTrademarks(string name)
    {
        return WhitespaceRegex().Replace(TrademarkRegex().Replace(name, " "), " ").Trim();
    }


    /// <summary>
    /// 格式化处理器基准频率。系统记录的值常有零头（2.8 GHz 会记成 2803 MHz），取整到最接近的 0.05 GHz。
    /// </summary>
    /// <param name="mhz">频率（MHz）</param>
    /// <returns>例如 <c>3.7 GHz</c>；频率无效时为空字符串</returns>
    public static string FormatFrequency(int mhz)
    {
        if (mhz <= 0)
        {
            return "";
        }
        double ghz = Math.Round(mhz / 50.0, MidpointRounding.AwayFromZero) * 0.05;
        return string.Create(CultureInfo.InvariantCulture, $"{ghz:0.##} GHz");
    }


    /// <summary>
    /// 从 Windows 保存的图形设置里读出「窗口化游戏优化」是否开启。
    /// </summary>
    /// <param name="settings">注册表里的全局图形设置，如 <c>VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;</c></param>
    /// <returns>从没设置过时为 null，此时由 Windows 决定，不同电脑的默认值可能不同，不能当成关闭</returns>
    public static bool? GetWindowedGameOptimization(string? settings)
    {
        foreach (string item in (settings ?? "").Split(';'))
        {
            string[] pair = item.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && pair[0].Equals("SwapEffectUpgradeEnable", StringComparison.OrdinalIgnoreCase))
            {
                // 系统设置里 1 和 2 都显示为开启，0 和空值显示为关闭；其他值含义不明，按没有设置处理
                return pair[1] switch
                {
                    "1" or "2" => true,
                    "0" or "" => false,
                    _ => null,
                };
            }
        }
        return null;
    }


    /// <summary>
    /// 把 Windows 驱动版本转成显卡厂商常用的写法：NVIDIA 的 32.0.15.9186 显示为 591.86，其他厂商原样返回。
    /// </summary>
    /// <param name="gpuName">显卡名称，用来判断厂商</param>
    /// <param name="driverVersion">Windows 驱动版本</param>
    /// <returns>便于用户对照的版本号；无法识别时返回原值</returns>
    public static string FormatDriverVersion(string? gpuName, string? driverVersion)
    {
        if (string.IsNullOrWhiteSpace(driverVersion))
        {
            return "";
        }
        if (gpuName?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) is true)
        {
            string[] parts = driverVersion.Split('.');
            if (parts.Length == 4 && parts[2].Length > 0 && parts[2].All(char.IsAsciiDigit) && int.TryParse(parts[3], out int build) && build is >= 0 and < 10000)
            {
                // NVIDIA 官网版本号 = 第三段末位 + 第四段（补足 4 位），例如 15.9186 → 59186 → 591.86
                string digits = parts[2][^1..] + build.ToString("D4");
                return $"{digits[..3]}.{digits[3..]}";
            }
        }
        return driverVersion;
    }


    /// <summary>
    /// 格式化显存大小。系统报告的专用显存会扣掉驱动保留的部分（16 GB 显卡约为 15.7 GB），取整后与标称容量一致。
    /// </summary>
    /// <param name="bytes">专用显存字节数</param>
    /// <returns>例如 <c>16 GB</c>；不足 1 GB（核显划走的少量内存）时为空字符串</returns>
    public static string FormatVideoMemory(ulong bytes)
    {
        double gb = bytes / GB;
        return gb < 0.9 ? "" : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(gb):0} GB");
    }


    /// <summary>
    /// 格式化磁盘容量，按 1024 进制，与资源管理器一致。
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <returns>例如 <c>954 GB</c>、<c>3.64 TB</c></returns>
    public static string FormatDiskSize(long bytes)
    {
        double gb = bytes / GB;
        return gb >= 1024
            ? string.Create(CultureInfo.InvariantCulture, $"{gb / 1024:0.##} TB")
            : string.Create(CultureInfo.InvariantCulture, $"{gb:0.#} GB");
    }


    /// <summary>
    /// 找出比当前更高的刷新率。
    /// </summary>
    /// <param name="current">当前刷新率（Hz）</param>
    /// <param name="supported">当前分辨率下能选的各个刷新率（Hz）</param>
    /// <returns>能选的最高刷新率；当前已经是最高时为 null</returns>
    public static int? GetHigherRefreshRate(double current, IEnumerable<int> supported)
    {
        // 143.86 Hz 这样的模式，系统列出时取整为 143 或 144，相差不到 1 是同一个
        int max = supported.DefaultIfEmpty(0).Max();
        return max - current > 1 ? max : null;
    }


    /// <summary>
    /// 判断显示器的 HDR 状态。
    /// </summary>
    /// <param name="flags"><c>DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2</c> 的标志位</param>
    /// <param name="activeColorMode">正在使用的颜色模式：0 为 SDR，1 为广色域，2 为 HDR</param>
    /// <returns>已开启为 true，支持但没有开启为 false，不支持为 null</returns>
    public static bool? GetHdrState(uint flags, int activeColorMode)
    {
        const uint HighDynamicRangeSupported = 0x10;
        const int ColorModeHdr = 2;
        if (activeColorMode == ColorModeHdr)
        {
            return true;
        }
        return (flags & HighDynamicRangeSupported) != 0 ? false : null;
    }


    /// <summary>
    /// 把 BIOS 日期（固定为 月/日/年）改为 <c>yyyy-MM-dd</c>，避免月日次序产生歧义。
    /// </summary>
    /// <param name="date">注册表里的日期，如 <c>04/02/2024</c></param>
    /// <returns>例如 <c>2024-04-02</c>；格式不符时返回原值</returns>
    public static string FormatBiosDate(string? date)
    {
        if (DateTime.TryParseExact(date?.Trim(), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime value))
        {
            return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return date?.Trim() ?? "";
    }


    /// <summary>
    /// 过滤 BIOS 里没有填写的字段。
    /// </summary>
    /// <param name="text">BIOS 字段原文</param>
    /// <returns>去掉首尾空格后的文字；为空或是占位文字时为 null</returns>
    public static string? NormalizeBiosText(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || PlaceholderTexts.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }
        return text;
    }


    /// <summary>
    /// 描述整机型号。各参数是 BIOS 字段原文。
    /// </summary>
    /// <param name="manufacturer">整机厂商</param>
    /// <param name="product">整机产品名</param>
    /// <param name="family">产品系列</param>
    /// <param name="boardProduct">主板型号</param>
    /// <param name="isMobile">是否为笔记本或平板</param>
    /// <returns>没有整机型号的组装机返回 null：产品名没有填写，或主板厂商直接填了主板型号</returns>
    public static ComputerInfoItem? DescribeDeviceModel(string? manufacturer, string? product, string? family, string? boardProduct, bool isMobile)
    {
        product = NormalizeBiosText(product);
        family = NormalizeBiosText(family);
        // 部分笔记本（如 Surface）的整机型号与主板型号本来就相同，不能据此当成组装机
        if (product is null || (!isMobile && string.Equals(product, NormalizeBiosText(boardProduct), StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        if (string.Equals(family, product, StringComparison.OrdinalIgnoreCase))
        {
            family = null;
        }
        // 联想的产品名是机型代码（如 82WM），市场名称在系列里
        if (family is not null && string.Equals(manufacturer?.Trim(), "LENOVO", StringComparison.OrdinalIgnoreCase))
        {
            (product, family) = (family, product);
        }
        return new ComputerInfoItem { Name = product, Detail = Join(NormalizeBiosText(manufacturer), family) };
    }


    /// <summary>
    /// 用「·」连接各段说明，跳过空的部分。
    /// </summary>
    /// <param name="parts">各段文字</param>
    /// <returns>连接后的文字；全部为空时为空字符串</returns>
    public static string Join(params string?[] parts)
    {
        return string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
    }


    /// <summary>
    /// 把各类别的硬件拼成便于粘贴的纯文本，每项硬件一行。
    /// </summary>
    /// <param name="categories">类别名称与该类别下的各项硬件，按显示顺序排列；没有内容的类别跳过</param>
    /// <returns>例如 <c>处理器: Intel Core i5-12600KF · 10 核 16 线程 · 3.7 GHz</c>；全部没有内容时为空字符串</returns>
    public static string FormatPlainText(params (string Header, IReadOnlyCollection<ComputerInfoItem>? Items)[] categories)
    {
        // 同类有多项时每行都带类别名称，不用缩进分组：聊天软件和 Markdown 会去掉行首空格
        return string.Join(Environment.NewLine, categories.SelectMany(x => (x.Items ?? []).Select(item => $"{x.Header}: {Join(item.Name, item.Detail)}")));
    }


    [GeneratedRegex(@"\((R|TM|C)\)|[®™©]", RegexOptions.IgnoreCase)]
    private static partial Regex TrademarkRegex();


    [GeneratedRegex(@"(\s+CPU)?\s*@\s*[\d.]+\s*[GM]Hz\s*$|\s+CPU\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex NominalFrequencyRegex();


    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

}

using System;
using System.Collections.Generic;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 内置样式。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal static class PerformanceOverlayBuiltInStyles
{

    /// <summary>默认样式的标识。</summary>
    public const string DefaultId = "Horizontal";


    /// <summary>各内置样式和它的标识，按设置页的显示顺序排列。标识存进设置，不要改。</summary>
    public static IReadOnlyList<(string Id, PerformanceOverlayStyle Style)> All { get; } =
    [
        (DefaultId, new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Line,
            PaddingY = 0.25,
            LabelColor = new(0xB4FFFFFF),
            DividerColor = new(0x40FFFFFF),
        }),
        ("Vertical", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            ItemSpacing = 1.5,
            LabelColor = new(0xB4FFFFFF),
        }),
        ("Grouped", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Rows,
            ItemSpacing = 0.8,
            LineSpacing = 0.15,
            LabelWeight = 600,
            ValueColor = new(0xFFFFFFFF),
            GpuColor = new(0xFF7EE081),
            CpuColor = new(0xFF6CB8FF),
            MemoryColor = new(0xFFFFB86B),
        }),
        ("Bars", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            Indicator = PerformanceOverlayIndicator.Bar,
            ItemSpacing = 1,
            LineSpacing = 0.2,
            LabelColor = new(0xC8FFFFFF),
            ValueColor = new(0xFFFFFFFF),
            GpuColor = new(0xFF7EE081),
            CpuColor = new(0xFF6CB8FF),
            MemoryColor = new(0xFFFFB86B),
        }),
        ("Tiles", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Tiles,
            Columns = 3,
            LabelScale = 0.85,
            ValueScale = 1.35,
            ValueWeight = 600,
            PaddingX = 0.4,
            PaddingY = 0.4,
            ItemSpacing = 0.4,
            LineSpacing = 0.4,
            CornerRadius = 0.6,
            TileColor = new(0x18FFFFFF),
            LabelColor = new(0xB4FFFFFF),
        }),
        ("Graph", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Tiles,
            Indicator = PerformanceOverlayIndicator.Graph,
            Columns = 2,
            LabelScale = 0.85,
            ValueWeight = 600,
            PaddingX = 0.4,
            PaddingY = 0.4,
            ItemSpacing = 0.4,
            LineSpacing = 0.4,
            TileColor = new(0x18FFFFFF),
            TrackColor = new(0x18FFFFFF),
            LabelColor = new(0xB4FFFFFF),
            ValueColor = new(0xFFFFFFFF),
            GpuColor = new(0xFF7EE081),
            CpuColor = new(0xFF6CB8FF),
            MemoryColor = new(0xFFFFB86B),
        }),
        ("Outline", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Rows,
            BackgroundColor = new(0xFF000000),
            BackgroundOpacity = 0,
            PaddingX = 0.3,
            PaddingY = 0.2,
            ItemSpacing = 0.8,
            LabelWeight = 700,
            ValueWeight = 700,
            OutlineColor = new(0xE0000000),
            ValueColor = new(0xFFFFFFFF),
            GpuColor = new(0xFF9BE564),
            CpuColor = new(0xFF62C6FF),
            MemoryColor = new(0xFFFFC857),
        }),
        ("Light", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Line,
            PaddingY = 0.25,
            BackgroundColor = new(0xFFF7F7F7),
            BackgroundOpacity = 90,
            BorderColor = new(0x20000000),
            BorderWidth = 1,
            LabelColor = new(0xFF666666),
            ValueColor = new(0xFF1A1A1A),
            DividerColor = new(0x30000000),
            TrackColor = new(0x20000000),
            WarningColor = new(0xFF9A5B00),
            CriticalColor = new(0xFFC42B1C),
        }),
        ("Terminal", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            FontFamily = "Consolas",
            BackgroundColor = new(0xFF05140A),
            BackgroundOpacity = 85,
            BorderColor = new(0x8033FF66),
            BorderWidth = 1,
            CornerRadius = 0,
            ItemSpacing = 1.5,
            LabelColor = new(0xFF1FB855),
            ValueColor = new(0xFF5CFF8A),
            DividerColor = new(0x4033FF66),
        }),
        // 以下改编自 CapFrameX 和 PresentMon 自带的样式（均为 MIT 协议），来源见 CREDITS.md
        ("Sakura", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            Indicator = PerformanceOverlayIndicator.Bar,
            BackgroundColor = new(0xFFFFF6FA),
            BackgroundOpacity = 92,
            BorderColor = new(0xAAF7A8C6),
            BorderWidth = 1,
            CornerRadius = 0.7,
            ItemSpacing = 1.2,
            LineSpacing = 0.2,
            LabelColor = new(0xFFB8437A),
            ValueColor = new(0xFF4A1D3F),
            TrackColor = new(0xFFF9D3E2),
            GpuColor = new(0xFFFF5C9A),
            CpuColor = new(0xFFA77BFF),
            MemoryColor = new(0xFFA77BFF),
            WarningColor = new(0xFF9A5B00),
            CriticalColor = new(0xFFC42B1C),
        }),
        ("Aurora", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            Indicator = PerformanceOverlayIndicator.Bar,
            BackgroundColor = new(0xFF0A1424),
            BackgroundOpacity = 92,
            BorderColor = new(0x6635527E),
            BorderWidth = 1,
            CornerRadius = 0.6,
            ItemSpacing = 1.2,
            LineSpacing = 0.2,
            LabelColor = new(0xFFA9BBD5),
            GpuColor = new(0xFF51DDEE),
            CpuColor = new(0xFFB59AFF),
            MemoryColor = new(0xFFA9BBD5),
        }),
        ("Crimson", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Tiles,
            Columns = 3,
            LabelScale = 0.85,
            ValueScale = 1.2,
            ValueWeight = 600,
            BackgroundColor = new(0xFF181719),
            BackgroundOpacity = 95,
            CornerRadius = 0.3,
            PaddingX = 0.4,
            PaddingY = 0.4,
            ItemSpacing = 0.4,
            LineSpacing = 0.4,
            TileColor = new(0xF50A0A0C),
            ValueColor = new(0xFFF5F3F0),
            GpuColor = new(0xFFFF3B42),
            CpuColor = new(0xFFED7618),
            MemoryColor = new(0xFFED7618),
        }),
        ("Ice", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            ValueWeight = 600,
            BackgroundColor = new(0xFF1E3140),
            BackgroundOpacity = 94,
            BorderColor = new(0xFF3F8FA0),
            BorderWidth = 1.5,
            CornerRadius = 0.35,
            ItemSpacing = 1.2,
            LineSpacing = 0.2,
            LabelColor = new(0xFF22E1F8),
            ValueColor = new(0xFFF4FDFF),
        }),
        ("Gold", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.Line,
            FontFamily = "Bahnschrift",
            LabelWeight = 700,
            ValueWeight = 700,
            BackgroundOpacity = 0,
            CornerRadius = 0,
            PaddingY = 0.25,
            DividerColor = new(0x66D6C6A1),
            OutlineColor = new(0xE0000000),
            LabelColor = new(0xFFF2D48F),
            ValueColor = new(0xFFFFFFFF),
        }),
        ("Indigo", new PerformanceOverlayStyle
        {
            Layout = PerformanceOverlayLayout.List,
            Indicator = PerformanceOverlayIndicator.Graph,
            FontFamily = "Verdana",
            BackgroundColor = new(0xFF30365D),
            BackgroundOpacity = 92,
            CornerRadius = 0,
            ItemSpacing = 1,
            LineSpacing = 0.2,
            LabelColor = new(0xFFCDD3E9),
            ValueColor = new(0xFFFFFFFF),
            IndicatorColor = new(0xFF64FFFF),
        }),
    ];


    /// <summary>按标识找内置样式。</summary>
    /// <returns>没有时为 null。</returns>
    public static PerformanceOverlayStyle? Find(string id)
    {
        foreach ((string styleId, PerformanceOverlayStyle style) in All)
        {
            if (string.Equals(styleId, id, StringComparison.OrdinalIgnoreCase))
            {
                return style;
            }
        }
        return null;
    }

}

using Starward.Features.PerformanceOverlay;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Starward.Tests;

public class PerformanceOverlayStyleTests
{

    private static PerformanceOverlayStyle Parse(string json) => PerformanceOverlayStyle.Parse(Encoding.UTF8.GetBytes(json));


    [Fact]
    public void Parse_OnlyNameIsRequired()
    {
        PerformanceOverlayStyle style = Parse("""{ "name": " 我的样式 " }""");
        Assert.Equal("我的样式", style.Name);
        Assert.Equal(PerformanceOverlayLayout.Line, style.Layout);
        Assert.Equal(new PerformanceOverlayStyle().BackgroundColor, style.BackgroundColor);
        Assert.Null(style.LabelColor);
    }


    [Fact]
    public void Parse_AcceptsHandWrittenFiles()
    {
        // 注释、末尾逗号、大小写、BOM 都是手写文件里常见的
        string json = """
            {
              // 注释
              "Version": 1,
              "name": "x",
              "layout": "Tiles",
              "indicator": "graph",
              "columns": 3,
              "labelColor": "#80ff0000",
              "gpuColor": "#00ff00",
              "borderColor": null,
            }
            """;
        PerformanceOverlayStyle style = PerformanceOverlayStyle.Parse([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(json)]);
        Assert.Equal(PerformanceOverlayLayout.Tiles, style.Layout);
        Assert.Equal(PerformanceOverlayIndicator.Graph, style.Indicator);
        Assert.Equal(new OverlayColor(0x80FF0000), style.LabelColor);
        Assert.Equal(new OverlayColor(0xFF00FF00), style.GpuColor);
    }


    [Theory]
    [InlineData("""{ "name": "x", "labelColor": "red" }""", "labelColor")]
    [InlineData("""{ "name": "x", "labelColor": "#12345" }""", "labelColor")]
    [InlineData("""{ "name": "x", "labelColor": 5 }""", "labelColor")]
    [InlineData("""{ "name": "x", "labelColour": "#FFFFFF" }""", "labelColour")]
    [InlineData("""{ "name": "x", "layout": "circle" }""", "layout")]
    [InlineData("""{ "name": "x", "layout": 9 }""", "layout")]
    [InlineData("""{ "name": "x", "columns": 11 }""", "columns")]
    [InlineData("""{ "name": "x", "valueScale": 50 }""", "valueScale")]
    [InlineData("""{ "name": "x", "valueScale": "1" }""", "valueScale")]
    [InlineData("""{ "name": "x", "paddingX": -1 }""", "paddingX")]
    [InlineData("""{ "name": "x", "backgroundOpacity": 101 }""", "backgroundOpacity")]
    [InlineData("""{ "name": "x", "version": 0 }""", "version")]
    [InlineData("""{ "name": "  " }""", "name")]
    [InlineData("""{ "layout": "line" }""", "name")]
    public void Parse_NamesTheBadProperty(string json, string property)
    {
        var ex = Assert.Throws<PerformanceOverlayStyleException>(() => Parse(json));
        Assert.Equal(property, ex.Property);
        Assert.False(ex.IsNewerVersion);
    }


    [Theory]
    [InlineData("C:/fonts/a.ttf#A")]
    [InlineData("//server/share/a.ttf#A")]
    [InlineData("\\\\server\\share\\a.ttf")]
    [InlineData("ms-appx:///a.ttf")]
    public void Parse_RejectsFontFiles(string font)
    {
        var ex = Assert.Throws<PerformanceOverlayStyleException>(() => Parse($$"""{ "name": "x", "fontFamily": "{{font}}" }"""));
        Assert.Equal("fontFamily", ex.Property);
    }


    [Fact]
    public void Parse_ReportsTheLineOfBrokenJson()
    {
        var ex = Assert.Throws<PerformanceOverlayStyleException>(() => Parse("{\n  \"name\": \"x\"\n  \"layout\": \"line\"\n}"));
        Assert.Equal(3, ex.Line);
        Assert.Throws<PerformanceOverlayStyleException>(() => Parse(""));
        Assert.Throws<PerformanceOverlayStyleException>(() => Parse("null"));
        Assert.Throws<PerformanceOverlayStyleException>(() => Parse("[]"));
    }


    [Fact]
    public void Parse_RecognizesFilesForNewerVersions()
    {
        Assert.True(Assert.Throws<PerformanceOverlayStyleException>(() => Parse("""{ "name": "x", "version": 2 }""")).IsNewerVersion);
        // 新版本多半还带着现在不认识的项目，也要说清是版本问题
        Assert.True(Assert.Throws<PerformanceOverlayStyleException>(() => Parse("""{ "name": "x", "newThing": true, "version": 2 }""")).IsNewerVersion);
    }


    [Fact]
    public void BuiltInStyles_SurviveExportAndImport()
    {
        Assert.Equal(PerformanceOverlayBuiltInStyles.All.Count, PerformanceOverlayBuiltInStyles.All.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach ((string id, PerformanceOverlayStyle style) in PerformanceOverlayBuiltInStyles.All)
        {
            Assert.Same(style, PerformanceOverlayBuiltInStyles.Find(id));
            string json = Encoding.UTF8.GetString(style.ToJson()).Replace("\"name\": \"\"", "\"name\": \"样式\"");
            PerformanceOverlayStyle copy = Parse(json);
            Assert.Equal(json, Encoding.UTF8.GetString(copy.ToJson()));
        }
        Assert.NotNull(PerformanceOverlayBuiltInStyles.Find(PerformanceOverlayBuiltInStyles.DefaultId));
        Assert.Null(PerformanceOverlayBuiltInStyles.Find("none"));
    }


    [Fact]
    public void OnlineStyles_SkipOnlyWhatCannotBeRead()
    {
        const string json = """
            {
              "newThing": 1,
              "styles": [
                { "id": "Coral", "names": { "zh-CN": " 珊瑚 ", "ja-JP": "コーラル", "ko-KR": "" }, "style": { "name": "Coral", "layout": "tiles" } },
                { "id": "coral", "style": { "name": "Duplicate" } },
                { "id": "custom:x", "style": { "name": "Bad id" } },
                { "id": "Bad", "style": { "name": "Bad", "columns": 99 } },
                { "id": "Newer", "style": { "name": "Newer", "version": 2, "newThing": true } },
                { "id": "Empty" },
                null,
                { "id": "Last", "newThing": 1, "style": { "name": "Last" } },
              ]
            }
            """;
        List<PerformanceOverlayOnlineStyle> styles = PerformanceOverlayOnlineStyles.Parse(Encoding.UTF8.GetBytes(json), out List<string> skipped);
        Assert.Equal(["Coral", "Last"], styles.Select(x => x.Id));
        Assert.Equal(6, skipped.Count);
        Assert.Contains("Newer (newer version)", skipped);
        Assert.Equal(PerformanceOverlayLayout.Tiles, styles[0].Style.Layout);
        // 依次为：有这种语言、同一语言的其他地区、没有或是空的
        Assert.Equal("珊瑚", styles[0].GetName("zh-CN"));
        Assert.Equal("珊瑚", styles[0].GetName("zh-TW"));
        Assert.Equal("Coral", styles[0].GetName("ko-KR"));
        Assert.Equal("Last", styles[1].GetName("zh-CN"));
    }


    [Theory]
    [InlineData("<!DOCTYPE html><html></html>")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void OnlineStyles_RejectOtherContent(string content)
    {
        Assert.ThrowsAny<JsonException>(() => PerformanceOverlayOnlineStyles.Parse(Encoding.UTF8.GetBytes(content), out _));
    }


    [Fact]
    public void BuiltInStyles_TextIsReadableOnItsBackground()
    {
        PerformanceOverlayItems[] items = [PerformanceOverlayItems.GpuUsage, PerformanceOverlayItems.GpuMemory, PerformanceOverlayItems.CpuUsage, PerformanceOverlayItems.Memory];
        foreach ((string id, PerformanceOverlayStyle style) in PerformanceOverlayBuiltInStyles.All)
        {
            if (style.BackgroundOpacity == 0)
            {
                // 没有背景时靠描边看清文字
                Assert.True(style.OutlineColor is not null, id);
                continue;
            }
            double background = GetLuminance(style.BackgroundColor, 0);
            if (style.TileColor is OverlayColor tile)
            {
                background = GetLuminance(tile, style.BackgroundColor.Argb);
            }
            foreach (PerformanceOverlayItems item in items)
            {
                OverlayColor[] colors = [style.GetLabelColor(item), .. Enum.GetValues<PerformanceOverlayLevel>().Select(x => style.GetValueColor(item, x))];
                foreach (OverlayColor color in colors)
                {
                    double text = GetLuminance(color, style.BackgroundColor.Argb);
                    double contrast = (Math.Max(text, background) + 0.05) / (Math.Min(text, background) + 0.05);
                    Assert.True(contrast >= 4.5, $"{id} {item} {color}: {contrast:0.0}");
                }
            }
        }

        // 相对亮度（WCAG 的算法），半透明的颜色先叠加到背景上
        static double GetLuminance(OverlayColor color, uint background)
        {
            double alpha = (color.Argb >> 24) / 255.0;
            return 0.2126 * GetChannel(16) + 0.7152 * GetChannel(8) + 0.0722 * GetChannel(0);

            double GetChannel(int shift)
            {
                double value = ((color.Argb >> shift & 0xFF) * alpha + (background >> shift & 0xFF) * (1 - alpha)) / 255;
                return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
        }
    }


    [Fact]
    public void Clone_IsIndependent()
    {
        PerformanceOverlayStyle original = PerformanceOverlayBuiltInStyles.All[0].Style;
        PerformanceOverlayStyle copy = original.Clone();
        Assert.Equal(original.ToJson(), copy.ToJson());
        copy.GpuColor = new(1);
        Assert.NotEqual(new OverlayColor(1), original.GpuColor);
    }


    [Fact]
    public void MangoHud_MapsTheAppearance()
    {
        PerformanceOverlayStyle style = Import("""
            # 注释 gpu_color=FF0000
            horizontal
            gpu_color = 11AA22   # 行尾注释
            gpu_color=22BB33
            text_color=ABCDEF
            background_alpha=0.25
            background_color=101010
            round_corners=12
            font_size=24
            alpha=0.5
            text_outline=0
            font_file=/home/me/font.ttf
            fps_limit=0,30,60
            """.ReplaceLineEndings("\r\n"), "x.conf");
        Assert.Equal(PerformanceOverlayLayout.Line, style.Layout);
        Assert.Equal(new OverlayColor(0x8022BB33), style.GpuColor);
        Assert.Equal(new OverlayColor(0x80ABCDEF), style.ValueColor);
        Assert.Equal(new OverlayColor(0xFF101010), style.BackgroundColor);
        Assert.Equal(25, style.BackgroundOpacity);
        Assert.Equal(0.5, style.CornerRadius);
        Assert.Null(style.OutlineColor);
        Assert.Null(style.FontFamily);
        // 换出来的样式要能存成文件再读回来
        Assert.Equal(style.ToJson(), PerformanceOverlayStyle.Parse(style.ToJson()).ToJson());
    }


    [Fact]
    public void MangoHud_UsesItsOwnDefaults()
    {
        PerformanceOverlayStyle style = Import("\uFEFFround_corners=0", "x.conf");
        Assert.Equal(PerformanceOverlayLayout.Rows, style.Layout);
        Assert.Equal(new OverlayColor(0xFF2E9762), style.GpuColor);
        Assert.Equal(new OverlayColor(0xFFAD64C1), style.GetLabelColor(PerformanceOverlayItems.GpuMemory));
        Assert.Equal(50, style.BackgroundOpacity);
        Assert.Equal(new OverlayColor(0xFF000000), style.OutlineColor);
        Assert.Equal(0.8, style.OutlineWidth);
    }


    [Theory]
    [InlineData("horizontal\ngpu_color=red", "gpu_color", 2L)]
    [InlineData("background_alpha=2", "background_alpha", 1L)]
    [InlineData("gpu_stats\nfps\nfont_size=24", null, null)]
    [InlineData("", null, null)]
    public void MangoHud_RejectsFilesWithoutUsableAppearance(string text, string? property, long? line)
    {
        var ex = Assert.Throws<PerformanceOverlayStyleException>(() => Import(text, "x.conf"));
        Assert.Equal(property, ex.Property);
        Assert.Equal(line, ex.Line);
    }


    [Fact]
    public void CapFrameX_ReadsTheDesign()
    {
        PerformanceOverlayStyle style = Import("""
            {
              "version": 1, "name": "Two\u0007 Lines",
              "editor": { "width": 240, "canvasHeight": 492 },
              "theme": { "panel": "#1D2024EB", "text": "#141414FF", "subtext": "#141414FF", "fontFamily": "Bahnschrift", "fontSize": 14, "radius": 7 },
              "root": { "type": "panel", "background": false, "children": [
                { "type": "panel", "background": true, "frameWidth": 240, "frameHeight": 200, "borderColor": "#3F8FA0FF", "borderWidth": 1.5, "children": [
                  { "type": "metric", "key": "gpuNameShort", "labelPosition": "none", "valueColor": "#141414FF" },
                  { "type": "metric", "key": "fpsCurrent", "labelPosition": "left", "valueColor": "#FF0000FF" },
                  { "type": "metric", "key": "gpuLoad", "labelPosition": "left", "labelColor": "#F4F4F4FF", "valueColor": "#76B900FF" },
                  { "type": "metric", "key": "vramUsed", "labelPosition": "left", "labelColor": "#F4F4F4FF", "valueColor": "#76B90080" },
                  { "type": "metric", "key": "cpuLoad", "labelPosition": "left", "labelColor": "#F4F4F4FF", "valueColor": "#6DDBFE" }
                ] },
                { "type": "image", "dataUri": "data:image/png;base64,AAAA" }
              ] }
            }
            """, "file.json");
        Assert.Equal("Two Lines", style.Name);
        Assert.Equal(PerformanceOverlayLayout.List, style.Layout);
        Assert.Equal("Bahnschrift", style.FontFamily);
        Assert.Equal(0.5, style.CornerRadius);
        Assert.Equal(new OverlayColor(0xFF1D2024), style.BackgroundColor);
        Assert.Equal(92, style.BackgroundOpacity);
        Assert.Equal(new OverlayColor(0xFF3F8FA0), style.BorderColor);
        Assert.Equal(1.5, style.BorderWidth);
        // 数值按硬件分颜色，名称是同一个颜色
        Assert.Null(style.ValueColor);
        Assert.Equal(new OverlayColor(0xFFF4F4F4), style.LabelColor);
        Assert.Equal(new OverlayColor(0xFF76B900), style.GpuColor);
        Assert.Equal(new OverlayColor(0x8076B900), style.VideoMemoryColor);
        Assert.Equal(new OverlayColor(0xFF6DDBFE), style.CpuColor);
        Assert.Equal(style.CpuColor, style.MemoryColor);
        Assert.Equal(style.ToJson(), PerformanceOverlayStyle.Parse(style.ToJson()).ToJson());
    }


    [Fact]
    public void CapFrameX_UsesBarsAndAdaptsToLightBackground()
    {
        PerformanceOverlayStyle style = Import("""
            {
              "theme": { "panel": "#FFF6FAEB", "text": "#4A1D3F", "fontFamily": "C:\\a.ttf#x" },
              "root": { "type": "panel", "children": [
                { "type": "bar", "key": "gpuLoad", "color": "#FF5C9A", "labelColor": "#C0507F", "valueColor": "#4A1D3F", "trackColor": "#F9D3E2" },
                { "type": "bar", "key": "cpuLoad", "color": "#A77BFF", "labelColor": "#C0507F", "valueColor": "#4A1D3F", "trackColor": "#F9D3E2" }
              ] }
            }
            """, "cherry.json");
        Assert.Equal("cherry", style.Name);
        Assert.Null(style.FontFamily);
        Assert.Equal(PerformanceOverlayIndicator.Bar, style.Indicator);
        Assert.Equal(new OverlayColor(0xFFC0507F), style.LabelColor);
        Assert.Equal(new OverlayColor(0xFF4A1D3F), style.ValueColor);
        // 名称和数值都是同一个颜色，进度条才按硬件分
        Assert.Null(style.IndicatorColor);
        Assert.Equal(new OverlayColor(0xFFFF5C9A), style.GpuColor);
        Assert.Equal(new OverlayColor(0xFFA77BFF), style.CpuColor);
        Assert.Equal(new OverlayColor(0xFFF9D3E2), style.TrackColor);
        Assert.Equal(new OverlayColor(0xFF9A5B00), style.WarningColor);
    }


    [Theory]
    [InlineData(1502, 64, "none", PerformanceOverlayLayout.Line)]
    [InlineData(520, 756, "top", PerformanceOverlayLayout.Tiles)]
    [InlineData(520, 756, "left", PerformanceOverlayLayout.List)]
    public void CapFrameX_ChoosesTheLayout(int width, int height, string labelPosition, PerformanceOverlayLayout layout)
    {
        PerformanceOverlayStyle style = Import($$"""
            { "name": "x", "editor": { "width": {{width}}, "canvasHeight": {{height}} }, "theme": { "panel": "#00000000" },
              "root": { "children": [ { "type": "metric", "key": "gpuLoad", "labelPosition": "{{labelPosition}}" } ] } }
            """, "x.json");
        Assert.Equal(layout, style.Layout);
        Assert.Equal(0, style.BackgroundOpacity);
    }


    [Fact]
    public void CapFrameX_ReadsTheOldEntryList()
    {
        PerformanceOverlayStyle style = Import("""
            { "OverlayEntries": [
              { "Identifier": "/gpu-nvidia/0/load/0", "GroupName": "GPU Load", "ShowOnOverlay": true, "Color": "FFFFD700", "GroupColor": "76B900" },
              { "Identifier": "/amdcpu/0/power/0", "GroupName": "CPU", "ShowOnOverlay": true, "Color": "FFD700", "GroupColor": "FFED1C24" },
              { "Identifier": "/ram/data/0", "GroupName": "RAM", "ShowOnOverlay": true, "Color": "FFD700", "GroupColor": "FF87CEEB" },
              { "Identifier": "Framerate", "GroupName": "<APP>", "ShowOnOverlay": true, "Color": "AEEA00", "GroupColor": "AEEA00" },
              { "Identifier": "/amdcpu/0/load/0", "GroupName": "CPU", "ShowOnOverlay": false, "Color": "000000", "GroupColor": "000000" }
            ] }
            """, "OverlayEntryConfiguration_0.json");
        Assert.Equal("OverlayEntryConfiguration_0", style.Name);
        Assert.Equal(0, style.BackgroundOpacity);
        Assert.NotNull(style.OutlineColor);
        Assert.Null(style.LabelColor);
        Assert.Equal(new OverlayColor(0xFFFFD700), style.ValueColor);
        Assert.Equal(new OverlayColor(0xFF76B900), style.GpuColor);
        Assert.Equal(new OverlayColor(0xFFED1C24), style.CpuColor);
        Assert.Equal(new OverlayColor(0xFF87CEEB), style.MemoryColor);
    }


    [Fact]
    public void PresentMon_ReadsTheLoadout()
    {
        PerformanceOverlayStyle style = Import("""
            { "signature": { "code": "p2c-cap-load", "version": "1.1.0" }, "widgets": [
              { "widgetType": 1, "fontColor": { "r": 100, "g": 255, "b": 255, "a": 0.86 }, "backgroundColor": { "r": 0, "g": 0, "b": 0, "a": 0 }, "metrics": [ { "metric": { "metricId": 12 } } ] },
              { "widgetType": 0, "textColor": { "r": 205, "g": 211, "b": 233, "a": 1 }, "backgroundColor": { "r": 0, "g": 0, "b": 0, "a": 0 },
                "metrics": [ { "metric": { "metricId": 32 }, "lineColor": { "r": 19, "g": 243, "b": 30, "a": 1 } }, { "metric": { "metricId": 56 }, "lineColor": { "r": 255, "g": 100, "b": 100, "a": 1 } } ] }
            ] }
            """, "loadout.json");
        Assert.Equal(PerformanceOverlayLayout.List, style.Layout);
        Assert.Equal(PerformanceOverlayIndicator.Graph, style.Indicator);
        Assert.Equal(new OverlayColor(0xFFCDD3E9), style.ValueColor);
        Assert.Equal(new OverlayColor(0xFF13F31E), style.GpuColor);
        Assert.Equal(new OverlayColor(0xFFFF6464), style.CpuColor);
        // 部件的背景完全透明时，看到的是固定的整体背景
        Assert.Equal(new OverlayColor(0xFF32395B), style.BackgroundColor);
        Assert.Equal(86, style.BackgroundOpacity);
    }


    [Theory]
    [InlineData("""{ "signature": { "code": "p2c-cap-load" }, "widgets": [] }""")]
    [InlineData("""{ "signature": { "code": "p2c-cap-pref" } }""")]
    [InlineData("""{ "OverlayEntries": [ { "Identifier": 1, "Color": "nope" }, 5, null ] }""")]
    [InlineData("[1, 2]")]
    public void Import_RejectsFilesWithoutUsableAppearance(string text)
    {
        Assert.Throws<PerformanceOverlayStyleException>(() => Import(text, "x.json"));
    }


    [Fact]
    public void Import_ReadsOwnFilesAndReportsTheirErrors()
    {
        PerformanceOverlayStyle original = PerformanceOverlayBuiltInStyles.All[0].Style.Clone();
        original.Name = "own";
        Assert.Equal(original.ToJson(), PerformanceOverlayImport.Parse(original.ToJson(), "other.json").ToJson());
        Assert.Equal(2, Assert.Throws<PerformanceOverlayStyleException>(() => Import("{\n  \"name\" \"x\"\n}", "x.json")).Line);
        // 体积放宽只是给别的软件的文件用的
        Assert.Throws<PerformanceOverlayStyleException>(() => Import("{ \"name\": \"x\" }" + new string(' ', PerformanceOverlayStyle.MaxFileSize), "x.json"));
    }


    private static PerformanceOverlayStyle Import(string text, string fileName) => PerformanceOverlayImport.Parse(Encoding.UTF8.GetBytes(text), fileName);


    [Fact]
    public void Colors_FallBackToTheHardwareColor()
    {
        var style = new PerformanceOverlayStyle { GpuColor = new(1), CpuColor = new(2), MemoryColor = new(3), LabelColor = new(4), CriticalColor = new(5) };
        Assert.Equal(new OverlayColor(4), style.GetLabelColor(PerformanceOverlayItems.GpuMemory));
        Assert.Equal(new OverlayColor(1), style.GetValueColor(PerformanceOverlayItems.GpuMemory, PerformanceOverlayLevel.Normal));
        Assert.Equal(new OverlayColor(6), new PerformanceOverlayStyle { VideoMemoryColor = new(6) }.GetValueColor(PerformanceOverlayItems.GpuMemory, PerformanceOverlayLevel.Normal));
        Assert.Equal(new OverlayColor(2), style.GetValueColor(PerformanceOverlayItems.CpuPower, PerformanceOverlayLevel.Normal));
        Assert.Equal(new OverlayColor(3), style.GetIndicatorColor(PerformanceOverlayItems.Memory, PerformanceOverlayLevel.Normal));
        Assert.Equal(new OverlayColor(5), style.GetValueColor(PerformanceOverlayItems.GpuTemperature, PerformanceOverlayLevel.Critical));
        Assert.Equal(new OverlayColor(0x40123456), new OverlayColor(0x80123456).WithOpacity(0.5));
    }


    [Fact]
    public void GraphHeights_UseTheMaximumOrTheHighestValue()
    {
        Assert.Equal([0, 0.5, 1], PerformanceOverlayText.GetGraphHeights([0, 50, 120], 100));
        double[] heights = PerformanceOverlayText.GetGraphHeights([1000, 2000], null);
        Assert.Equal(1000 / 2200.0, heights[0], 6);
        Assert.Equal(2000 / 2200.0, heights[1], 6);
        Assert.Equal([0, 0], PerformanceOverlayText.GetGraphHeights([0, 0], null));
        Assert.Empty(PerformanceOverlayText.GetGraphHeights([], null));
    }

}

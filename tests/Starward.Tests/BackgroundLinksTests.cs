using Starward.Features.CustomGame;
using System;
using System.Buffers.Binary;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 自定义游戏的网络背景：输入框文本解析（<see cref="BackgroundLinks.TryParse"/>），
/// 以及下载文件的命名与类型识别（<see cref="BackgroundLinkFile"/>）。
/// </summary>
public class BackgroundLinksTests
{

    [Theory]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Parse_SplitsEveryLineEnding(string newLine)
    {
        string text = string.Join(newLine, "https://a.com/1.png", "", "  http://b.com/api?x=1  ");

        Assert.True(BackgroundLinks.TryParse(text, out var links, out int invalidLine));
        Assert.Equal([(1, "https://a.com/1.png"), (3, "http://b.com/api?x=1")], links);
        Assert.Equal(0, invalidLine);
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r \r")]
    public void Parse_EmptyText_IsValid(string? text)
    {
        Assert.True(BackgroundLinks.TryParse(text, out var links, out _));
        Assert.Empty(links);
    }


    [Fact]
    public void Parse_DropsDuplicates_KeepsFirst()
    {
        Assert.True(BackgroundLinks.TryParse("https://a.com/1\rhttps://b.com/2\rhttps://a.com/1", out var links, out _));
        Assert.Equal(["https://a.com/1", "https://b.com/2"], links.Select(x => x.Url));
    }


    [Theory]
    [InlineData("a.com/1.png")]
    [InlineData("file:///C:/1.png")]
    [InlineData(@"C:\1.png")]
    [InlineData("ftp://a.com/1.png")]
    [InlineData("https://")]
    public void Parse_ReportsInvalidLine(string line)
    {
        Assert.False(BackgroundLinks.TryParse("https://a.com/1.png\r\r" + line, out _, out int invalidLine));
        Assert.Equal(3, invalidLine);
    }


    [Fact]
    public void IsSameAs_ComparesOrderAndRefresh()
    {
        BackgroundLinks a = new() { Urls = ["1", "2"] };

        Assert.True(a.IsSameAs(new() { Urls = ["1", "2"] }));
        Assert.False(a.IsSameAs(new() { Urls = ["2", "1"] }));
        Assert.False(a.IsSameAs(new() { Urls = ["1", "2"], RefreshOnSwitch = true }));
    }


    [Fact]
    public void Json_RoundTrip()
    {
        BackgroundLinks links = new() { Urls = ["https://a.com/图.png?a=1&b=2"], RefreshOnSwitch = true };
        string json = JsonSerializer.Serialize(links, CustomGameJsonContext.Default.BackgroundLinks);

        Assert.True(links.IsSameAs(JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.BackgroundLinks)!));
    }


    [Fact]
    public void FileName_BelongsToItsLinkOnly()
    {
        string key = BackgroundLinkFile.GetKey("https://a.com/1.png");
        string name = BackgroundLinkFile.GetFileName(key, new string('0', 16), ".png");

        // 标识写进了本地文件名，算法变了已下载的文件就都认不出来
        Assert.Equal("4624b791b4920147", key);
        Assert.True(BackgroundLinkFile.IsFileOf(name, key));
        Assert.False(BackgroundLinkFile.IsFileOf(name, BackgroundLinkFile.GetKey("https://a.com/2.png")));
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("link_0123456789abcdef.png")]
    [InlineData("link_0123456789abcdef_0123.png")]
    [InlineData("link_0123456789abcdef_0123456789abcdef.webm.mp4")]
    [InlineData("0123456789abcdef0123456789abcdef_1.png")]
    public void FileName_RejectsOtherFormats(string? name)
    {
        Assert.False(BackgroundLinkFile.IsFileOf(name, "0123456789abcdef"));
    }


    [Fact]
    public void Detect_Images()
    {
        Assert.Equal(".png", Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]));
        Assert.Equal(".jpg", Detect([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal(".webp", Detect([.. "RIFF"u8, 1, 2, 3, 4, .. "WEBPVP8 "u8]));
        Assert.Equal(".bmp", Detect([.. "BM"u8, 1, 2, 3, 4]));
        Assert.Equal(".jxl", Detect([0xFF, 0x0A, 1, 2]));
        Assert.Equal(".jxl", Detect([0, 0, 0, 0x0C, .. "JXL "u8, 0x0D, 0x0A, 0x87, 0x0A]));
        Assert.Equal(".avif", Detect(Ftyp("avif", "mif1", "miaf")));
        // 主品牌是通用的 mif1，靠兼容品牌认出 avif
        Assert.Equal(".avif", Detect(Ftyp("mif1", "miaf", "avif")));
    }


    [Fact]
    public void Detect_Videos()
    {
        Assert.Equal(".mp4", Detect(Ftyp("isom", "iso2", "avc1", "mp41")));
        Assert.Equal(".mp4", Detect(Ftyp("mp42")));
        Assert.Equal(".webm", Detect([0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x82, 0x84, .. "webm"u8]));
        Assert.Equal(".mkv", Detect([0x1A, 0x45, 0xDF, 0xA3, 0xA3, 0x42, 0x82, 0x88, .. "matroska"u8]));
    }


    [Fact]
    public void Detect_RejectsUnsupported()
    {
        Assert.Null(Detect([]));
        Assert.Null(Detect("<!DOCTYPE html><html>"u8.ToArray()));
        Assert.Null(Detect("""{"url":"https://a.com/1.png"}"""u8.ToArray()));
        Assert.Null(Detect("GIF89a"u8.ToArray()));
        Assert.Null(Detect([.. "RIFF"u8, 1, 2, 3, 4, .. "WAVEfmt "u8]));
        Assert.Null(Detect(Ftyp("heic", "mif1")));
        Assert.Null(Detect(Ftyp("M4A ", "mp42")));
        Assert.Null(Detect([0x1A, 0x45, 0xDF, 0xA3, 0, 0]));
    }


    [Fact]
    public void Detect_IgnoresBrandsOutsideFtypBox()
    {
        // ftyp 之后紧跟别的数据，里面碰巧有 avif 字样也不算
        Assert.Equal(".mp4", Detect([.. Ftyp("isom"), .. "avifavif"u8]));
    }


    private static string? Detect(byte[] header) => BackgroundLinkFile.DetectExtension(header);


    /// <summary>
    /// 拼一个 ftyp 盒：长度、类型、主品牌、版本号、兼容品牌。
    /// </summary>
    private static byte[] Ftyp(string major, params string[] compatible)
    {
        byte[] box = [0, 0, 0, 0, .. Encoding.ASCII.GetBytes("ftyp" + major), 0, 0, 2, 0, .. Encoding.ASCII.GetBytes(string.Concat(compatible))];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        return box;
    }

}

using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Starward.Features.CustomGame;

/// <summary>
/// 网络背景下载到本地后的文件命名与类型识别，文件名为 <c>link_{链接标识}_{内容标识}{扩展名}</c>。
/// <para>
/// 内容变了文件名就跟着变：背景显示按路径判断「还是同一张」，WinUI 的图片缓存也按路径记，同名覆盖会显示旧图。
/// 与官方背景的「内容 MD5_编号」命名不冲突。不依赖 WinUI 与数据库，便于单元测试。
/// </para>
/// </summary>
internal static partial class BackgroundLinkFile
{

    /// <summary>
    /// 识别类型需要的文件头长度。mp4 的品牌列表、webm 的 DocType 都在这个范围内。
    /// </summary>
    public const int HeaderLength = 512;


    /// <summary>
    /// 链接标识：链接 SHA-256 的前 16 位十六进制。
    /// </summary>
    /// <param name="url">链接。</param>
    /// <returns>16 位小写十六进制。</returns>
    public static string GetKey(string url) => ToShortHash(SHA256.HashData(Encoding.UTF8.GetBytes(url)));


    /// <summary>
    /// 取 SHA-256 的前 16 位十六进制，链接标识与内容标识都用它。
    /// </summary>
    /// <param name="sha256">SHA-256 结果。</param>
    /// <returns>16 位小写十六进制。</returns>
    public static string ToShortHash(ReadOnlySpan<byte> sha256) => Convert.ToHexStringLower(sha256[..8]);


    /// <summary>
    /// 拼出本地文件名。
    /// </summary>
    /// <param name="key">链接标识（<see cref="GetKey"/>）。</param>
    /// <param name="contentHash">内容标识（<see cref="ToShortHash"/>）。</param>
    /// <param name="extension">扩展名，含点（<see cref="DetectExtension"/>）。</param>
    /// <returns>文件名，不含目录。</returns>
    public static string GetFileName(string key, string contentHash, string extension) => $"link_{key}_{contentHash}{extension}";


    /// <summary>
    /// 文件是否由指定链接下载而来，只看文件名。
    /// </summary>
    /// <param name="fileName">文件名，不含目录。</param>
    /// <param name="key">链接标识。</param>
    /// <returns>文件名符合格式且链接标识相同时返回 <see langword="true"/>。</returns>
    public static bool IsFileOf(string? fileName, string key)
    {
        Match match = FileNameRegex().Match(fileName ?? "");
        return match.Success && match.Groups["key"].Value == key;
    }


    [GeneratedRegex(@"^link_(?<key>[0-9a-f]{16})_[0-9a-f]{16}\.[0-9a-z]+$")]
    private static partial Regex FileNameRegex();


    /// <summary>
    /// 按文件头判断类型。不看链接里的扩展名和 Content-Type：接口地址多半没有扩展名，出错时返回的网页也可能标成图片。
    /// 播放与显示靠扩展名区分图片和视频，所以这里得出的扩展名要与内容相符。
    /// </summary>
    /// <param name="header">文件开头的内容，最好有 <see cref="HeaderLength"/> 字节，文件不足时有多少给多少。</param>
    /// <returns>扩展名（小写、含点）；不是支持的图片或视频时为 <see langword="null"/>。</returns>
    public static string? DetectExtension(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return ".png";
        }
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return ".jpg";
        }
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return ".webp";
        }
        if (header.StartsWith("BM"u8))
        {
            return ".bmp";
        }
        // JPEG XL：裸码流，或 ISO 容器的签名盒
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A])
            || header.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A]))
        {
            return ".jxl";
        }
        // EBML：webm 与 mkv 靠 DocType 区分
        if (header.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
        {
            return header.IndexOf("webm"u8) >= 0 ? ".webm" : header.IndexOf("matroska"u8) >= 0 ? ".mkv" : null;
        }
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8))
        {
            return DetectIsoMediaExtension(header);
        }
        return null;
    }


    /// <summary>
    /// ISO 媒体文件（以 ftyp 盒开头）按品牌区分：avif 是图片，heic 不支持，m4a 只有声音，其余当作 mp4 视频。
    /// </summary>
    /// <param name="header">文件头，已确认第 4 字节起是 ftyp。</param>
    /// <returns>扩展名；不支持时为 <see langword="null"/>。</returns>
    private static string? DetectIsoMediaExtension(ReadOnlySpan<byte> header)
    {
        int size = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(header), (uint)header.Length);
        bool heif = false;
        // 8 起是主品牌，12 起是版本号，16 起是兼容品牌
        for (int i = 8; i + 4 <= size; i += i == 8 ? 8 : 4)
        {
            ReadOnlySpan<byte> brand = header.Slice(i, 4);
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8))
            {
                return ".avif";
            }
            heif |= brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8) || brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8);
        }
        if (heif || header[8..12].SequenceEqual("M4A "u8) || header[8..12].SequenceEqual("M4B "u8))
        {
            return null;
        }
        return ".mp4";
    }

}

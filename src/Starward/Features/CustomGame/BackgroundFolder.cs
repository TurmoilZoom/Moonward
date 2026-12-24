using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

namespace Starward.Features.CustomGame;

/// <summary>
/// 自定义游戏的背景文件夹：列出里面能用作背景的文件、打乱顺序，以及「上次显示的是文件夹里的哪一张」的记录格式。
/// 文件夹是用户自己的，这里只读不写。不依赖 WinUI 与数据库，便于单元测试。
/// </summary>
internal static class BackgroundFolder
{

    /// <summary>
    /// 记录的前缀。文件名里不会有冒号，和 <c>bg</c> 目录里的文件名（单个文件、网络背景）不会混淆。
    /// </summary>
    private const string RecordPrefix = "folder:";


    /// <summary>
    /// 支持的扩展名，同选择单个背景文件时的筛选，另加 jpg 的另一种写法 jpeg。
    /// </summary>
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bmp", ".jpg", ".jpeg", ".png", ".webp", ".avif", ".jxl",
        ".mp4", ".mkv", ".webm",
    };


    /// <summary>
    /// 列出文件夹里能用作背景的图片与视频，只看这一层，跳过隐藏文件。只看扩展名，不确认能不能解码。
    /// 硬盘休眠或网络盘断开时可能卡住很久，不要在 UI 线程调用。
    /// </summary>
    /// <param name="folder">文件夹路径。</param>
    /// <returns>完整路径；文件夹不存在或读不了时为空列表。</returns>
    public static List<string> GetFiles(string folder)
    {
        try
        {
            // 默认的 EnumerationOptions 不进子文件夹，跳过隐藏、系统文件和没有权限的项
            return Directory.EnumerateFiles(folder, "*", new EnumerationOptions())
                            .Where(x => SupportedExtensions.Contains(Path.GetExtension(x)))
                            .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }


    /// <summary>
    /// 随机排出尝试显示的顺序，上次显示的排在最后：还有别的能用就不会连着两次是同一张。
    /// </summary>
    /// <param name="files">候选文件的完整路径。</param>
    /// <param name="lastFileName">上次显示的文件名；没有时为 <see langword="null"/>。</param>
    /// <returns>打乱后的列表，元素与 <paramref name="files"/> 相同。</returns>
    public static List<string> Shuffle(IEnumerable<string> files, string? lastFileName)
    {
        string[] items = files.ToArray();
        Random.Shared.Shuffle(items);
        return items.OrderBy(x => string.Equals(Path.GetFileName(x), lastFileName, StringComparison.OrdinalIgnoreCase)).ToList();
    }


    /// <summary>
    /// 生成记录，与单个文件的文件名存在同一个设置里（<c>AppConfig.GetBg</c>）。
    /// </summary>
    /// <param name="fileName">显示的文件名；还没选出文件时为 <see langword="null"/>。</param>
    /// <returns>记录。</returns>
    public static string ToRecord(string? fileName) => RecordPrefix + fileName;


    /// <summary>
    /// 解析记录。
    /// </summary>
    /// <param name="record">设置里记录的内容。</param>
    /// <param name="fileName">上次显示的文件名；记录里没有时为 <see langword="null"/>。</param>
    /// <returns>上次显示的是文件夹时返回 <see langword="true"/>，不管记录里有没有文件名。</returns>
    public static bool TryParseRecord([NotNullWhen(true)] string? record, out string? fileName)
    {
        fileName = null;
        if (record is null || !record.StartsWith(RecordPrefix, StringComparison.Ordinal))
        {
            return false;
        }
        if (record.Length > RecordPrefix.Length)
        {
            fileName = record[RecordPrefix.Length..];
        }
        return true;
    }

}

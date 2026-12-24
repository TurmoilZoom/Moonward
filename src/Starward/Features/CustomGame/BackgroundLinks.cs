using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.CustomGame;

/// <summary>
/// 自定义游戏的网络背景来源：一个或多个直接返回图片或视频的链接，按区服保存在设置里。
/// 不依赖 WinUI 与数据库，便于单元测试。
/// </summary>
public class BackgroundLinks
{

    /// <summary>
    /// 链接列表，顺序就是首页切换的顺序。
    /// </summary>
    public List<string> Urls { get; set; } = [];


    /// <summary>
    /// 每次切换到这个游戏时重新获取当前显示的链接，用于每次返回不同图片的接口。
    /// </summary>
    public bool RefreshOnSwitch { get; set; }


    /// <summary>
    /// 两份设置是否相同（含链接顺序）。
    /// </summary>
    /// <param name="other">另一份设置。</param>
    /// <returns>链接、顺序与是否重新获取都相同时返回 <see langword="true"/>。</returns>
    public bool IsSameAs(BackgroundLinks other)
    {
        return RefreshOnSwitch == other.RefreshOnSwitch && Urls.SequenceEqual(other.Urls, StringComparer.Ordinal);
    }


    /// <summary>
    /// 解析输入框里的文本，每行一个链接：去掉首尾空白，跳过空行与重复的链接。
    /// </summary>
    /// <param name="text">输入框文本。WinUI 多行 TextBox 的换行是单个 \r，粘贴或设置进去的可能是 \r\n 或 \n，都要认。</param>
    /// <param name="links">解析出的链接与所在行号（从 1 开始），有无效行时只含它之前的。</param>
    /// <param name="invalidLine">第一个无效行的行号（从 1 开始）；全部有效时为 0。</param>
    /// <returns>没有无效行时返回 <see langword="true"/>，空文本也算。</returns>
    public static bool TryParse(string? text, out List<(int Line, string Url)> links, out int invalidLine)
    {
        links = [];
        invalidLine = 0;
        string[] lines = (text ?? "").ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }
            if (!IsHttpUrl(line))
            {
                invalidLine = i + 1;
                return false;
            }
            if (!links.Any(x => x.Url == line))
            {
                links.Add((i + 1, line));
            }
        }
        return true;
    }


    /// <summary>
    /// 是否是带主机名的 http / https 绝对地址。
    /// </summary>
    private static bool IsHttpUrl(string value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.Host.Length > 0;
    }

}

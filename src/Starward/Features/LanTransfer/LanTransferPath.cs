using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 传输用到的路径规则。相对路径来自对方，写入前必须经过 <see cref="TryResolve"/>，否则对方可以写到目标文件夹之外。
/// </summary>
internal static class LanTransferPath
{

    /// <summary>
    /// 没有收完的文件的扩展名。不能用 <c>_tmp</c>：修复游戏时会把它当成自己下载到一半的文件继续写。
    /// </summary>
    public const string PartialExtension = ".mwpart";

    private const int MaxFileNameLength = 255;

    private static readonly HashSet<char> InvalidFileNameChars = [.. Path.GetInvalidFileNameChars()];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };


    /// <summary>
    /// 是否是普通的文件或文件夹名：不含分隔符、冒号（备用数据流）等字符，不是 <c>..</c>，也不是系统保留的设备名。
    /// </summary>
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > MaxFileNameLength)
        {
            return false;
        }
        // 结尾的点和空格会被 Windows 去掉，「..」也在此列
        if (name[^1] is '.' or ' ')
        {
            return false;
        }
        foreach (char c in name)
        {
            if (InvalidFileNameChars.Contains(c))
            {
                return false;
            }
        }
        int dot = name.IndexOf('.');
        string stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return !ReservedNames.Contains(stem);
    }


    /// <summary>
    /// 把对方给的相对路径解析到目标文件夹里。
    /// </summary>
    /// <param name="root">目标文件夹的完整路径。</param>
    /// <param name="relativePath">以 <c>/</c> 分隔的相对路径。</param>
    /// <param name="fullPath">解析结果。</param>
    /// <returns>路径有不合规的部分，或结果不在 <paramref name="root"/> 里时为 <see langword="false"/>。</returns>
    public static bool TryResolve(string root, string? relativePath, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrEmpty(relativePath))
        {
            return false;
        }
        string[] segments = relativePath.Split('/');
        foreach (string segment in segments)
        {
            if (!IsValidName(segment))
            {
                return false;
            }
        }
        string prefix = Path.GetFullPath(root);
        if (!Path.EndsInDirectorySeparator(prefix))
        {
            // 磁盘根目录本来就以分隔符结尾
            prefix += Path.DirectorySeparatorChar;
        }
        string path = Path.GetFullPath(prefix + string.Join(Path.DirectorySeparatorChar, segments));
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        fullPath = path;
        return true;
    }


    /// <summary>
    /// 没收完时的文件名，带上源文件大小和修改时间的摘要：源文件变了就换一个名字，不会接着旧内容写。
    /// </summary>
    public static string GetPartialPath(string fullPath, long size, long modifiedTime)
    {
        string folder = Path.GetDirectoryName(fullPath)!;
        string name = Path.GetFileName(fullPath);
        string tag = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{size}-{modifiedTime}")), 0, 4);
        string suffix = $".{tag}{PartialExtension}";
        if (name.Length + suffix.Length > MaxFileNameLength)
        {
            name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)), 0, 16);
        }
        return Path.Join(folder, name + suffix);
    }


    /// <summary>
    /// 删除没有收完的文件。
    /// </summary>
    /// <param name="folder">文件夹。</param>
    /// <param name="pattern">文件名，可以带通配符。</param>
    /// <param name="recurse">是否包含子文件夹，不跟随链接。</param>
    /// <exception cref="IOException">文件夹不存在，或文件正在被占用。</exception>
    /// <exception cref="UnauthorizedAccessException">没有权限删除。</exception>
    public static void DeletePartialFiles(string folder, string pattern, bool recurse)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = recurse, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string path in Directory.GetFiles(folder, pattern, options))
        {
            File.Delete(path);
        }
    }

}

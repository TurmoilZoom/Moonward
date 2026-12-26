using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Starward.RPC.GameInstall;

/// <summary>
/// 安装、更新、修复游戏时放在游戏目录里的标记文件，表示已经替换过游戏文件，但还没有全部完成。
/// 用文件而不是任务状态：任务停止后就没有记录了，软件退出或崩溃之后也要知道新旧文件混在一起。
/// </summary>
/// <remarks>
/// 内容是开始替换时 config.ini 里的游戏版本。版本记录在全部完成后才会改写，
/// 所以两者不同说明之后已经用其他启动器更新完，标记作废。
/// </remarks>
public static partial class GameInstallMarker
{

    /// <summary>扩展名与局域网传输中没有收完的文件相同，发送游戏时会跳过它。</summary>
    public const string FileName = "moonward_game_install.mwpart";


    /// <summary>
    /// 即将替换游戏文件。必须在替换之前调用。
    /// </summary>
    /// <param name="installPath">已经存在的游戏目录。</param>
    /// <exception cref="IOException">写入失败，此时不能继续替换。</exception>
    /// <exception cref="UnauthorizedAccessException">没有写入权限。</exception>
    public static void Set(string installPath)
    {
        string path = Path.Join(installPath, FileName);
        string version = ReadVersion(installPath);
        if (File.Exists(path) && ReadText(path) == version)
        {
            return;
        }
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete);
        stream.Write(Encoding.UTF8.GetBytes(version));
        // 要先于游戏文件写到磁盘上，断电后才不会只剩下替换过的文件
        stream.Flush(true);
    }


    /// <summary>
    /// 全部完成，或文件已经用别的方式补全。
    /// </summary>
    /// <param name="installPath">游戏目录。</param>
    public static void Clear(string installPath)
    {
        try
        {
            File.Delete(Path.Join(installPath, FileName));
        }
        // 正在被占用，或目录已经不存在
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }


    /// <summary>
    /// 上次安装、更新或修复是否替换了一部分文件后就停下了。只读两个小文件，可以在界面线程调用。
    /// </summary>
    /// <param name="installPath">游戏目录，不存在时为 <see langword="false"/>。</param>
    public static bool IsIncomplete(string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath))
        {
            return false;
        }
        string path = Path.Join(installPath, FileName);
        try
        {
            return File.Exists(path) && ReadText(path) == ReadVersion(installPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 标记还在，只是暂时读不了
            return true;
        }
    }


    /// <returns>config.ini 里的游戏版本，没有时为空字符串。</returns>
    private static string ReadVersion(string installPath)
    {
        string path = Path.Join(installPath, "config.ini");
        return File.Exists(path) ? GameVersionRegex().Matches(ReadText(path)).LastOrDefault()?.Groups[1].Value.Trim() ?? "" : "";
    }


    private static string ReadText(string path)
    {
        // 界面查询时不能妨碍另一个进程改写或删除
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }


    [GeneratedRegex(@"game_version=(.+)")]
    private static partial Regex GameVersionRegex();

}

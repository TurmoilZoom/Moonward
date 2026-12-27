using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 云端备份的命名、解析与保留份数。只处理文件名，便于单元测试。
/// </summary>
/// <remarks>
/// 名字里带上电脑名：<c>MoonwardBackup_20261227_153000@DESKTOP-ABC.7z</c>。
/// 多台电脑可以共用一个云端文件夹，清理旧备份时只清理本机传的，不会挤掉别的电脑的备份。
/// </remarks>
internal static partial class CloudBackupNaming
{

    private const string TimeFormat = "yyyyMMdd_HHmmss";

    /// <summary>每台电脑在云端保留的份数。</summary>
    public const int KeepCount = 10;


    /// <summary>
    /// 生成云端备份的文件名。
    /// </summary>
    /// <param name="time">备份时间（本机时间）。</param>
    /// <param name="device">电脑名。</param>
    /// <returns>文件名。</returns>
    public static string GetFileName(DateTime time, string device)
    {
        return $"MoonwardBackup_{time.ToString(TimeFormat, CultureInfo.InvariantCulture)}@{SanitizeDevice(device)}.7z";
    }


    /// <summary>
    /// 从文件名解析云端备份。用户自己放进去的本机备份（没有电脑名）也认得。
    /// </summary>
    /// <param name="file">云端文件。</param>
    /// <param name="backup">解析结果。</param>
    /// <returns>是可识别的备份时返回 true。</returns>
    public static bool TryParse(WebDavFile file, out CloudBackupFile backup)
    {
        backup = null!;
        Match match = FileNameRegex().Match(file.Name);
        if (match.Success)
        {
            if (!DateTime.TryParseExact(match.Groups[1].Value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time))
            {
                return false;
            }
            backup = new CloudBackupFile(file.Name, time, BackupKind.Manual, match.Groups[2].Value, file.Size);
            return true;
        }
        if (DatabaseBackupNaming.TryParse(file.Name, out DateTime localTime, out BackupKind kind, out _))
        {
            backup = new CloudBackupFile(file.Name, localTime, kind, null, file.Size);
            return true;
        }
        return false;
    }


    /// <summary>
    /// 找出本机传的、超出保留份数的备份。别的电脑传的和用户自己放的都不动。
    /// </summary>
    /// <param name="files">云端文件夹里的文件。</param>
    /// <param name="device">本机电脑名。</param>
    /// <returns>该删的文件名。</returns>
    public static List<string> GetFilesToPrune(IEnumerable<WebDavFile> files, string device)
    {
        string own = SanitizeDevice(device);
        return files.Select(x => TryParse(x, out CloudBackupFile backup) ? backup : null)
                    .OfType<CloudBackupFile>()
                    .Where(x => string.Equals(x.Device, own, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.Time)
                    .Skip(KeepCount)
                    .Select(x => x.Name)
                    .ToList();
    }


    private static string SanitizeDevice(string device)
    {
        string name = string.Concat(device.Trim().Select(x => Path.GetInvalidFileNameChars().Contains(x) ? '-' : x));
        return name.Length == 0 ? "PC" : name;
    }


    [GeneratedRegex(@"^MoonwardBackup_(\d{8}_\d{6})@(.+)\.7z$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNameRegex();

}



/// <summary>
/// 云端的一份备份。
/// </summary>
/// <param name="Name">文件名。</param>
/// <param name="Time">备份时间（取自文件名）。</param>
/// <param name="Kind">备份类型。</param>
/// <param name="Device">上传它的电脑名，用户自己放进去的没有。</param>
/// <param name="Size">大小（字节），服务器没给时为 null。</param>
internal sealed record CloudBackupFile(string Name, DateTime Time, BackupKind Kind, string? Device, long? Size);

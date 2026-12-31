using System;
using System.Collections.Generic;

namespace Starward.Features.Database;

/// <summary>
/// 备份与还原时每张表怎么处理、哪些设置键进备份。只按名字判断，不碰数据库和文件，便于单元测试。
/// </summary>
/// <remarks>
/// 备份要能拿到别的电脑上用，所以不带登录凭证、设备指纹这类会过期或绑定本机的东西，也不带本机缓存。
/// 新增保存凭证或本机状态的表、设置键时，要在这里登记，否则会被当成普通数据备份出去。
/// 还原只动记录、不改设置，所以本机路径之类的设置键备份进去也无妨，不用登记。
/// </remarks>
internal static class BackupDataPolicy
{

    /// <summary>
    /// 备份文件里记录备份信息（时间、版本、机器名等）的表，主库没有这张表。
    /// </summary>
    public const string InfoTable = "MoonwardBackupInfo";


    /// <summary>
    /// 备份时清空、还原时保留本机内容的表。
    /// </summary>
    private static readonly HashSet<string> LocalTables = new(StringComparer.OrdinalIgnoreCase)
    {
        // 米游社 / HoYoLAB 账号与角色，行里带 Cookie
        "GameRecordUser",
        "GameRecordRole",
        // 抽卡记录链接里的 authkey 大约一天就过期
        "GachaLogUrl",
        // 本机缓存：游戏信息、壁纸列表、签到奖励、时长总计、上次备份记录
        "KVT",
    };


    /// <summary>
    /// 凭证或本机状态，不进备份的设置键。
    /// </summary>
    private static readonly HashSet<string> LocalSettingKeys = new(StringComparer.Ordinal)
    {
        // 更新流程的状态：恢复旧值会再弹一次更新说明，或让已下载的更新对不上
        "LastAppVersion",
        "PendingSilentUpdateContent",
        "LastUpdateCheckTime",
        // ETag 对应本机已下载的千星奇域图鉴文件
        "GenshinBeyondGachaInfoSource",
        "GenshinBeyondGachaInfoETag",
        "GenshinBeyondGachaInfoLastCheckTime",
        // 定时提交的运行记录
        "ZZZGachaMetadataAutoPublishLastSuccessPeriod",
        "ZZZGachaMetadataAutoPublishLastRunTicks",
        "ZZZGachaMetadataAutoPublishLastRunMessage",
        "auto_record_refresh_errors",
        // 备份位置本身：还原后还要能找到刚才那份备份
        "BackupFolder",
    };


    /// <summary>
    /// 按前缀判断的本机设置键，含义同 <see cref="LocalSettingKeys"/>。
    /// </summary>
    private static readonly string[] LocalSettingPrefixes =
    [
        // 米游社设备指纹（HyperionDeviceId、HyperionDeviceFp 及其更新时间、种子等）
        "HyperionDevice",
        // 云游戏凭证，等同云游戏账号的登录态
        "cloud_game_combo_token_",
        // 签到失败后的冷却时间
        "auto_sign_in_last_failure_ticks_",
        // 活动日历通知的本机去重记录和点击批次
        "calendar_sent_",
        // 云游戏免费时长的当日领取记录：每天都会变，备份进去只会让「数据有变化」天天成立
        "cloud_game_free_time_claimed_date_",
        // 已下载的官方背景、版本海报的文件名与背景 ID 列表，文件只在本机缓存里
        "bg_",
        "version_poster_",
        "game_background_ids_",
        // 云备份的服务器、账号与上传记录（密码在 Windows 凭据里，不在数据库）
        "CloudBackup",
    ];


    /// <summary>
    /// 判断一张表在备份与还原时的处理方式。
    /// </summary>
    /// <param name="table">表名。</param>
    /// <returns>处理方式。</returns>
    public static BackupTableKind ClassifyTable(string table)
    {
        if (table.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)
            || table.EndsWith("_dg_tmp", StringComparison.OrdinalIgnoreCase)
            || table.Equals(InfoTable, StringComparison.OrdinalIgnoreCase))
        {
            return BackupTableKind.Ignored;
        }
        if (table.Equals("Setting", StringComparison.OrdinalIgnoreCase))
        {
            return BackupTableKind.Setting;
        }
        if (LocalTables.Contains(table))
        {
            return BackupTableKind.Local;
        }
        return BackupTableKind.Data;
    }



    /// <summary>
    /// 设置键是否会写进备份。还原不改设置，设置键只分进不进备份。
    /// </summary>
    /// <param name="key">设置键。</param>
    /// <returns>凭证与本机状态返回 false，其余返回 true。</returns>
    public static bool IsSettingBackedUp(string key)
    {
        return !LocalSettingKeys.Contains(key) && !StartsWithAny(key, LocalSettingPrefixes);
    }



    /// <summary>
    /// 键是否以任一前缀开头，且前缀后面还有内容。
    /// </summary>
    /// <param name="key">设置键。</param>
    /// <param name="prefixes">候选前缀。</param>
    /// <returns>匹配到时返回 true。</returns>
    private static bool StartsWithAny(string key, string[] prefixes)
    {
        foreach (string prefix in prefixes)
        {
            if (key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

}



/// <summary>
/// 表在备份与还原时的处理方式。
/// </summary>
internal enum BackupTableKind
{
    /// <summary>业务数据：原样备份；覆盖还原时整表替换。</summary>
    Data,

    /// <summary>设置表：备份时去掉凭证与本机状态的键（见 <see cref="BackupDataPolicy.IsSettingBackedUp"/>）；还原时不动本机的设置。</summary>
    Setting,

    /// <summary>凭证或本机缓存：备份时清空，还原时保留本机内容。</summary>
    Local,

    /// <summary>SQLite 内部表、迁移临时表、备份信息表：不参与。</summary>
    Ignored,
}

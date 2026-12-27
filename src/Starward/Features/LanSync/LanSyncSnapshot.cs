using Dapper;
using Microsoft.Data.Sqlite;
using Starward.Core.Gacha;
using Starward.Features.CustomGame;
using Starward.Features.Database;
using Starward.Features.Gacha;
using Starward.Features.PlayTime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.LanSync;


/// <summary>
/// 局域网同步的数据类别。
/// </summary>
[Flags]
public enum LanSyncCategories
{
    None = 0,

    /// <summary>抽卡记录。</summary>
    Gacha = 1,

    /// <summary>米游社 / HoYoLAB 工具箱数据（深渊、札记、月报等）。</summary>
    GameRecord = 2,

    /// <summary>游戏时长。</summary>
    PlayTime = 4,

    All = Gacha | GameRecord | PlayTime,
}



/// <summary>
/// 按类别统计的记录数：合并结果里是本机新增的行数，共享摘要里是本机可共享的行数。
/// </summary>
/// <param name="PlayTime">游戏时长按会话计。</param>
public readonly record struct LanSyncCounts(int Gacha, int GameRecord, int PlayTime)
{
    public int Total => Gacha + GameRecord + PlayTime;
}



/// <summary>
/// 同步快照：共享端把白名单表拷进一份独立的 SQLite 文件，请求端 ATTACH 后逐表只插入本机没有的行。
/// </summary>
/// <remarks>
/// 只拷白名单里的表，快照不含 Setting / KVT / 米游社账号表，Cookie 与设备指纹不会离开本机；
/// 设置里只有自定义游戏列表（id、名称、exe 路径）随元数据带过去，供对方把时长对应到它那边的同一个游戏。
/// 合并只做 INSERT，不 UPDATE、不 DELETE：本机已有的同一条记录保持原样，对方的数据也不受影响（改写时长归属改的是快照里的副本）。
/// 只有游戏时长例外：同一次游戏对方记得更完整时，把本机那条延长到对方的结束时间（见 <see cref="ReconcileSessions"/>）。
/// </remarks>
internal static class LanSyncSnapshot
{

    private const string SnapshotSchema = "snap";

    private const string MetaTable = "LanSyncMeta";


    /// <summary>
    /// 参与同步的表。
    /// </summary>
    /// <param name="Name">表名。</param>
    /// <param name="Category">所属类别。</param>
    /// <param name="MatchColumns">
    /// 为空时靠主键 / 唯一索引去重（INSERT OR IGNORE）。
    /// 自增 Id 的明细表在两台设备上 Id 对不上，改用这些列判断本机是否已有：
    /// 与刷新接口的增量逻辑一致，同一账号、月份、类型下以 Time 区分记录。
    /// </param>
    /// <param name="AutoIncrementId">Id 是本机自增列，不能跨设备复制。</param>
    /// <param name="ExcludeCondition">满足此 SQL 条件的行是本机派生数据，不导出、也不从对方快照合并。</param>
    /// <param name="BeforeMerge">合并该表前在同一事务里执行的清理。</param>
    /// <param name="IsBackupOnly">只在合并还原备份时带上，不发给其他设备，也不计入记录数。</param>
    private sealed record SyncTable(string Name, LanSyncCategories Category, string[]? MatchColumns = null, bool AutoIncrementId = false,
        string? ExcludeCondition = null, Action<SqliteConnection, SqliteTransaction>? BeforeMerge = null, bool IsBackupOnly = false);


    private static readonly SyncTable[] Tables =
    [
        new("GenshinGachaItem", LanSyncCategories.Gacha),
        new("StarRailGachaItem", LanSyncCategories.Gacha),
        // 官方统计补全的记录只对本机的真实记录成立，换台设备可能和对方的真实记录重复计数，由对方自己补全
        new("ZZZGachaItem", LanSyncCategories.Gacha, ExcludeCondition: ZZZGachaService.FillRecordSqlCondition, BeforeMerge: RemoveZZZFillRecordsInvalidatedBySnapshot),
        new("GenshinBeyondGachaItem", LanSyncCategories.Gacha),

        new("GenshinSpiralAbyssInfo", LanSyncCategories.GameRecord),
        new("GenshinImaginariumTheaterInfo", LanSyncCategories.GameRecord),
        new("GenshinStygianOnslaughtInfo", LanSyncCategories.GameRecord),
        new("GenshinTravelersDiaryMonthData", LanSyncCategories.GameRecord),
        new("GenshinTravelersDiaryAwardItem", LanSyncCategories.GameRecord, ["Uid", "Year", "Month", "Type", "Time"], AutoIncrementId: true),
        new("StarRailForgottenHallInfo", LanSyncCategories.GameRecord),
        new("StarRailPureFictionInfo", LanSyncCategories.GameRecord),
        new("StarRailApocalypticShadowInfo", LanSyncCategories.GameRecord),
        new("StarRailSimulatedUniverseRecord", LanSyncCategories.GameRecord),
        new("StarRailChallengePeakData", LanSyncCategories.GameRecord),
        new("StarRailTrailblazeCalendarMonthData", LanSyncCategories.GameRecord),
        new("StarRailTrailblazeCalendarDetailItem", LanSyncCategories.GameRecord, ["Uid", "Month", "Type", "Time"], AutoIncrementId: true),
        new("ZZZShiyuDefenseInfo", LanSyncCategories.GameRecord),
        new("ZZZDeadlyAssaultInfo", LanSyncCategories.GameRecord),
        new("ZZZInterKnotReportSummary", LanSyncCategories.GameRecord),
        new("ZZZInterKnotReportDetailItem", LanSyncCategories.GameRecord),

        // 心跳表 PlayTimeItem 本身不同步（主键只有时间戳，跨设备会互相覆盖）；其中已结束的会话在导出时折算进快照的这张表
        new("PlayTimeStats", LanSyncCategories.PlayTime, AutoIncrementId: true),
        // 硬件数据只对记录它的那台电脑有意义
        new("PlayTimeHardware", LanSyncCategories.PlayTime, IsBackupOnly: true),
    ];



    /// <summary>
    /// 快照等临时文件所在目录。
    /// </summary>
    private static string TempFolder => Path.Combine(Path.GetTempPath(), "Moonward", "LanSync");


    /// <summary>
    /// 生成一个不存在的临时文件路径。
    /// </summary>
    /// <param name="extension">扩展名（含点）。</param>
    public static string CreateTempFilePath(string extension)
    {
        Directory.CreateDirectory(TempFolder);
        return Path.Combine(TempFolder, $"{Guid.CreateVersion7():N}{extension}");
    }


    /// <summary>
    /// 删除临时文件，失败时忽略（文件在临时目录，系统会清理）。
    /// </summary>
    public static void DeleteTempFile(string? file)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            return;
        }
        foreach (string path in new[] { file, $"{file}-journal" })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch { }
        }
    }



    /// <summary>
    /// 把本机的白名单表导出到新的快照文件。
    /// </summary>
    /// <param name="file">快照路径，必须尚不存在（ATTACH 会新建）。</param>
    /// <param name="deviceName">写进快照元数据的设备名，仅供排查。</param>
    /// <param name="sourceDatabase">从这个库导出（还原备份时是备份副本），为空时导出本机主库。须已升级到当前版本。</param>
    public static void Export(string file, string deviceName, string? sourceDatabase = null)
    {
        // 不进连接池，关闭即释放快照文件，调用方随后要压缩并删除它
        using var con = sourceDatabase is null ? DatabaseService.CreateUnpooledConnection() : OpenUnpooled(sourceDatabase);
        con.Execute($"ATTACH DATABASE @file AS {SnapshotSchema};", new { file });
        // 延迟事务：主库只读，拿到跨表一致的读快照即可，不去抢主库的写锁
        using var transaction = con.BeginTransaction(deferred: true);
        foreach (SyncTable table in Tables)
        {
            if (table.IsBackupOnly && sourceDatabase is null)
            {
                continue;
            }
            if (TableExists(con, "main", table.Name, transaction))
            {
                string where = table.ExcludeCondition is null ? "" : $" WHERE NOT {table.ExcludeCondition}";
                con.Execute($"CREATE TABLE {SnapshotSchema}.{Quote(table.Name)} AS SELECT * FROM main.{Quote(table.Name)}{where};", transaction: transaction);
            }
        }
        if (TableExists(con, SnapshotSchema, "PlayTimeStats", transaction))
        {
            List<PlayTimeStats> sessions = GetUnarchivedSessions(con, transaction);
            con.Execute($"""
                INSERT INTO {SnapshotSchema}.PlayTimeStats (GameBiz, Pid, StartTime, EndTime, Interruption, Type)
                VALUES (@GameBiz, @Pid, @StartTime, @EndTime, @Interruption, @Type);
                """, sessions, transaction);
        }
        // 自定义游戏的 id 每台设备各不相同，带上列表供对方按 exe 路径把时长对应到同一个游戏
        string? customGames = GetSetting(con, nameof(AppConfig.CustomGames), transaction);
        string? removedCustomGames = GetSetting(con, nameof(AppConfig.RemovedCustomGames), transaction);
        con.Execute($"CREATE TABLE {SnapshotSchema}.{MetaTable} (Key TEXT NOT NULL PRIMARY KEY, Value TEXT);", transaction: transaction);
        var meta = new Dictionary<string, string?>
        {
            ["Protocol"] = LanSyncProtocol.Version.ToString(),
            ["AppVersion"] = AppConfig.AppVersion,
            ["DeviceName"] = deviceName,
            ["UserVersion"] = DatabaseService.CurrentUserVersion.ToString(),
            ["CreatedAt"] = DateTimeOffset.Now.ToString("O"),
            [nameof(AppConfig.CustomGames)] = customGames,
            [nameof(AppConfig.RemovedCustomGames)] = removedCustomGames,
        };
        con.Execute($"INSERT INTO {SnapshotSchema}.{MetaTable} (Key, Value) VALUES (@Key, @Value);", meta.Select(x => new { x.Key, x.Value }), transaction);
        transaction.Commit();
    }



    /// <summary>
    /// 心跳表 PlayTimeItem 里已经结束、但本机还没归档成会话的时长。
    /// 归档只在打开时长统计时发生，不补上的话，没打开过统计的设备只能同步出很少的时长。
    /// </summary>
    private static List<PlayTimeStats> GetUnarchivedSessions(SqliteConnection con, SqliteTransaction? transaction)
    {
        return PlayTimeStatsService.GetFinishedStats(GetHeartbeats(con, transaction));
    }



    /// <summary>
    /// 读取 main 库里还没归档的心跳，按时间升序。
    /// </summary>
    private static List<PlayTimeItemStruct> GetHeartbeats(SqliteConnection con, SqliteTransaction? transaction)
    {
        if (!TableExists(con, "main", "PlayTimeItem", transaction))
        {
            return [];
        }
        return con.Query<PlayTimeItemStruct>("SELECT TimeStamp, GameBiz, Pid, State FROM main.PlayTimeItem ORDER BY TimeStamp;", transaction: transaction).ToList();
    }



    /// <summary>
    /// 统计本机可共享的记录数。共享窗口展示它，让用户确认共享的是哪份数据。
    /// </summary>
    public static LanSyncCounts GetLocalSummary()
    {
        using var con = DatabaseService.CreateConnection();
        int gacha = 0, gameRecord = 0, playTime = 0;
        foreach (SyncTable table in Tables)
        {
            if (table.IsBackupOnly || !TableExists(con, "main", table.Name, null))
            {
                continue;
            }
            string where = table.ExcludeCondition is null ? "" : $" WHERE NOT {table.ExcludeCondition}";
            int count = con.QueryFirst<int>($"SELECT COUNT(*) FROM main.{Quote(table.Name)}{where};");
            switch (table.Category)
            {
                case LanSyncCategories.Gacha:
                    gacha += count;
                    break;
                case LanSyncCategories.GameRecord:
                    gameRecord += count;
                    break;
                case LanSyncCategories.PlayTime:
                    playTime += count;
                    break;
            }
        }
        playTime += GetUnarchivedSessions(con, null).Count;
        return new LanSyncCounts(gacha, gameRecord, playTime);
    }



    /// <summary>
    /// 把快照里本机没有的记录插入本机，全部在一个事务里完成。
    /// </summary>
    /// <param name="file">已解压并校验过的快照文件。</param>
    /// <param name="categories">要合并的类别。</param>
    /// <param name="localCustomGames">本机的 <c>CustomGames</c>，合并时长时用来对照对方的自定义游戏。</param>
    /// <param name="localRemovedCustomGames">本机的 <c>RemovedCustomGames</c>。</param>
    /// <param name="playTimeBizs">快照里出现过的时长 GameBiz（已换成本机的自定义游戏 id），调用方据此重算缓存的总时长。</param>
    /// <param name="removedCustomGames">需要改写时为新的 <c>RemovedCustomGames</c>，由调用方保存；不用改时为 null。</param>
    /// <returns>各类别新增的行数，游戏时长还包括按快照延长的会话。</returns>
    /// <exception cref="LanSyncException">文件不是 Moonward 快照。</exception>
    public static LanSyncCounts Merge(string file, LanSyncCategories categories, string? localCustomGames, string? localRemovedCustomGames, out List<string> playTimeBizs, out string? removedCustomGames)
    {
        playTimeBizs = [];
        removedCustomGames = null;
        // 不进连接池，关闭即释放附加的快照文件
        using var con = DatabaseService.CreateUnpooledConnection();
        con.Execute($"ATTACH DATABASE @file AS {SnapshotSchema};", new { file });
        if (!TableExists(con, SnapshotSchema, MetaTable, null))
        {
            throw new LanSyncException(LanSyncErrorKind.Failed, "The received file is not a Moonward snapshot.");
        }

        int gacha = 0, gameRecord = 0, playTime = 0;
        using var transaction = con.BeginTransaction();
        if (categories.HasFlag(LanSyncCategories.PlayTime) && TableExists(con, SnapshotSchema, "PlayTimeStats", transaction))
        {
            // 对方的自定义游戏 id 与本机不同：同一个 exe 的时长先在快照里改记到本机的 id 下，再按常规合并；旧版快照没带列表时不处理
            CustomGameMergePlan plan = CustomGameMerge.Plan(localCustomGames, localRemovedCustomGames,
                                                            GetMeta(con, nameof(AppConfig.CustomGames), transaction),
                                                            GetMeta(con, nameof(AppConfig.RemovedCustomGames), transaction));
            bool hasHardware = TableExists(con, SnapshotSchema, "PlayTimeHardware", transaction);
            foreach ((string from, string to) in plan.GameBizMap)
            {
                con.Execute($"UPDATE {SnapshotSchema}.PlayTimeStats SET GameBiz = @to WHERE GameBiz = @from;", new { from, to }, transaction);
                if (hasHardware)
                {
                    con.Execute($"UPDATE {SnapshotSchema}.PlayTimeHardware SET GameBiz = @to WHERE GameBiz = @from;", new { from, to }, transaction);
                }
            }
            removedCustomGames = plan.RemovedCustomGames;
            // 要在时长归属改好之后：本机的自定义游戏用的是本机的 id
            playTime += ReconcileSessions(con, transaction);
        }
        foreach (SyncTable table in Tables)
        {
            if (!categories.HasFlag(table.Category))
            {
                continue;
            }
            int added = MergeTable(con, table, transaction);
            if (table.IsBackupOnly)
            {
                continue;
            }
            switch (table.Category)
            {
                case LanSyncCategories.Gacha:
                    gacha += added;
                    break;
                case LanSyncCategories.GameRecord:
                    gameRecord += added;
                    break;
                case LanSyncCategories.PlayTime:
                    playTime += added;
                    break;
            }
        }
        if (categories.HasFlag(LanSyncCategories.PlayTime) && TableExists(con, SnapshotSchema, "PlayTimeStats", transaction))
        {
            playTimeBizs = con.Query<string>($"SELECT DISTINCT GameBiz FROM {SnapshotSchema}.PlayTimeStats WHERE GameBiz IS NOT NULL;", transaction: transaction).ToList();
        }
        transaction.Commit();
        return new LanSyncCounts(gacha, gameRecord, playTime);
    }



    /// <summary>
    /// 合并时长之前，处理两边都有的同一次游戏。总时长是会话表与心跳表相加，本机还是心跳的那次再插一条会话就会算两遍；
    /// 而做备份时游戏还在运行的话，备份里只有前半段。
    /// </summary>
    /// <param name="con">已附加快照的连接。</param>
    /// <param name="transaction">合并所在事务。</param>
    /// <returns>按快照延长的本机会话数。</returns>
    private static int ReconcileSessions(SqliteConnection con, SqliteTransaction transaction)
    {
        // 已经定型的心跳先归档，之后靠唯一索引去重
        PlayTimeStatsService.ArchiveSessions(con, transaction, PlayTimeStatsService.GetFinishedStats(GetHeartbeats(con, transaction)));
        // 剩下的是近一天内的，可能还在记录，不能归档；快照里同一次游戏的结束时间只会更早，以本机的为准
        con.Execute($"DELETE FROM {SnapshotSchema}.PlayTimeStats WHERE GameBiz = @GameBiz AND StartTime = @StartTime AND Pid = @Pid;",
            PlayTimeStatsService.GetPlayTimeStats(GetHeartbeats(con, transaction)), transaction);
        // 延长后不能盖到同一进程的下一段（中间是睡眠空档），否则又会重复计时
        return con.Execute($"""
            UPDATE main.PlayTimeStats AS m SET EndTime = s.EndTime, Interruption = s.Interruption
            FROM {SnapshotSchema}.PlayTimeStats AS s
            WHERE m.GameBiz = s.GameBiz AND m.StartTime = s.StartTime AND m.Pid = s.Pid AND m.EndTime < s.EndTime
              AND NOT EXISTS (SELECT 1 FROM main.PlayTimeStats AS x WHERE x.GameBiz = m.GameBiz AND x.Pid = m.Pid AND x.StartTime > m.StartTime AND x.StartTime <= s.EndTime);
            """, transaction: transaction);
    }



    /// <summary>
    /// 把一张表里本机没有的行插入本机。
    /// </summary>
    /// <returns>新增的行数；两边任一缺表，或对方缺少本机的必填列时为 0。</returns>
    private static int MergeTable(SqliteConnection con, SyncTable table, SqliteTransaction transaction)
    {
        List<TableColumn> localColumns = GetColumns(con, "main", table.Name, transaction);
        List<TableColumn> snapshotColumns = GetColumns(con, SnapshotSchema, table.Name, transaction);
        if (localColumns.Count == 0 || snapshotColumns.Count == 0)
        {
            return 0;
        }

        var snapshotNames = snapshotColumns.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var columns = new List<string>();
        foreach (TableColumn column in localColumns)
        {
            if (table.AutoIncrementId && string.Equals(column.Name, "Id", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (snapshotNames.Contains(column.Name))
            {
                columns.Add(column.Name);
            }
            else if (column.IsNotNull != 0 && column.DefaultValue is null)
            {
                // 对方库版本较旧、缺少本机的必填列：整表跳过，不拿猜的值填进去
                return 0;
            }
        }
        if (table.MatchColumns is not null && !table.MatchColumns.All(x => columns.Contains(x, StringComparer.OrdinalIgnoreCase)))
        {
            return 0;
        }

        table.BeforeMerge?.Invoke(con, transaction);
        string target = $"main.{Quote(table.Name)}";
        // 旧版本导出的快照可能还带着对方的派生数据，合并时再筛一次
        string source = table.ExcludeCondition is null
            ? $"{SnapshotSchema}.{Quote(table.Name)}"
            : $"(SELECT * FROM {SnapshotSchema}.{Quote(table.Name)} WHERE NOT {table.ExcludeCondition})";
        string columnList = string.Join(", ", columns.Select(Quote));
        string sql;
        if (table.MatchColumns is null)
        {
            sql = $"INSERT OR IGNORE INTO {target} ({columnList}) SELECT {columnList} FROM {source};";
        }
        else
        {
            string selectList = string.Join(", ", columns.Select(x => $"s.{Quote(x)}"));
            string match = string.Join(" AND ", table.MatchColumns.Select(x => $"m.{Quote(x)} IS s.{Quote(x)}"));
            // SELECT 读到目标表时，SQLite 会先把结果算完再插入，所以快照里同一时间的多条记录会一起插入，不会被刚插入的第一条挡住
            sql = $"INSERT INTO {target} ({columnList}) SELECT {selectList} FROM {source} AS s WHERE NOT EXISTS (SELECT 1 FROM {target} AS m WHERE {match});";
        }
        return con.Execute(sql, transaction: transaction);
    }



    /// <summary>
    /// 合并绝区零记录前：快照里的真实记录若插进了本机某频段已补全的历史，删掉该频段的补全记录，避免重复计数（与同步、导入一致）。
    /// </summary>
    /// <param name="con">已附加快照的连接；未加 schema 的表名解析到本机主库。</param>
    /// <param name="transaction">合并所在事务。</param>
    private static void RemoveZZZFillRecordsInvalidatedBySnapshot(SqliteConnection con, SqliteTransaction transaction)
    {
        if (!TableExists(con, SnapshotSchema, "ZZZGachaItem", transaction))
        {
            return;
        }
        List<GachaLogItem> incoming = con.Query<GachaLogItem>(
            $"SELECT Uid, Id, GachaType, Count FROM {SnapshotSchema}.ZZZGachaItem WHERE NOT {ZZZGachaService.FillRecordSqlCondition};",
            transaction: transaction).ToList();
        ZZZGachaService.RemoveFillRecordsInvalidatedBy(con, transaction, incoming);
    }


    /// <summary>
    /// 打开指定库文件的非池化连接。不能只读打开：ATTACH 的快照沿用主连接的打开方式，只读就建不了表。
    /// </summary>
    /// <exception cref="FileNotFoundException">文件不存在。连接会新建一个空库，不先检查就会当成「没有可合并的记录」。</exception>
    private static SqliteConnection OpenUnpooled(string file)
    {
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"Database copy not found: {file}", file);
        }
        var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        con.Open();
        return con;
    }



    private sealed class TableColumn
    {
        public string Name { get; set; } = "";

        public long IsNotNull { get; set; }

        public string? DefaultValue { get; set; }
    }


    private static List<TableColumn> GetColumns(SqliteConnection con, string schema, string table, SqliteTransaction? transaction)
    {
        // NOTNULL 是 SQLite 关键字，列名与别名都不能裸写
        return con.Query<TableColumn>("""SELECT name AS Name, "notnull" AS IsNotNull, dflt_value AS DefaultValue FROM pragma_table_info(@table, @schema);""", new { table, schema }, transaction).ToList();
    }


    /// <summary>
    /// 读导出源库（main）的一项设置。
    /// </summary>
    /// <returns>没有 Setting 表或没有这一项时为 null。</returns>
    private static string? GetSetting(SqliteConnection con, string key, SqliteTransaction? transaction)
    {
        if (!TableExists(con, "main", "Setting", transaction))
        {
            return null;
        }
        return con.QueryFirstOrDefault<string?>("SELECT Value FROM main.Setting WHERE Key = @key;", new { key }, transaction);
    }


    /// <summary>
    /// 读快照元数据的一项。
    /// </summary>
    /// <returns>旧版快照没有这一项时为 null。</returns>
    private static string? GetMeta(SqliteConnection con, string key, SqliteTransaction? transaction)
    {
        return con.QueryFirstOrDefault<string?>($"SELECT Value FROM {SnapshotSchema}.{MetaTable} WHERE Key = @key;", new { key }, transaction);
    }


    private static bool TableExists(SqliteConnection con, string schema, string table, SqliteTransaction? transaction)
    {
        return con.QueryFirstOrDefault<int>($"SELECT COUNT(*) FROM {schema}.sqlite_master WHERE type = 'table' AND name = @table;", new { table }, transaction) > 0;
    }


    private static string Quote(string identifier)
    {
        return $"\"{identifier.Replace("\"", "\"\"")}\"";
    }

}

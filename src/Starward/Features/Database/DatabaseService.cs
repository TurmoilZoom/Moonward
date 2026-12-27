using Dapper;
using Microsoft.Data.Sqlite;
using Starward.RPC;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Starward.Features.Database;

internal static class DatabaseService
{


    private static string _databasePath;


    private static string _connectionString;


    private static Lock _lock = new();


    /// <summary>等待其他进程升级数据库的上限。持锁的进程要先备份整个库，库大时需要几十秒。</summary>
    private static readonly TimeSpan UpgradeLockTimeout = TimeSpan.FromMinutes(2);


    static DatabaseService()
    {
        SqlMapper.AddTypeHandler(new DapperSqlMapper.DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.TravelersDiaryPrimogemsMonthGroupStatsListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.TrailblazeCalendarMonthDataGroupByListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.StringListHandler());
        SqlMapper.AddTypeHandler(new DapperSqlMapper.GameBizHandler());
        // 连接池只在 AppDomain.ProcessExit 时自己关闭，ExitImmediately 不触发它。
        // 不关的话 WAL 合并不回主库，旁边留下 -wal 文件，用户只拷走 .db 时会缺少最近的记录
        ProcessExitHelper.Exiting += SqliteConnection.ClearAllPools;
    }




    public static SqliteConnection CreateConnection()
    {
        var con = new SqliteConnection(_connectionString);
        con.Open();
        return con;
    }


    /// <summary>
    /// 创建不进连接池的连接。需要 ATTACH 其他库时用它：池化连接会带着附加库被别处复用，关闭时也不会真正释放附加的文件。
    /// </summary>
    /// <returns>已打开的连接，关闭即释放全部附加库。</returns>
    public static SqliteConnection CreateUnpooledConnection()
    {
        var con = new SqliteConnection($"{_connectionString}Pooling=False;");
        con.Open();
        return con;
    }



    public static void SetDatabase(string folder)
    {
        if (Directory.Exists(folder))
        {
            _databasePath = Path.GetFullPath(Path.Combine(folder, "StarwardDatabase.db"));
            _connectionString = $"DataSource={_databasePath};";
            InitializeDatabase();
        }
    }



    private static void InitializeDatabase()
    {
        lock (_lock)
        {
            using var con = CreateConnection();
            // 已是最新版本时不碰锁文件，正常启动没有额外开销
            if (con.QueryFirstOrDefault<int>("PRAGMA USER_VERSION;") < DatabaseSqls.Count)
            {
                UpgradeDatabase(con);
            }
            // 从 Starward 导入曾只把 Cookie 置空而留下账号行；无凭据的角色不能当已登录。
            PurgeGameRecordAccountsWithoutCookie(con);
        }
    }


    /// <summary>
    /// 建库或升级主库，同一时刻只有一个进程执行。
    /// 主程序、游戏时长与 RPC 子进程可能同时启动；脚本各自提交并写死版本号，落后的进程会把 USER_VERSION 改小，之后每次启动都会重复执行脚本而报错。
    /// </summary>
    /// <param name="con">主库的连接。</param>
    private static void UpgradeDatabase(SqliteConnection con)
    {
        using FileStream upgradeLock = AcquireUpgradeLock();
        // 等锁期间别的进程可能已经升级完，版本号必须在持锁后重新读
        int version = con.QueryFirstOrDefault<int>("PRAGMA USER_VERSION;");
        if (version == 0)
        {
            con.Execute("PRAGMA JOURNAL_MODE = WAL;");
        }
        else if (version < DatabaseSqls.Count)
        {
            BackupBeforeUpgrade();
        }
        MigrateSchema(con);
    }


    /// <summary>
    /// 独占打开数据库旁边的锁文件，被别的进程占用时等待。关闭即释放并删除；持锁进程被结束时由系统关闭，不会留下死锁。
    /// </summary>
    /// <remarks>不用命名 Mutex：以管理员身份运行的 RPC 子进程建的 Mutex，普通权限的进程可能无权打开；锁文件的权限随数据目录继承。</remarks>
    /// <returns>锁文件的流，释放即解锁。</returns>
    /// <exception cref="IOException">等待超过 <see cref="UpgradeLockTimeout"/>，或无法创建锁文件。</exception>
    /// <exception cref="UnauthorizedAccessException">没有数据目录的写入权限。</exception>
    private static FileStream AcquireUpgradeLock()
    {
        const int ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);
        string path = $"{_databasePath}-upgrade.lock";
        long start = Stopwatch.GetTimestamp();
        long lastHeld = start;
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException ex) when (ex.HResult == ERROR_SHARING_VIOLATION && Stopwatch.GetElapsedTime(start) < UpgradeLockTimeout)
            {
                lastHeld = Stopwatch.GetTimestamp();
            }
            // 上一个进程解锁的瞬间文件正在删除，这时打开报的是拒绝访问；真的没有权限时不久等
            catch (UnauthorizedAccessException) when (Stopwatch.GetElapsedTime(lastHeld) < TimeSpan.FromSeconds(5)) { }
            Thread.Sleep(50);
        }
    }


    /// <summary>
    /// 把库升级到当前版本：从 USER_VERSION 往后逐个执行 <see cref="DatabaseSqls"/>。主库与还原用的备份副本共用。
    /// </summary>
    /// <param name="con">要升级的库的连接。</param>
    internal static void MigrateSchema(SqliteConnection con)
    {
        int version = con.QueryFirstOrDefault<int>("PRAGMA USER_VERSION;");
        // 不能只按 USER_VERSION Skip：Starward 与 Moonward 在 v18 之后编号分叉，
        // 导入后的库会被拉回共同祖先再跑本列表。已存在的等价变更（如 ExtraStarNum）要跳过对应脚本。
        for (int i = version; i < DatabaseSqls.Count; i++)
        {
            int next = i + 1;
            if (IsMigrationAlreadySatisfied(con, next))
            {
                con.Execute($"PRAGMA USER_VERSION = {next};");
                continue;
            }
            con.Execute(DatabaseSqls[i]);
        }
    }


    /// <summary>
    /// 执行新的迁移脚本前先备份一次，脚本出问题时还能还原。失败不影响启动。
    /// </summary>
    private static void BackupBeforeUpgrade()
    {
        try
        {
            DatabaseBackupService.CreateBackup(BackupKind.BeforeUpgrade);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }


    /// <summary>
    /// 目标版本对应的 schema 是否已经存在。
    /// 用于从 Starward 导入后跳过编号冲突但语义相同的脚本（v20 ExtraStarNum、v22 PlayTimeStats）。
    /// 以后若再与上游撞号，在此按表/列探测追加，不要改已发布的 <c>Sql_vN</c> 文本。
    /// </summary>
    private static bool IsMigrationAlreadySatisfied(SqliteConnection con, int targetVersion)
    {
        return targetVersion switch
        {
            20 => ColumnExists(con, "StarRailForgottenHallInfo", "ExtraStarNum"),
            // 上游 v21 已建好同名表并做过 bilibili 合并，重复执行无意义
            22 => TableExists(con, "PlayTimeStats"),
            _ => false,
        };
    }


    private static bool ColumnExists(SqliteConnection con, string table, string column)
    {
        return con.QueryFirstOrDefault<int>(
            $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = @column COLLATE NOCASE;",
            new { column }) > 0;
    }


    private static bool TableExists(SqliteConnection con, string table)
    {
        return con.QueryFirstOrDefault<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @table;",
            new { table }) > 0;
    }


    /// <summary>
    /// 删除 Cookie 为空的米游社 / HoYoLAB 账号与角色，避免工具箱显示已登录但请求时写入空 Cookie 头。
    /// </summary>
    private static void PurgeGameRecordAccountsWithoutCookie(SqliteConnection con)
    {
        if (TableExists(con, "GameRecordRole"))
        {
            con.Execute("DELETE FROM GameRecordRole WHERE Cookie IS NULL OR TRIM(Cookie) = '';");
        }
        if (TableExists(con, "GameRecordUser"))
        {
            con.Execute("DELETE FROM GameRecordUser WHERE Cookie IS NULL OR TRIM(Cookie) = '';");
        }
    }



    private class KVT
    {

        public KVT() { }


        public KVT(string key, string value, DateTime time)
        {
            Key = key;
            Value = value;
            Time = time;
        }

        public string Key { get; set; }

        public string Value { get; set; }

        public DateTime Time { get; set; }
    }





    public static T? GetValue<T>(string key, out DateTime time, T? defaultValue = default)
    {
        time = DateTime.MinValue;
        try
        {
            using var con = CreateConnection();
            var kvt = con.QueryFirstOrDefault<KVT>("SELECT * FROM KVT WHERE Key = @key LIMIT 1;", new { key });
            if (kvt != null)
            {
                time = kvt.Time;
                var converter = TypeDescriptor.GetConverter(typeof(T));
                if (converter == null)
                {
                    return defaultValue;
                }
                return (T?)converter.ConvertFromString(kvt.Value);
            }
            else
            {
                return defaultValue;
            }
        }
        catch
        {
            return defaultValue;
        }
    }



    public static bool TryGetValue<T>(string key, out T? result, out DateTime time, T? defaultValue = default)
    {
        result = defaultValue;
        time = DateTime.MinValue;
        try
        {
            using var con = CreateConnection();
            var kvt = con.QueryFirstOrDefault<KVT>("SELECT * FROM KVT WHERE Key = @key LIMIT 1;", new { key });
            if (kvt != null)
            {
                time = kvt.Time;
                var converter = TypeDescriptor.GetConverter(typeof(T));
                if (converter == null)
                {
                    return false;
                }
                result = (T?)converter.ConvertFromString(kvt.Value);
                return true;
            }
            else
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }



    public static void SetValue<T>(string key, T value, DateTime? time = null)
    {
        try
        {
            using var con = CreateConnection();
            con.Execute("INSERT OR REPLACE INTO KVT (Key, Value, Time) VALUES (@Key, @Value, @Time);", new KVT(key, value?.ToString() ?? "", time ?? DateTime.Now));

        }
        catch { }
    }





    #region Database Structure


    /// <summary>当前 Moonward 库的目标 USER_VERSION（<see cref="DatabaseSqls"/> 条数）。</summary>
    internal static int CurrentUserVersion => DatabaseSqls.Count;


    private static readonly List<string> DatabaseSqls =
    [
        Sql_v1,
        Sql_v2,
        Sql_v3,
        Sql_v4,
        Sql_v5,
        Sql_v6,
        Sql_v7,
        Sql_v8,
        Sql_v9,
        Sql_v10,
        Sql_v11,
        Sql_v12,
        Sql_v13,
        Sql_v14,
        Sql_v15,
        Sql_v16,
        Sql_v17,
        Sql_v18,
        Sql_v19,
        Sql_v20,
        Sql_v21,
        Sql_v22,
        Sql_v23,
    ];


    private const string Sql_v1 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS KVT
        (
            Key   TEXT NOT NULL PRIMARY KEY,
            Value TEXT NOT NULL,
            Time  TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS GameAccount
        (
            SHA256  TEXT    NOT NULL PRIMARY KEY,
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        CREATE TABLE IF NOT EXISTS GachaLogUrl
        (
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Url     TEXT    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (GameBiz, Uid)
        );

        CREATE TABLE IF NOT EXISTS GenshinGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_Id ON GenshinGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_RankType ON GenshinGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_GachaType ON GenshinGachaItem (GachaType);

        CREATE TABLE IF NOT EXISTS StarRailGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            GachaId   INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_Id ON StarRailGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_RankType ON StarRailGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_GachaType ON StarRailGachaItem (GachaType);

        PRAGMA USER_VERSION = 1;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v2 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS PlayTimeItem
        (
            TimeStamp INTEGER PRIMARY KEY,
            GameBiz   INTEGER NOT NULL,
            Pid       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            CursorPos INTEGER NOT NULL,
            Message   TEXT
        );
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_GameBiz ON PlayTimeItem(GameBiz);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_Pid ON PlayTimeItem(Pid);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_State ON PlayTimeItem(State);

        PRAGMA USER_VERSION = 2;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v3 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GameAccount_dg_tmp
        (
            SHA256  TEXT    NOT NULL,
            GameBiz INTEGER NOT NULL,
            Uid     INTEGER NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (SHA256, GameBiz)
        );

        INSERT INTO GameAccount_dg_tmp(SHA256, GameBiz, Uid, Name, Value, Time)
        SELECT SHA256, GameBiz, Uid, Name, Value, Time
        FROM GameAccount;

        DROP TABLE IF EXISTS GameAccount;
        ALTER TABLE GameAccount_dg_tmp RENAME TO GameAccount;
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        PRAGMA USER_VERSION = 3;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v4 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS Setting
        (
            Key   TEXT NOT NULL PRIMARY KEY,
            Value TEXT
        );

        CREATE TABLE IF NOT EXISTS GameRecordUser
        (
            Uid       INTEGER NOT NULL,
            IsHoyolab INTEGER NOT NULL,
            Nickname  TEXT,
            Avatar    TEXT,
            Introduce TEXT,
            Gender    INTEGER NOT NULL,
            AvatarUrl TEXT,
            Pendant   TEXT,
            Cookie    TEXT,
            PRIMARY KEY (Uid, IsHoyolab)
        );

        CREATE TABLE IF NOT EXISTS GameRecordRole
        (
            Uid        INTEGER NOT NULL,
            GameBiz    TEXT    NOT NULL,
            Nickname   TEXT,
            Level      INTEGER NOT NULL,
            Region     TEXT    NOT NULL,
            RegionName TEXT,
            Cookie     TEXT,
            PRIMARY KEY (Uid, GameBiz)
        );
        CREATE INDEX IF NOT EXISTS IX_GameRecordRole_GameBiz ON GameRecordRole (GameBiz);

        CREATE TABLE IF NOT EXISTS SpiralAbyssInfo
        (
            Uid              INTEGER NOT NULL,
            ScheduleId       INTEGER NOT NULL,
            StartTime        TEXT    NOT NULL,
            EndTime          TEXT    NOT NULL,
            TotalBattleCount INTEGER NOT NULL,
            TotalWinCount    INTEGER NOT NULL,
            MaxFloor         TEXT,
            TotalStar        INTEGER NOT NULL,
            Value            TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_SpiralAbyssInfo_ScheduleId ON SpiralAbyssInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS TravelersDiaryMonthData
        (
            Uid                   INTEGER NOT NULL,
            Year                  INTEGER NOT NULL,
            Month                 INTEGER NOT NULL,
            CurrentPrimogems      INTEGER NOT NULL,
            CurrentMora           INTEGER NOT NULL,
            LastPrimogems         INTEGER NOT NULL,
            LastMora              INTEGER NOT NULL,
            CurrentPrimogemsLevel INTEGER NOT NULL,
            PrimogemsChangeRate   INTEGER NOT NULL,
            MoraChangeRate        INTEGER NOT NULL,
            PrimogemsGroupBy      TEXT    NOT NULL,
            PRIMARY KEY (Uid, Year, Month)
        );

        CREATE TABLE IF NOT EXISTS TravelersDiaryAwardItem
        (
            Id         INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid        INTEGER NOT NULL,
            Year       INTEGER NOT NULL,
            Month      INTEGER NOT NULL,
            Type       INTEGER NOT NULL,
            ActionId   INTEGER NOT NULL,
            ActionName TEXT,
            Time       TEXT    NOT NULL,
            Number     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Uid_Year_Month ON TravelersDiaryAwardItem (Uid, Year, Month);
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Type ON TravelersDiaryAwardItem (Type);
        CREATE INDEX IF NOT EXISTS IX_TravelersDiaryAwardItem_Time ON TravelersDiaryAwardItem (Time);

        CREATE TABLE IF NOT EXISTS ForgottenHallInfo
        (
            Uid        INTEGER NOT NULL,
            ScheduleId INTEGER NOT NULL,
            BeginTime  TEXT    NOT NULL,
            EndTime    TEXT    NOT NULL,
            StarNum    INTEGER NOT NULL,
            MaxFloor   TEXT,
            BattleNum  INTEGER NOT NULL,
            HasData    INTEGER NOT NULL,
            Value      TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ForgottenHallInfo_ScheduleId ON ForgottenHallInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS SimulatedUniverseRecord
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            FinishCount   INTEGER NOT NULL,
            ScheduleBegin TEXT    NOT NULL,
            ScheduleEnd   TEXT    NOT NULL,
            HasData       INTEGER NOT NULL,
            Value         TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_SimulatedUniverseRecord_ScheduleId ON SimulatedUniverseRecord (ScheduleId);

        CREATE TABLE IF NOT EXISTS TrailblazeCalendarMonthData
        (
            Uid              INTEGER NOT NULL,
            Month            TEXT    NOT NULL,
            CurrentHcoin     INTEGER NOT NULL,
            CurrentRailsPass INTEGER NOT NULL,
            LastHcoin        INTEGER NOT NULL,
            LastRailsPass    INTEGER NOT NULL,
            HcoinRate        INTEGER NOT NULL,
            RailsRate        INTEGER NOT NULL,
            GroupBy          TEXT    NOT NULL,
            PRIMARY KEY (Uid, Month)
        );

        CREATE TABLE IF NOT EXISTS TrailblazeCalendarDetailItem
        (
            Id         INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid        INTEGER NOT NULL,
            Month      TEXT    NOT NULL,
            Type       INTEGER NOT NULL,
            Action     TEXT    NOT NULL,
            ActionName TEXT    NOT NULL,
            Time       TEXT    NOT NULL,
            Number     INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Uid_Month ON TrailblazeCalendarDetailItem (Uid, Month);
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Type ON TrailblazeCalendarDetailItem (Type);
        CREATE INDEX IF NOT EXISTS IX_TrailblazeCalendarDetailItem_Time ON TrailblazeCalendarDetailItem (Time);

        PRAGMA USER_VERSION = 4;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v5 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinGachaInfo
        (
            Id          INTEGER NOT NULL PRIMARY KEY,
            Name        TEXT,
            Icon        TEXT,
            Element     INTEGER NOT NULL,
            Level       INTEGER NOT NULL,
            CatId       INTEGER NOT NULL,
            WeaponCatId INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaInfo_Name ON GenshinGachaInfo (Name);

        CREATE TABLE IF NOT EXISTS StarRailGachaInfo
        (
            ItemId         INTEGER NOT NULL PRIMARY KEY,
            ItemName       TEXT,
            IconUrl        TEXT,
            DamageType     INTEGER NOT NULL,
            Rarity         INTEGER NOT NULL,
            AvatarBaseType INTEGER NOT NULL,
            WikiUrl        TEXT,
            IsSystem       INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaInfo_Name ON StarRailGachaInfo (ItemName);

        PRAGMA USER_VERSION = 5;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v6 = """
        BEGIN TRANSACTION;

        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_Name ON GenshinGachaItem (Name);
        CREATE INDEX IF NOT EXISTS IX_GenshinGachaItem_ItemId ON GenshinGachaItem (ItemId);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_Name ON StarRailGachaItem (Name);
        CREATE INDEX IF NOT EXISTS IX_StarRailGachaItem_ItemId ON StarRailGachaItem (ItemId);

        PRAGMA USER_VERSION = 6;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v7 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinQueryItem
        (
            Uid      INTEGER NOT NULL,
            Id       INTEGER NOT NULL,
            AddNum   INTEGER NOT NULL,
            Reason   TEXT,
            DateTime TEXT,
            Type     INTEGER NOT NULL,
            Icon     TEXT,
            Level    INTEGER NOT NULL,
            Quality  INTEGER NOT NULL,
            Name     TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Id ON GenshinQueryItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_AddNum ON GenshinQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Reason ON GenshinQueryItem (Reason);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_DateTime ON GenshinQueryItem (DateTime);
        CREATE INDEX IF NOT EXISTS IX_GenshinQueryItem_Type ON GenshinQueryItem (Type);

        CREATE TABLE IF NOT EXISTS StarRailQueryItem
        (
            Id              INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Uid             INTEGER NOT NULL,
            Type            INTEGER NOT NULL,
            Action          TEXT,
            AddNum          INTEGER NOT NULL,
            Time            TEXT,
            RelicName       TEXT,
            RelicLevel      INTEGER NOT NULL,
            RelicRarity     INTEGER NOT NULL,
            EquipmentName   TEXT,
            EquipmentLevel  INTEGER NOT NULL,
            EquipmentRarity INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Uid ON StarRailQueryItem (Uid);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Type ON StarRailQueryItem (Type);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Action ON StarRailQueryItem (Action);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_AddNum ON StarRailQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_StarRailQueryItem_Time ON StarRailQueryItem (Time);

        PRAGMA USER_VERSION = 7;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v8 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS PureFictionInfo
        (
            Uid        INTEGER NOT NULL,
            ScheduleId INTEGER NOT NULL,
            BeginTime  TEXT    NOT NULL,
            EndTime    TEXT    NOT NULL,
            StarNum    INTEGER NOT NULL,
            MaxFloor   TEXT,
            BattleNum  INTEGER NOT NULL,
            HasData    INTEGER NOT NULL,
            Value      TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_PureFictionInfo_ScheduleId ON PureFictionInfo (ScheduleId);

        PRAGMA USER_VERSION = 8;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v9 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ZZZGachaItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            Name      TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            ItemId    INTEGER NOT NULL,
            ItemType  TEXT    NOT NULL,
            RankType  INTEGER NOT NULL,
            GachaType INTEGER NOT NULL,
            Count     INTEGER NOT NULL,
            Lang      TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_Id ON ZZZGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_RankType ON ZZZGachaItem (RankType);
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaItem_GachaType ON ZZZGachaItem (GachaType);

        CREATE TABLE IF NOT EXISTS ApocalypticShadowInfo
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            BeginTime     TEXT    NOT NULL,
            EndTime       TEXT    NOT NULL,
            UpperBossIcon TEXT    NOT NULL,
            LowerBossIcon TEXT    NOT NULL,
            StarNum       INTEGER NOT NULL,
            MaxFloor      TEXT,
            BattleNum     INTEGER NOT NULL,
            HasData       INTEGER NOT NULL,
            Value         TEXT    NOT NULL,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ApocalypticShadowInfo_ScheduleId ON ApocalypticShadowInfo (ScheduleId);

        PRAGMA USER_VERSION = 9;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v10 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ZZZQueryItem
        (
            Id           INTEGER NOT NULL,
            Uid          INTEGER NOT NULL,
            Type         INTEGER NOT NULL,
            Reason       TEXT,
            AddNum       INTEGER NOT NULL,
            DateTime     TEXT,
            EquipName    TEXT,
            EquipRarity  INTEGER NOT NULL,
            EquipLevel   INTEGER NOT NULL,
            WeaponName   TEXT,
            WeaponRarity INTEGER NOT NULL,
            WeaponLevel  INTEGER NOT NULL,
            ClientIp     TEXT,
            ActionName   TEXT,
            CardType     INTEGER NOT NULL,
            ItemName     TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Id ON ZZZQueryItem (Id);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Type ON ZZZQueryItem (Type);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_Reason ON ZZZQueryItem (Reason);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_AddNum ON ZZZQueryItem (AddNum);
        CREATE INDEX IF NOT EXISTS IX_ZZZQueryItem_DateTime ON ZZZQueryItem (DateTime);

        CREATE TABLE IF NOT EXISTS ImaginariumTheaterInfo
        (
            Uid          INTEGER NOT NULL,
            ScheduleId   INTEGER NOT NULL,
            StartTime    TEXT,
            EndTime      TEXT,
            DifficultyId INTEGER NOT NULL,
            MaxRoundId   INTEGER NOT NULL,
            Heraldry     INTEGER NOT NULL,
            MedalNum     INTEGER NOT NULL,
            Value        TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ImaginariumTheaterInfo_ScheduleId ON ImaginariumTheaterInfo (ScheduleId);

        PRAGMA USER_VERSION = 10;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v11 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS InterKnotReportSummary
        (
            Uid       INTEGER NOT NULL,
            DataMonth TEXT    NOT NULL,
            Value     TEXT,
            PRIMARY KEY (Uid, DataMonth)
        );

        CREATE TABLE IF NOT EXISTS InterKnotReportDetailItem
        (
            Uid       INTEGER NOT NULL,
            Id        INTEGER NOT NULL,
            DataMonth TEXT    NOT NULL,
            DataType  TEXT    NOT NULL,
            Action    TEXT    NOT NULL,
            Time      TEXT    NOT NULL,
            Number       INTEGER NOT NULL,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_DataMonth ON InterKnotReportDetailItem (DataMonth);
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_DataType ON InterKnotReportDetailItem (DataType);
        CREATE INDEX IF NOT EXISTS IX_InterKnotReportDetailItem_Time ON InterKnotReportDetailItem (Time);

        PRAGMA USER_VERSION = 11;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v12 = """
        BEGIN TRANSACTION;

        UPDATE PlayTimeItem SET GameBiz = 'hk4e_cn' WHERE GameBiz IN (11, 13);
        UPDATE PlayTimeItem SET GameBiz = 'hk4e_global' WHERE GameBiz = 12;
        UPDATE PlayTimeItem SET GameBiz = 'hk4e_bilibili' WHERE GameBiz = 14;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_cn' WHERE GameBiz = 21;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_global' WHERE GameBiz = 22;
        UPDATE PlayTimeItem SET GameBiz = 'hkrpg_bilibili' WHERE GameBiz = 24;
        UPDATE PlayTimeItem SET GameBiz = 'bh3_cn' WHERE GameBiz = 31;
        UPDATE PlayTimeItem SET GameBiz = 'bh3_global' WHERE GameBiz IN (32, 33, 34, 35, 36);
        UPDATE PlayTimeItem SET GameBiz = 'nap_cn' WHERE GameBiz = 41;
        UPDATE PlayTimeItem SET GameBiz = 'nap_global' WHERE GameBiz = 42;
        UPDATE PlayTimeItem SET GameBiz = 'nap_bilibili' WHERE GameBiz = 44;

        CREATE TABLE IF NOT EXISTS PlayTimeItem_dg_tmp
        (
            TimeStamp INTEGER PRIMARY KEY,
            GameBiz   TEXT    NOT NULL,
            Pid       INTEGER NOT NULL,
            State     INTEGER NOT NULL,
            CursorPos INTEGER NOT NULL,
            Message   TEXT
        );
        INSERT INTO PlayTimeItem_dg_tmp(TimeStamp, GameBiz, Pid, State, CursorPos, Message) SELECT TimeStamp, GameBiz, Pid, State, CursorPos, Message FROM PlayTimeItem;
        DROP TABLE IF EXISTS PlayTimeItem;
        ALTER TABLE PlayTimeItem_dg_tmp RENAME TO PlayTimeItem;
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_GameBiz ON PlayTimeItem(GameBiz);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_Pid ON PlayTimeItem(Pid);
        CREATE INDEX IF NOT EXISTS IX_PlayTimeItem_State ON PlayTimeItem(State);

        DROP TABLE IF EXISTS GachaLogUrl;
        CREATE TABLE IF NOT EXISTS GachaLogUrl
        (
            GameBiz TEXT    NOT NULL,
            Uid     INTEGER NOT NULL,
            Url     TEXT    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (GameBiz, Uid)
        );

        ALTER TABLE GameRecordRole ADD COLUMN HeadIcon TEXT;

        PRAGMA USER_VERSION = 12;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v13 = """
        BEGIN TRANSACTION;

        DROP TABLE IF EXISTS GameAccount;
        CREATE TABLE IF NOT EXISTS GameAccount
        (
            SHA256  TEXT    NOT NULL,
            GameBiz INTEGER NOT NULL,
            Uid     TEXT    NOT NULL,
            Name    TEXT    NOT NULL,
            Value   BLOB    NOT NULL,
            Time    TEXT    NOT NULL,
            PRIMARY KEY (SHA256, GameBiz)
        );
        CREATE INDEX IF NOT EXISTS IX_GameAccount_GameBiz ON GameAccount (GameBiz);

        CREATE TABLE IF NOT EXISTS ZZZGachaInfo
        (
            Id          INTEGER NOT NULL PRIMARY KEY,
            Name        TEXT,
            Icon        TEXT,
            Rarity      INTEGER NOT NULL,
            ElementType INTEGER NOT NULL,
            Profession  INTEGER NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_ZZZGachaInfo_Name ON ZZZGachaInfo (Name);

        PRAGMA USER_VERSION = 13;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v14 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS ShiyuDefenseInfo
        (
            Uid            INTEGER NOT NULL,
            ScheduleId     INTEGER NOT NULL,
            BeginTime      TEXT    NOT NULL,
            EndTime        TEXT    NOT NULL,
            HasData        INTEGER NOT NULL,
            MaxRating      Text,
            MaxRatingTimes INTEGER NOT NULL,
            MaxLayer       INTEGER NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_ShiyuDefenseInfo_ScheduleId ON ShiyuDefenseInfo (ScheduleId);

        CREATE TABLE IF NOT EXISTS DeadlyAssaultInfo
        (
            Uid            INTEGER NOT NULL,
            ZoneId         INTEGER NOT NULL,
            StartTime      TEXT    NOT NULL,
            EndTime        TEXT    NOT NULL,
            HasData        INTEGER NOT NULL,
            RankPercent    INTEGER NOT NULL,
            TotalScore     INTEGER NOT NULL,
            TotalStar      INTEGER NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ZoneId)
        );
        CREATE INDEX IF NOT EXISTS IX_DeadlyAssaultInfo_ZoneId ON DeadlyAssaultInfo (ZoneId);

        PRAGMA USER_VERSION = 14;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v15 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS StygianOnslaughtInfo
        (
            Uid           INTEGER NOT NULL,
            ScheduleId    INTEGER NOT NULL,
            StartDateTime TEXT    NOT NULL,
            EndDateTime   TEXT    NOT NULL,
            Difficulty    INTEGER NOT NULL,
            Second        INTEGER NOT NULL,
            Value         TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        CREATE INDEX IF NOT EXISTS IX_StygianOnslaughtInfo_ScheduleId ON StygianOnslaughtInfo (ScheduleId);

        PRAGMA USER_VERSION = 15;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v16 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinBeyondGachaItem
        (
            Uid         INTEGER,
            Id          INTEGER,
            Region      TEXT,
            OpGachaType INTEGER,
            ScheduleId  INTEGER,
            ItemType    TEXT,
            ItemId      INTEGER,
            ItemName    TEXT,
            RankType    INTEGER,
            IsUp        INTEGER,
            Time        TEXT,
            PRIMARY KEY (Uid, Id)
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaItem_Id ON GenshinBeyondGachaItem (Id);
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaItem_OpGachaType ON GenshinBeyondGachaItem (OpGachaType);

        ALTER TABLE ImaginariumTheaterInfo RENAME TO GenshinImaginariumTheaterInfo;
        ALTER TABLE SpiralAbyssInfo RENAME TO GenshinSpiralAbyssInfo;
        ALTER TABLE StygianOnslaughtInfo RENAME TO GenshinStygianOnslaughtInfo;
        ALTER TABLE TravelersDiaryAwardItem RENAME TO GenshinTravelersDiaryAwardItem;
        ALTER TABLE TravelersDiaryMonthData RENAME TO GenshinTravelersDiaryMonthData;

        ALTER TABLE ApocalypticShadowInfo RENAME TO StarRailApocalypticShadowInfo;
        ALTER TABLE ForgottenHallInfo RENAME TO StarRailForgottenHallInfo;
        ALTER TABLE PureFictionInfo RENAME TO StarRailPureFictionInfo;
        ALTER TABLE SimulatedUniverseRecord RENAME TO StarRailSimulatedUniverseRecord;
        ALTER TABLE TrailblazeCalendarMonthData RENAME TO StarRailTrailblazeCalendarMonthData;
        ALTER TABLE TrailblazeCalendarDetailItem RENAME TO StarRailTrailblazeCalendarDetailItem;

        ALTER TABLE DeadlyAssaultInfo RENAME TO ZZZDeadlyAssaultInfo;
        ALTER TABLE InterKnotReportSummary RENAME TO ZZZInterKnotReportSummary;
        ALTER TABLE InterKnotReportDetailItem RENAME TO ZZZInterKnotReportDetailItem;
        ALTER TABLE ShiyuDefenseInfo RENAME TO ZZZShiyuDefenseInfo;

        PRAGMA USER_VERSION = 16;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v17 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GenshinBeyondGachaInfo
        (
            Id   INTEGER PRIMARY KEY,
            Name TEXT,
            Rank INTEGER NOT NULL,
            Icon TEXT
        );
        CREATE INDEX IF NOT EXISTS IX_GenshinBeyondGachaInfo_Name ON GenshinBeyondGachaInfo (Name);

        PRAGMA USER_VERSION = 17;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v18 = """
        BEGIN TRANSACTION;

        CREATE TABLE GenshinQueryItem_dg_tmp
        (
            Uid      INTEGER NOT NULL,
            Id       INTEGER NOT NULL,
            AddNum   INTEGER NOT NULL,
            Reason   TEXT,
            DateTime TEXT,
            Type     INTEGER NOT NULL,
            Icon     TEXT,
            Level    INTEGER NOT NULL,
            Quality  INTEGER NOT NULL,
            Name     TEXT,
            PRIMARY KEY (Uid, Id, Type)
        );
        INSERT INTO GenshinQueryItem_dg_tmp(Uid, Id, AddNum, Reason, DateTime, Type, Icon, Level, Quality, Name)
        SELECT Uid, Id, AddNum, Reason, DateTime, Type, Icon, Level, Quality, Name FROM GenshinQueryItem;
        DROP TABLE GenshinQueryItem;
        ALTER TABLE GenshinQueryItem_dg_tmp RENAME TO GenshinQueryItem;
        CREATE INDEX IX_GenshinQueryItem_AddNum ON GenshinQueryItem (AddNum);
        CREATE INDEX IX_GenshinQueryItem_DateTime ON GenshinQueryItem (DateTime);
        CREATE INDEX IX_GenshinQueryItem_Id ON GenshinQueryItem (Id);
        CREATE INDEX IX_GenshinQueryItem_Reason ON GenshinQueryItem (Reason);
        CREATE INDEX IX_GenshinQueryItem_Type ON GenshinQueryItem (Type);

        CREATE TABLE ZZZShiyuDefenseInfo_dg_tmp
        (
            Uid            INTEGER           NOT NULL,
            ScheduleId     INTEGER           NOT NULL,
            BeginTime      TEXT              NOT NULL,
            EndTime        INTEGER           NOT NULL,
            Version        TEXT,
            HasData        INTEGER           NOT NULL,
            MaxRating      TEXT,
            MaxRatingTimes INTEGER DEFAULT 0 NOT NULL,
            MaxLayer       INTEGER DEFAULT 0 NOT NULL,
            V2Score        INTEGER DEFAULT 0 NOT NULL,
            Value          TEXT,
            PRIMARY KEY (Uid, ScheduleId)
        );
        INSERT INTO ZZZShiyuDefenseInfo_dg_tmp(Uid, ScheduleId, BeginTime, EndTime, Version, HasData, MaxRating, MaxRatingTimes, MaxLayer, Value)
        SELECT Uid, ScheduleId, BeginTime, EndTime, 'v1', HasData, MaxRating, MaxRatingTimes, MaxLayer, Value FROM ZZZShiyuDefenseInfo;
        DROP TABLE ZZZShiyuDefenseInfo;
        ALTER TABLE ZZZShiyuDefenseInfo_dg_tmp RENAME TO ZZZShiyuDefenseInfo;

        CREATE TABLE IF NOT EXISTS StarRailChallengePeakData
        (
            Uid         INTEGER NOT NULL,
            GroupId     INTEGER NOT NULL,
            GameVersion TEXT    NOT NULL,
            BossStars   INTEGER NOT NULL DEFAULT 0,
            MobStars    INTEGER NOT NULL DEFAULT 0,
            BossIcon    TEXT,
            Value       TEXT,
            PRIMARY KEY (Uid, GroupId)
        );

        PRAGMA USER_VERSION = 18;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v19 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS GachaItemName
        (
            Game   TEXT    NOT NULL,
            ItemId INTEGER NOT NULL,
            Lang   TEXT    NOT NULL,
            Name   TEXT    NOT NULL,
            PRIMARY KEY (Game, ItemId, Lang)
        );
        CREATE INDEX IF NOT EXISTS IX_GachaItemName_Game_Lang ON GachaItemName (Game, Lang);
        CREATE INDEX IF NOT EXISTS IX_GachaItemName_Game_Lang_Name ON GachaItemName (Game, Lang, Name);

        PRAGMA USER_VERSION = 19;
        COMMIT TRANSACTION;
        """;

    private const string Sql_v20 = """
        BEGIN TRANSACTION;

        ALTER TABLE StarRailApocalypticShadowInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE StarRailApocalypticShadowInfo ADD COLUMN TierceBossIcon TEXT;
        ALTER TABLE StarRailPureFictionInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;
        ALTER TABLE StarRailForgottenHallInfo ADD COLUMN ExtraStarNum INTEGER DEFAULT 0 NOT NULL;

        PRAGMA USER_VERSION = 20;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 移除已下线的注册表账号切换功能数据表。
    /// </summary>
    private const string Sql_v21 = """
        BEGIN TRANSACTION;

        DROP TABLE IF EXISTS GameAccount;

        PRAGMA USER_VERSION = 21;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 游戏时长统计：合并 bilibili 服到国服，并新建按进程记录的 PlayTimeStats 表。
    /// 对应上游 Starward 的 v21（本仓 v21 已被账号表清理占用，故顺延到 v22）。
    /// </summary>
    private const string Sql_v22 = """
        BEGIN TRANSACTION;

        UPDATE PlayTimeItem SET GameBiz = REPLACE(GameBiz, '_bilibili', '_cn') WHERE GameBiz LIKE '%_bilibili';

        CREATE TABLE IF NOT EXISTS PlayTimeStats
        (
            Id           INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            GameBiz      TEXT    NOT NULL,
            Pid          INTEGER NOT NULL,
            StartTime    INTEGER NOT NULL,
            EndTime      INTEGER NOT NULL,
            Interruption INTEGER NOT NULL DEFAULT 0,
            Type         INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_PlayTimeStats_GameBiz_StartTime_Pid ON PlayTimeStats (GameBiz, StartTime, Pid);

        PRAGMA USER_VERSION = 22;
        COMMIT TRANSACTION;
        """;

    /// <summary>
    /// 每次游戏期间显卡与处理器的温度、占用和功耗。StartTime 是游戏进程的启动时间，与该次启动第一段 PlayTimeStats 的相同。
    /// </summary>
    private const string Sql_v23 = """
        BEGIN TRANSACTION;

        CREATE TABLE IF NOT EXISTS PlayTimeHardware
        (
            GameBiz   TEXT    NOT NULL,
            StartTime INTEGER NOT NULL,
            Pid       INTEGER NOT NULL,
            Value     TEXT    NOT NULL,
            PRIMARY KEY (GameBiz, StartTime, Pid)
        );

        PRAGMA USER_VERSION = 23;
        COMMIT TRANSACTION;
        """;

    #endregion



}

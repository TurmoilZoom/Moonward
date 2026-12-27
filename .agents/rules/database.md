# 数据库（SQLite + Dapper）

`Features/Database/DatabaseService.cs`：`StarwardDatabase.db`；`KVT`、`Setting` + 各游戏业务表。

- 迁移：`DatabaseSqls` 中每个 `Sql_vN` 一次迁移，按 `PRAGMA USER_VERSION` 跳过已执行。
- 主库的建库与升级由同目录的锁文件（`StarwardDatabase.db-upgrade.lock`，用完即删）保证同一时刻只有一个进程执行，持锁后要重新读 `USER_VERSION`：脚本各自提交并写死版本号，并发执行会把版本号改小，之后每次启动都报错。`MigrateSchema` 本身不加锁，还原用的备份副本只有当前进程在用。
- **改 schema 只追加新 `Sql_vN` 并更新 `USER_VERSION`**，禁止改已发布迁移。
- 自定义类型：`DapperSqlMapper`（如 `GameBiz` 存字符串）。
- 备份与还原：`DatabaseBackupService` 按 `BackupDataPolicy` 决定每张表、每个设置键是否进备份。两种还原都只动记录、**不改设置表**（覆盖还原整表替换业务数据；合并还原与局域网同步只插入缺少的记录，唯一例外是同一次游戏对方记得更完整时延长本机那条时长）。设置表里描述业务数据状态的标记（物品名称的语言、千星奇域图鉴的 ETag 等）不算设置，覆盖还原时要清掉，新增这类标记时登记到 `DatabaseBackupService.ReplacedDataStateKeys`。总时长 = `PlayTimeStats` + `PlayTimeItem` 心跳，往 `PlayTimeStats` 合并会话前必须先走 `LanSyncSnapshot.ReconcileSessions`，否则未归档的那次会算两遍。自定义游戏的 id 每台设备随机生成，三种合并都经 `CustomGameMerge.Plan` 按 exe 完整路径把对方的时长改记到本机的 id 下，本机没有的游戏并进 `RemovedCustomGames`（局域网快照为此在元数据里带上发送方的自定义游戏列表）。**新增保存凭证（Cookie、token、设备指纹）或本机缓存的表 / 设置键时，要在 `BackupDataPolicy` 登记**，否则会被当成普通数据备份出去；同时补 `tests/Starward.Tests/BackupDataPolicyTests.cs`。
- 云备份（`Features/CloudBackup/`）：只把手动备份的同一个 7z 传到用户自己的 WebDAV（设置页「立即备份」、抽卡页「更新 → WebDAV → 上传」两处入口；抽卡页的「下载」复用还原对话框，只列云端备份），没有自动上传，也不经过本项目的服务器。密码只存 Windows 凭据（`Moonward_CloudBackup`，Debug 版另加 `_Debug`），不进设置表；`CloudBackup*` 设置键不进备份。云端文件名带电脑名，清理时只删本机传的。上传前不加密：备份本来就不含登录信息，忘了加密密码反而还原不了（用户定，勿加回）。`WebDavClient`、`CloudBackupNaming` 不依赖 WinUI 与数据库，改动后跑 `tests/Starward.Tests/CloudBackupTests.cs`。

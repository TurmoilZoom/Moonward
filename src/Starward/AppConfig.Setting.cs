using Dapper;
using Starward.Core;
using Starward.Features.Database;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord.SignIn;
using Starward.Features.PerformanceOverlay;
using Starward.Features.RedeemCode;
using Starward.Features.ScreenRecord;
using Starward.Features.ViewHost;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Starward;

public static partial class AppConfig
{

    // 注意：本文件包含大量用户设置属性。
    // 静态设置直接暴露为属性；按游戏区分的动态设置通过 GetXXX(biz) / SetXXX(biz, value) 访问，
    // 底层统一走 GetValue<T> / SetValue<T> + 数据库 Setting 表持久化。

    #region Static Setting（全局静态设置属性）


    public static bool EnablePreviewRelease
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 是否在启动时自动检查并推送新版本可用弹窗；手动「检查更新」不受此开关影响。
    /// </summary>
    public static bool EnableUpdateNotification
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 是否静默更新：后台下载新版本，退出应用后由 Velopack 静默安装。
    /// 仅在 <see cref="EnableUpdateNotification"/> 开启时生效；手动「检查更新」不受此开关影响。
    /// </summary>
    public static bool EnableSilentUpdate
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 上次已展示过更新说明（或已对齐）的应用版本。静默更新后与 <see cref="AppVersion"/> 比较，用于弹出更新内容。
    /// </summary>
    public static string? LastAppVersion
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 静默更新已下载、待下次启动展示发行说明。手动更新路径不会置位。
    /// </summary>
    public static bool PendingSilentUpdateContent
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 上次成功检查更新的时间（失败不记），供关于页显示「上次检查」。
    /// 存 Unix 毫秒：<see cref="SetValue{T}"/> 用 ToString() 持久化，<see cref="DateTimeOffset"/> 会跟随系统区域格式，换区域后就解析不回来。
    /// </summary>
    public static DateTimeOffset? LastUpdateCheckTime
    {
        get => GetValue<long>() is > 0 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        set => SetValue(value?.ToUnixTimeMilliseconds());
    }

    public static string? IgnoreVersion
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static bool EnableBannerAndPost
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 是否在首页显示游戏时长（PlayTimeButton）。默认开启，与原先始终显示的行为一致。
    /// </summary>
    public static bool EnablePlayTime
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    public static bool IgnoreRunningGame
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool ShowNoviceGacha
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool ShowChronicledWish
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 抽卡记录页记录区视图（列表 / 紧凑图标网格），全局共享、不分游戏；分享图按此视图绘制。默认列表。
    /// </summary>
    public static Starward.Features.Gacha.GachaRecordViewMode GachaRecordViewMode
    {
        get => GetValue<Starward.Features.Gacha.GachaRecordViewMode>();
        set => SetValue(value);
    }

    /// <summary>
    /// 抽卡记录卡片的最高/次高稀有度列表是否按版本分组（原神、星铁、绝区零共用），全局。默认不分组。
    /// </summary>
    public static bool GachaGroupByVersion
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 抽卡资源弹层是否把单色菲林（充值所得）换算进可抽数（绝区零），全局。默认是；关掉后只按菲林与母带 / 邦布券计数。
    /// </summary>
    public static bool GachaResourcesIncludeMonochrome
    {
        get => GetValue(true);
        set => SetValue(value);
    }


    /// <summary>
    /// 上次从 Moonward-Assets 取到的版本表（<c>版本=Unix秒;…</c>），是「按版本分组」唯一的版本数据，见 <see cref="Starward.Features.Gacha.GachaVersionTable"/>。
    /// </summary>
    /// <param name="game">游戏键（GameBiz.Game：hk4e / hkrpg / nap）。</param>
    public static string? GetGachaRemoteVersionStarts(string game) => GetValue<string>(null, $"GachaRemoteVersionStarts_{game}");

    /// <inheritdoc cref="GetGachaRemoteVersionStarts"/>
    public static void SetGachaRemoteVersionStarts(string game, string? value) => SetValue(value, $"GachaRemoteVersionStarts_{game}");

    /// <summary>上次成功返回该游戏版本表的数据源地址，只对它发送条件请求。</summary>
    /// <param name="game">游戏键。</param>
    public static string? GetGachaRemoteVersionSource(string game) => GetValue<string>(null, $"GachaRemoteVersionSource_{game}");

    /// <inheritdoc cref="GetGachaRemoteVersionSource"/>
    public static void SetGachaRemoteVersionSource(string game, string? value) => SetValue(value, $"GachaRemoteVersionSource_{game}");

    /// <summary>上次成功的数据源返回的 ETag。</summary>
    /// <param name="game">游戏键。</param>
    public static string? GetGachaRemoteVersionETag(string game) => GetValue<string>(null, $"GachaRemoteVersionETag_{game}");

    /// <inheritdoc cref="GetGachaRemoteVersionETag"/>
    public static void SetGachaRemoteVersionETag(string game, string? value) => SetValue(value, $"GachaRemoteVersionETag_{game}");

    /// <summary>上次检查该游戏版本表的时间（成功、304 或失败都记），一天内不重复检查。</summary>
    /// <param name="game">游戏键。</param>
    public static DateTimeOffset GetGachaRemoteVersionLastCheckTime(string game) => GetValue<DateTimeOffset>(default, $"GachaRemoteVersionLastCheckTime_{game}");

    /// <inheritdoc cref="GetGachaRemoteVersionLastCheckTime"/>
    public static void SetGachaRemoteVersionLastCheckTime(string game, DateTimeOffset value) => SetValue(value, $"GachaRemoteVersionLastCheckTime_{game}");

    /// <summary>
    /// 上次完成抽卡物品名称回写所用的语言（规整后的语言键，如 "zh-cn"）。
    /// 用于判断软件语言是否变化：与当前 UI 语言不一致（含首次启动后为 null）时触发存量记录名称迁移。
    /// 取代旧的 GachaLanguage（抽卡名称现跟随软件 UI 语言）。
    /// </summary>
    public static string? LastGachaNameLanguage
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 千星奇域物品信息上次成功获取的数据源地址；下次检查轮到该源时，配合 <see cref="GenshinBeyondGachaInfoETag"/> 发送条件请求。
    /// </summary>
    public static string? GenshinBeyondGachaInfoSource
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// <see cref="GenshinBeyondGachaInfoSource"/> 返回的 ETag。
    /// </summary>
    public static string? GenshinBeyondGachaInfoETag
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 上次检查千星奇域物品信息更新的时间（含 304 未修改），用于限制每天最多检查一次。
    /// </summary>
    public static DateTimeOffset GenshinBeyondGachaInfoLastCheckTime
    {
        get => GetValue<DateTimeOffset>();
        set => SetValue(value);
    }

    public static string? AccentColor
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    [Obsolete("已不用", true)]
    public static bool UseOneBg
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool AcceptHoyolabToolboxAgreement
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool HoyolabToolboxPaneOpen
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    public static bool EnableSystemTrayIcon
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool ExitWhenClosing
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 主窗口关闭选项，隐藏/退出
    /// </summary>
    public static MainWindowCloseOption CloseWindowOption
    {
        get => GetValue<MainWindowCloseOption>();
        set => SetValue(value);
    }

    public static bool UseSystemThemeColor
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool EnableNavigationViewLeftCompact
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool ToolbarPinned
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 首页功能工具栏布局（位置 / 贴边）。格式见 GameLauncherPage 中 Right Toolbar 区域的读写逻辑。
    /// </summary>
    public static string? GameLauncherRightToolbarLayout
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 是否已看过（或用过）首页右侧功能栏拖拽引导。默认 false。
    /// 不能用 <see cref="GameLauncherRightToolbarLayout"/> 是否有值代替：进过首页就会写出 free|x|y。
    /// </summary>
    public static bool HasSeenRightToolbarDragHint
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 是否已看过首页右侧功能栏的「右键自定义」引导，或已用过自定义（右键过功能栏、打开过自定义对话框）。默认 false。
    /// </summary>
    public static bool HasSeenRightToolbarCustomizeHint
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 首页右侧功能栏在某个游戏下的顺序与隐藏项（<see cref="Starward.Features.GameLauncher.RightToolbarLayout"/> 的逗号串）；
    /// 没改过时为 null，跟随默认顺序。
    /// </summary>
    /// <param name="game">游戏（<see cref="GameBiz.Game"/>，不分区服）。</param>
    public static string? GetRightToolbarItems(GameBiz game)
    {
        return GetValue<string>(default, $"right_toolbar_items_{game.Game}");
    }

    /// <param name="game">游戏（<see cref="GameBiz.Game"/>，不分区服）。</param>
    /// <param name="value">逗号串；null 表示恢复默认。</param>
    public static void SetRightToolbarItems(GameBiz game, string? value)
    {
        SetValue(value, $"right_toolbar_items_{game.Game}");
    }

    /// <summary>
    /// 国际服 passport（密码登录、stoken 换票）用的设备 id。本机没有米哈游 SDK 写下的设备 id 时生成一次并一直复用，
    /// 免得每次登录都被当成新设备。
    /// </summary>
    public static string? HoyoversePassportDeviceId
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static StartGameAction StartGameAction
    {
        get => GetValue(Starward.Features.GameLauncher.StartGameAction.Minimize);
        set => SetValue(value);
    }

    public static string? HyperionDeviceId
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static string? HyperionDeviceFp
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static DateTimeOffset HyperionDeviceFpLastUpdateTime
    {
        get => GetValue<DateTimeOffset>();
        set => SetValue(value);
    }

    /// <summary>
    /// 上次因国服 GameRecord 请求失败而尝试刷新设备指纹的时间。
    /// 即使刷新请求失败也会写入，用于跨应用重启限制重复请求。
    /// </summary>
    public static DateTimeOffset HyperionDeviceFpLastFailureUpdateAttemptTime
    {
        get => GetValue<DateTimeOffset>();
        set => SetValue(value);
    }

    /// <summary>getFp 的 seed_id，与指纹一起复用。</summary>
    public static string? HyperionDeviceFpSeedId
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>getFp 的 seed_time。</summary>
    public static string? HyperionDeviceFpSeedTime
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>getFp 体中的 16 位 hex device_id（模拟 ANDROID_ID）。</summary>
    public static string? HyperionDeviceAndroidId
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 设备指纹 ext_fields 载荷版本。低于当前实现版本时强制重新 getFp（旧载荷含 windows 硬件信息，易 10041）。
    /// </summary>
    public static int HyperionDeviceFpPayloadVersion
    {
        get => GetValue<int>();
        set => SetValue(value);
    }

    /// <summary>
    /// 当前选择的游戏区服
    /// </summary>
    public static GameBiz CurrentGameBiz
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static string? SelectedGameBizs
    {
        get => GetValue<string>();
        set => SetValue(value);
    }


    /// <summary>
    /// 用户自行添加的游戏列表（<see cref="Starward.Features.CustomGame.CustomGameInfo"/> 的 JSON 数组）。
    /// 每个自定义游戏占用一个 <c>custom_{id}</c> 区服，安装目录、背景等仍走按区服保存的设置。
    /// </summary>
    public static string? CustomGames
    {
        get => GetValue<string>();
        set => SetValue(value);
    }


    /// <summary>
    /// 已移除的自定义游戏（<see cref="Starward.Features.CustomGame.CustomGameInfo"/> 的 JSON 数组，只用 Id、Name、ExePath）。
    /// 游玩记录按区服留在库里，重新添加同一个 exe 时据此沿用原 id，记录才能接上。
    /// </summary>
    public static string? RemovedCustomGames
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 固定待选择的游戏区服图标
    /// </summary>
    public static bool IsGameBizSelectorPinned
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 游戏选择面板卡片下方的已安装游戏汇总展开为详细列表（默认收起为迷你汇总）
    /// </summary>
    public static bool IsInstalledGamesSummaryExpanded
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static string? DefaultGameInstallationPath
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static int SpeedLimitKBPerSecond
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 局域网传输的发送限速（MB/s），0 表示不限速
    /// </summary>
    public static int LanTransferSpeedLimit
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 局域网传输发送时，接收端要输入验证码才能连接
    /// </summary>
    public static bool LanTransferRequireCode
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 缓存的游戏信息 <see cref="Starward.Core.HoYoPlay.GameInfo"/>
    /// </summary>
    public static string? CachedGameInfo
    {
        get => DatabaseService.GetValue<string>(nameof(CachedGameInfo), out _, default);
        set => DatabaseService.SetValue(nameof(CachedGameInfo), value);
    }

    /// <summary>
    /// 更新完成后自动重启
    /// </summary>
    public static bool AutoRestartWhenUpdateFinished
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 保持 RPC 服务在后台运行
    /// </summary>
    public static bool KeepRpcServerRunningInBackground
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 崩坏3国际服多区服选项
    /// </summary>
    public static string? LastGameIdOfBH3Global
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 更新游戏时直接一并更新与它硬链接的其他区服，不再询问
    /// </summary>
    public static bool UpdateHardLinkedGamesTogether
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 原神HDR
    /// </summary>
    public static bool EnableGenshinHDR
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 截图文件夹
    /// </summary>
    public static string? ScreenshotFolder
    {
        get => GetValue<string>();
        set => SetValue(value);
    }


    /// <summary>LosslessCut 程序的位置，由用户选择，见 <see cref="Features.VideoTrim.LosslessCutLauncher"/>。</summary>
    public static string? LosslessCutPath
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 用户选的备份目录，为空时用数据目录下的 DatabaseBackup。读取时用 <see cref="Features.Database.DatabaseBackupService.GetBackupFolder"/>，它会核对目录是否还在。
    /// </summary>
    public static string? BackupFolder
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 云备份的 WebDAV 服务器地址，为空表示没有开启。密码存在 Windows 凭据里，见 <see cref="Features.CloudBackup.CloudBackupService"/>。
    /// </summary>
    public static string? CloudBackupServer
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 云备份在服务器上的文件夹，可以有多级，如 <c>Backup/Moonward</c>。
    /// </summary>
    public static string? CloudBackupFolder
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 云备份的 WebDAV 账号。
    /// </summary>
    public static string? CloudBackupUserName
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 上次成功上传到云端的时间，没有上传过时为 null。存 Unix 毫秒，原因同 <see cref="LastUpdateCheckTime"/>。
    /// </summary>
    public static DateTimeOffset? CloudBackupLastUploadTime
    {
        get => GetValue<long>() is > 0 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        set => SetValue(value?.ToUnixTimeMilliseconds() ?? 0);
    }

    /// <summary>
    /// 「显示主窗口」快捷键是否启用，可在快捷键设置页里随时切换。
    /// 关闭后不向系统注册该热键，但按键配置仍保留，重新打开即按原键恢复。
    /// </summary>
    public static bool EnableShowMainWindowHotkey
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 「游戏截图」快捷键是否启用，可在快捷键设置页里随时切换。
    /// 关闭后不向系统注册该热键，但按键配置仍保留，重新打开即按原键恢复。
    /// </summary>
    public static bool EnableScreenshotCaptureHotkey
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 「更新抽卡记录」快捷键是否启用，可在快捷键设置页里随时切换。
    /// </summary>
    public static bool EnableUpdateGachaLogHotkey
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 「游戏录屏」快捷键是否启用，可在快捷键设置页里随时切换。
    /// </summary>
    public static bool EnableScreenRecordHotkey
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 是否开启「即时回放」，也决定它的快捷键是否启用。默认关闭：开启后游戏运行期间一直在后台录制。
    /// </summary>
    public static bool EnableInstantReplay
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 是否开启「性能监控」，也决定它的快捷键是否启用。
    /// </summary>
    public static bool EnablePerformanceOverlay
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 显示主窗口快捷键
    /// </summary>
    public static string? ShowMainWindowHotkey
    {
        // Alt + S
        get => GetValue("1+83");
        set => SetValue(value);
    }

    /// <summary>
    /// 截图快捷键
    /// </summary>
    public static string? ScreenshotCaptureHotkey
    {
        // Alt + D
        get => GetValue("1+68");
        set => SetValue(value);
    }

    /// <summary>
    /// 更新抽卡记录快捷键
    /// </summary>
    public static string? UpdateGachaLogHotkey
    {
        // Alt + G
        get => GetValue("1+71");
        set => SetValue(value);
    }

    /// <summary>
    /// 游戏录屏快捷键
    /// </summary>
    public static string? ScreenRecordHotkey
    {
        // Alt + V
        get => GetValue("1+86");
        set => SetValue(value);
    }

    /// <summary>
    /// 即时回放的快捷键
    /// </summary>
    public static string? InstantReplayHotkey
    {
        // Alt + B
        get => GetValue("1+66");
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控的快捷键
    /// </summary>
    public static string? PerformanceOverlayHotkey
    {
        // Alt + P
        get => GetValue("1+80");
        set => SetValue(value);
    }

    /// <summary>
    /// 「性能监控」开启后，面板当前是显示还是被快捷键临时隐藏
    /// </summary>
    public static bool ShowPerformanceOverlay
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 是否记录每次游戏的硬件数据，由时长记录进程在启动时读取，游戏中途改动要到下次启动游戏才生效
    /// </summary>
    public static bool EnablePlayTimeHardware
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板的样式，见 <see cref="PerformanceOverlayStyleStore"/>
    /// </summary>
    public static string PerformanceOverlayStyle
    {
        get => GetValue(PerformanceOverlayBuiltInStyles.DefaultId)!;
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板的位置
    /// </summary>
    public static PerformanceOverlayPosition PerformanceOverlayPosition
    {
        get => GetValue(PerformanceOverlayPosition.TopCenter);
        set => SetValue(value);
    }

    public const int DefaultPerformanceOverlayFontSize = 13;

    /// <summary>
    /// 性能监控面板的文字大小（逻辑像素）
    /// </summary>
    public static int PerformanceOverlayFontSize
    {
        get => GetValue(DefaultPerformanceOverlayFontSize);
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板显示的项目
    /// </summary>
    public static PerformanceOverlayItems PerformanceOverlayItems
    {
        get => GetValue(PerformanceOverlayPresets.Standard);
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板各项目的顺序，见 <see cref="PerformanceOverlayOrder"/>，没有调整过时为 null
    /// </summary>
    public static string? PerformanceOverlayItemOrder
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板背景的不透明度（%）
    /// </summary>
    public static int PerformanceOverlayOpacity
    {
        get => GetValue(80);
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板与游戏画面左右边缘的距离（逻辑像素），水平居中时不起作用
    /// </summary>
    public static int PerformanceOverlayMarginX
    {
        get => GetValue(8);
        set => SetValue(value);
    }

    /// <summary>
    /// 性能监控面板与游戏画面上下边缘的距离（逻辑像素）
    /// </summary>
    public static int PerformanceOverlayMarginY
    {
        get => GetValue(8);
        set => SetValue(value);
    }

    /// <summary>
    /// 即时回放保留最近多少秒，可选值见 InstantReplayService.SecondsOptions
    /// </summary>
    public static int InstantReplaySeconds
    {
        get => GetValue(30);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏帧率，可选值见 RecordingFormat.FpsOptions
    /// </summary>
    public static int ScreenRecordFps
    {
        get => GetValue(60);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏画质，只影响码率
    /// </summary>
    public static RecordingQuality ScreenRecordQuality
    {
        get => GetValue(RecordingQuality.Standard);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏时是否把鼠标指针录进画面
    /// </summary>
    public static bool ScreenRecordCursor
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏时是否录制游戏声音
    /// </summary>
    public static bool ScreenRecordAudio
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏时是否录制麦克风。默认关闭，避免在用户不知情时录下说话声
    /// </summary>
    public static bool ScreenRecordMicrophone
    {
        get => GetValue(false);
        set => SetValue(value);
    }

    /// <summary>
    /// 录屏时是否在游戏画面上显示录制中标识
    /// </summary>
    public static bool ScreenRecordShowIndicator
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 手柄控制
    /// </summary>
    public static bool EnableGamepadSimulateInput
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 按下手柄导航键的动作，数值见 <see cref="Features.GamepadControl.GamepadButtonAction"/>，其他手柄按键相同
    /// </summary>
    public static int GamepadGuideButtonMode
    {
        get => GetValue<int>();
        set => SetValue(value);
    }

    /// <summary>
    /// 双击手柄导航键的动作
    /// </summary>
    public static int GamepadGuideDoublePressMode
    {
        get => GetValue<int>();
        set => SetValue(value);
    }

    public static string? GamepadGuideDoublePressMapKeys
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    /// <summary>
    /// 长按手柄导航键的动作
    /// </summary>
    public static int GamepadGuideLongPressMode
    {
        get => GetValue<int>();
        set => SetValue(value);
    }

    public static string? GamepadGuideLongPressMapKeys
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static string? GamepadShareButtonMapKeys
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static string? GamepadGuideButtonMapKeys
    {
        get => GetValue<string>();
        set => SetValue(value);
    }

    public static int GamepadShareButtonMode
    {
        get => GetValue<int>();
        set => SetValue(value);
    }

    /// <summary>
    /// 当前是否由本软件接管了 GameBar 引导键（注册表 <c>UseNexusForGameBarEnabled=0</c> 是我们写的）。
    /// 进程被强杀/崩溃时注册表值会残留，靠这个标记在下次启动时自愈还原，同时避免覆盖用户自己关掉的引导键。
    /// </summary>
    public static bool GamepadGuideButtonTakenOver
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    public static bool AutoConvertScreenshotToSDR
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    public static bool AutoCopyScreenshotToClipboard
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 截图链路色彩管理（HDR 模式始终启用）
    /// </summary>
    public static bool EnableScreenshotColorManagement
    {
        get => GetValue(true);
        set => SetValue(value);
    }

    /// <summary>
    /// 0: PNG, 1: AVIF, 2: JPEG XL
    /// </summary>
    public static int ScreenCaptureSavedFormat
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 0: Middle, 1: High, 2: Lossless
    /// </summary>
    public static int ScreenCaptureEncodeQuality
    {
        get => GetValue(1);
        set => SetValue(value);
    }

    public static bool EnableGamepadController
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 旧版全局「使用 CMD 启动游戏」开关 <see href="https://github.com/Scighost/Starward/issues/1634"/>。
    /// 现已改为按配置文件保存（<see cref="GameLaunchProfile.StartWithCmd"/>），界面不再写入；
    /// 仅作为未按配置文件保存过的旧数据的回退值。
    /// </summary>
    public static bool StartGameWithCMD
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 游戏时长统计柱状图的区间模式：0 最近 15 天、1 最近 12 周、2 最近 12 月、3 自定义年月。
    /// </summary>
    public static int PlayTimeStatsBarRange
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 游戏时长统计柱状图自定义模式选中的年份，0 表示未选择（用当前年）。
    /// </summary>
    public static int PlayTimeStatsBarYear
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 游戏时长统计柱状图自定义模式选中的月份，0 表示全年。
    /// </summary>
    public static int PlayTimeStatsBarMonth
    {
        get => GetValue(0);
        set => SetValue(value);
    }

    /// <summary>
    /// 维护者：每天定时用已登录账号获取绝区零抽卡物品元数据并提交到 metadata 分支。
    /// 只能在已存有可写入 metadata 仓库的 GitHub PAT 时开启，默认关闭。
    /// </summary>
    public static bool ZZZGachaMetadataAutoPublishEnabled
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }

    /// <summary>
    /// 定时提交元数据的时刻：UTC+8 一天中的第几分钟，默认 720（12:00）。
    /// </summary>
    public static int ZZZGachaMetadataAutoPublishMinutes
    {
        get => GetValue(720);
        set => SetValue(value);
    }

    /// <summary>
    /// 定时提交元数据上次成功的期（UTC+8 日期，见 <see cref="Features.Gacha.ZZZGachaToolbox.ZZZGachaMetadataPublishSchedule"/>），从未成功为 null。
    /// </summary>
    public static DateOnly? ZZZGachaMetadataAutoPublishLastSuccessPeriod
    {
        get => DateOnly.TryParse(GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) ? date : null;
        set => SetValue(value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 定时提交元数据上次运行结束的时刻（UTC ticks），0 表示从未运行。
    /// </summary>
    public static long ZZZGachaMetadataAutoPublishLastRunTicks
    {
        get => GetValue<long>();
        set => SetValue(value);
    }

    /// <summary>
    /// 定时提交元数据上次运行的结果说明（运行时已本地化），供工具箱窗口展示。
    /// </summary>
    public static string? ZZZGachaMetadataAutoPublishLastRunMessage
    {
        get => GetValue<string>();
        set => SetValue(value);
    }


    #endregion



    #region Dynamic Setting（按游戏区服持久化的动态设置）

    /// <summary>
    /// 获取指定游戏的背景设置（通常是背景图片路径或标识）。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>背景设置字符串。</returns>
    public static string? GetBg(GameBiz biz)
    {
        return GetValue<string>(default, $"bg_{biz}");
    }

    public static void SetBg(GameBiz biz, string? value)
    {
        SetValue(value, $"bg_{biz}");
    }


    public static bool GetUseVersionPoster(GameBiz biz)
    {
        return GetValue<bool>(default, $"use_version_poster_{biz}");
    }

    public static void SetUseVersionPoster(GameBiz biz, bool value)
    {
        SetValue(value, $"use_version_poster_{biz}");
    }


    /// <summary>
    /// 上次官方视频背景是否处于暂停（显示静态图）状态。
    /// 用于下次启动/切换游戏时，在仍有官方视频背景的情况下恢复暂停。
    /// </summary>
    public static bool GetStopOfficialVideo(GameBiz biz)
    {
        return GetValue<bool>(default, $"stop_official_video_{biz}");
    }

    /// <summary>
    /// 记录官方视频背景是否暂停。仅应在当前显示类型为官方视频时写入。
    /// </summary>
    public static void SetStopOfficialVideo(GameBiz biz, bool value)
    {
        SetValue(value, $"stop_official_video_{biz}");
    }


    public static string? GetVersionPoster(GameBiz biz)
    {
        return GetValue<string>(default, $"version_poster_{biz}");
    }

    public static void SetVersionPoster(GameBiz biz, string? value)
    {
        SetValue(value, $"version_poster_{biz}");
    }


    public static string? GetCustomBg(GameBiz biz)
    {
        return GetValue<string>(default, $"custom_bg_{biz}");
    }

    /// <summary>
    /// 设置自定义背景文件。自定义游戏的单个文件与文件夹二选一、后选的生效，选文件的入口有好几处
    /// （对话框、拖进首页），所以在这里统一清掉文件夹。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <param name="value">数据目录 <c>bg</c> 中的文件名；null 表示清除，此时不动文件夹。</param>
    public static void SetCustomBg(GameBiz biz, string? value)
    {
        SetValue(value, $"custom_bg_{biz}");
        if (biz.IsCustom && !string.IsNullOrWhiteSpace(value))
        {
            SetBackgroundFolder(biz, null);
        }
    }


    public static bool GetEnableCustomBg(GameBiz biz)
    {
        return GetValue<bool>(default, $"enable_custom_bg_{biz}");
    }

    public static void SetEnableCustomBg(GameBiz biz, bool value)
    {
        SetValue(value, $"enable_custom_bg_{biz}");
    }


    /// <summary>
    /// 自定义游戏的背景文件夹。键不能以 <c>bg_</c> 开头：那是本机缓存的前缀，不进备份。
    /// </summary>
    /// <param name="biz">自定义游戏的区服。</param>
    /// <returns>文件夹的完整路径；没有设置时为 null。</returns>
    public static string? GetBackgroundFolder(GameBiz biz)
    {
        return GetValue<string>(default, $"background_folder_{biz}");
    }

    /// <summary>
    /// 保存自定义游戏的背景文件夹。
    /// </summary>
    /// <param name="biz">自定义游戏的区服。</param>
    /// <param name="value">文件夹的完整路径；null 表示清除。</param>
    public static void SetBackgroundFolder(GameBiz biz, string? value)
    {
        SetValue(value, $"background_folder_{biz}");
    }


    /// <summary>
    /// 停留在自定义游戏时，每隔多久从背景文件夹里自动换一张。
    /// </summary>
    /// <param name="biz">自定义游戏的区服。</param>
    /// <returns>间隔分钟数；0 表示不自动更换。</returns>
    public static int GetBackgroundFolderInterval(GameBiz biz)
    {
        return Math.Max(0, GetValue(0, $"background_folder_interval_{biz}"));
    }

    /// <summary>
    /// 保存背景文件夹的自动更换间隔。
    /// </summary>
    /// <param name="biz">自定义游戏的区服。</param>
    /// <param name="minutes">间隔分钟数；0 表示不自动更换。</param>
    public static void SetBackgroundFolderInterval(GameBiz biz, int minutes)
    {
        SetValue(minutes, $"background_folder_interval_{biz}");
    }


    /// <summary>
    /// 好感壁纸对话框上次是否停在满影画模式。
    /// </summary>
    public static bool GetFavorWallpaperMindscapeMode(GameBiz biz)
    {
        return GetValue<bool>(default, $"favor_wallpaper_mindscape_{biz}");
    }


    /// <summary>
    /// 记住好感壁纸对话框的满影画 / 好感切换。
    /// </summary>
    public static void SetFavorWallpaperMindscapeMode(GameBiz biz, bool value)
    {
        SetValue(value, $"favor_wallpaper_mindscape_{biz}");
    }


    /// <summary>
    /// 好感壁纸随机模式：每次重新看到该游戏背景时（启动软件、切换游戏、从系统托盘打开主窗口），
    /// 从已下载的好感壁纸中随机挑一张。仅在当前背景是好感壁纸时生效，不会换成满影画。
    /// </summary>
    public static bool GetFavorWallpaperShuffle(GameBiz biz)
    {
        return GetValue<bool>(default, $"favor_wallpaper_shuffle_{biz}");
    }


    /// <summary>
    /// 设置好感壁纸随机模式开关。
    /// </summary>
    public static void SetFavorWallpaperShuffle(GameBiz biz, bool value)
    {
        SetValue(value, $"favor_wallpaper_shuffle_{biz}");
    }


    /// <summary>
    /// 满影画壁纸随机模式：与好感壁纸互相独立且互不混用，仅在当前背景是满影画壁纸时生效。
    /// </summary>
    public static bool GetMindscapeWallpaperShuffle(GameBiz biz)
    {
        return GetValue<bool>(default, $"mindscape_wallpaper_shuffle_{biz}");
    }


    /// <summary>
    /// 设置满影画壁纸随机模式开关。
    /// </summary>
    public static void SetMindscapeWallpaperShuffle(GameBiz biz, bool value)
    {
        SetValue(value, $"mindscape_wallpaper_shuffle_{biz}");
    }


    /// <summary>
    /// 每日自动签到（软件启动后静默批量签到），按游戏区分，默认关闭。
    /// </summary>
    /// <param name="biz">游戏业务线，如 hk4e_cn。</param>
    /// <returns>该游戏是否已开启自动签到。</returns>
    public static bool GetAutoSignInEnabled(GameBiz biz)
    {
        return GetValue<bool>(default, $"auto_sign_in_enabled_{biz}");
    }

    /// <summary>
    /// 设置指定游戏的自动签到开关。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">是否开启。</param>
    public static void SetAutoSignInEnabled(GameBiz biz, bool value)
    {
        SetValue(value, $"auto_sign_in_enabled_{biz}");
    }


    /// <summary>
    /// 是否已为该游戏首次打开米游社工具箱时自动刷新过已登录账号的角色列表。
    /// 用于把之后才接入支持的游戏（如星布谷地）自动补进角色列表；至少一个账号刷新成功后置位，此后不再自动尝试。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    public static bool GetGameRecordRolesAutoRefreshed(GameBiz biz)
    {
        return GetValue<bool>(default, $"game_record_roles_auto_refreshed_{biz}");
    }


    /// <inheritdoc cref="GetGameRecordRolesAutoRefreshed"/>
    public static void SetGameRecordRolesAutoRefreshed(GameBiz biz, bool value)
    {
        SetValue(value, $"game_record_roles_auto_refreshed_{biz}");
    }


    /// <summary>
    /// 自动签到结果的系统通知方式，对所有游戏生效。默认不通知，由用户在签到卡片的铃铛菜单里自行开启。
    /// </summary>
    public static AutoSignInNotifyMode AutoSignInNotifyMode
    {
        get => GetValue(AutoSignInNotifyMode.Off);
        set => SetValue(value);
    }


    /// <summary>
    /// 自动领取云游戏每日免费时长（软件启动后静默领取，并在常驻期间跨日再领），按游戏区分，默认关闭。
    /// </summary>
    /// <param name="biz">游戏业务线，如 hk4e_cn。</param>
    /// <returns>该游戏是否已开启自动领取。</returns>
    public static bool GetAutoCloudGameFreeTimeEnabled(GameBiz biz)
    {
        return GetValue<bool>(default, $"auto_cloud_game_free_time_enabled_{biz}");
    }

    /// <summary>
    /// 设置指定游戏的自动领取云游戏免费时长开关。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">是否开启。</param>
    public static void SetAutoCloudGameFreeTimeEnabled(GameBiz biz, bool value)
    {
        SetValue(value, $"auto_cloud_game_free_time_enabled_{biz}");
    }


    /// <summary>
    /// 实时便笺提醒的检查间隔（分钟）。预计更早到点的项目会提前检查，与此无关。
    /// </summary>
    public static int DailyNoteNotifyIntervalMinutes
    {
        get => GetValue(60);
        set => SetValue(value);
    }

    /// <summary>
    /// 前瞻直播兑换码的系统通知方式（不通知 / 逐条 / 放齐后合并），按游戏（<see cref="GameBiz.Game"/>，如 hk4e）区分：国服与 B 服是同一场直播。默认不通知。
    /// </summary>
    /// <param name="game">游戏，如 hk4e。</param>
    /// <returns>通知方式。</returns>
    public static RedeemCodeNotifyMode GetRedeemCodeNotifyMode(string game)
    {
        return GetValue(RedeemCodeNotifyMode.Off, $"redeem_code_notify_{game}");
    }

    /// <summary>
    /// 设置某游戏的前瞻直播兑换码通知方式。
    /// </summary>
    /// <param name="game">游戏，如 hk4e。</param>
    /// <param name="value">通知方式。</param>
    public static void SetRedeemCodeNotifyMode(string game, RedeemCodeNotifyMode value)
    {
        SetValue(value, $"redeem_code_notify_{game}");
    }


    /// <summary>
    /// 有游戏在运行时，系统通知（便笺提醒、自动签到结果、兑换码）不弹出横幅，直接进通知中心。默认开启。
    /// 活动结束提醒默认只发一次，开启时改为等游戏退出后再发（临近截止时照常进通知中心）。
    /// 设置入口在实时便笺和活动提醒的设置对话框；键名沿用最初只给便笺提醒用时的名字。
    /// </summary>
    public static bool DailyNoteNotifySilentWhenGameRunning
    {
        get => GetValue(true);
        set => SetValue(value);
    }


    /// <summary>
    /// 获取指定游戏、指定账号最近一次成功领取免费时长的云游戏日历日（见 <see cref="Features.CloudGame.CloudGameFreeTimeSchedule.GetServerDate"/>）。
    /// 钱包接口不下发「今天是否已领」，只能由本机记账避免同一天重复领取。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="accountId">通行证账号 ID。免费时长按账号发放，换账号必须重新领。</param>
    /// <returns>已领日期；从未领过或记录损坏时为 null。</returns>
    public static DateOnly? GetCloudGameFreeTimeClaimedDate(GameBiz biz, string accountId)
    {
        string? value = GetValue<string>(default, $"{CloudGameFreeTimeClaimedDateKeyPrefix}{biz}_{accountId}");
        if (DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            return date;
        }
        return null;
    }


    /// <summary>
    /// 记录指定游戏、指定账号成功领取免费时长的云游戏日历日。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="accountId">通行证账号 ID。</param>
    /// <param name="date">云游戏日历日。</param>
    public static void SetCloudGameFreeTimeClaimedDate(GameBiz biz, string accountId, DateOnly date)
    {
        SetValue(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), $"{CloudGameFreeTimeClaimedDateKeyPrefix}{biz}_{accountId}");
    }


    /// <summary>
    /// 获取云游戏弹层当前选中的通行证账号 ID。用户可能在云游戏客户端里登过多个通行证，
    /// 这里记住上次查的是哪个。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>账号 ID；从未选过时为 null（由调用方回落到第一个可用账号）。</returns>
    public static string? GetCloudGameSelectedAccount(GameBiz biz)
    {
        return GetValue<string>(default, $"cloud_game_selected_account_{biz}");
    }


    /// <summary>
    /// 记住云游戏弹层选中的通行证账号 ID。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="accountId">账号 ID；null 表示清除。</param>
    public static void SetCloudGameSelectedAccount(GameBiz biz, string? accountId)
    {
        SetValue(accountId, $"cloud_game_selected_account_{biz}");
    }


    /// <summary>
    /// 云游戏凭证在 Setting 表中的键前缀，完整键形如 <c>cloud_game_combo_token_{biz}_{accountId}</c>。
    /// </summary>
    private const string CloudGameComboTokenKeyPrefix = "cloud_game_combo_token_";


    /// <summary>
    /// 获取指定游戏、指定米哈游通行证账号的云游戏凭证（请求头 x-rpc-combo_token 的值）。
    /// 凭证等同云游戏账号的登录态：只存本机数据库，不得写入日志。
    /// </summary>
    /// <param name="biz">游戏业务线，如 nap_cn。</param>
    /// <param name="accountId">通行证账号 ID。凭证与账号绑定，换账号必须换凭证，所以不设区服级的公共键。</param>
    /// <returns>凭证；未保存时为 null。</returns>
    public static string? GetCloudGameComboToken(GameBiz biz, string accountId)
    {
        return GetValue<string>(default, $"{CloudGameComboTokenKeyPrefix}{biz}_{accountId}");
    }


    /// <summary>
    /// 保存指定游戏、指定米哈游通行证账号的云游戏凭证。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="accountId">通行证账号 ID。</param>
    /// <param name="value">凭证；null 表示清除。</param>
    public static void SetCloudGameComboToken(GameBiz biz, string accountId, string? value)
    {
        SetValue(value, $"{CloudGameComboTokenKeyPrefix}{biz}_{accountId}");
    }


    /// <summary>
    /// 列出本机已保存过凭证的通行证账号 ID。云游戏客户端的日志会被清理或轮转，
    /// 日志里没了但本机存过的账号也应该继续可选。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>账号 ID 列表，顺序不保证。</returns>
    public static List<string> GetCloudGameComboTokenAccountIds(GameBiz biz)
    {
        string prefix = $"{CloudGameComboTokenKeyPrefix}{biz}_";
        return GetKeys(key => key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(key => key[prefix.Length..])
            .Where(id => !string.IsNullOrEmpty(id))
            .ToList();
    }


    /// <summary>
    /// 云游戏免费时长领取记录在 Setting 表中的键前缀，完整键形如 <c>cloud_game_free_time_claimed_date_{biz}_{accountId}</c>。
    /// </summary>
    private const string CloudGameFreeTimeClaimedDateKeyPrefix = "cloud_game_free_time_claimed_date_";


    /// <summary>
    /// 删除指定米哈游通行证账号在所有游戏下保存的云游戏凭证与免费时长领取记录。
    /// 凭证等同云游戏账号的登录态，账号被移除后不应继续留在本机；领取记录一并清掉，免得留下无主行。
    /// </summary>
    /// <param name="accountId">通行证账号 ID。</param>
    public static void DeleteCloudGameComboTokens(string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return;
        }
        // 键中间的 biz 段不固定，按「前缀 + _账号ID 结尾」精确匹配，不依赖已接入的区服清单
        string suffix = $"_{accountId}";
        DeleteValues(key => key.EndsWith(suffix, StringComparison.Ordinal)
                            && (key.StartsWith(CloudGameComboTokenKeyPrefix, StringComparison.Ordinal)
                                || key.StartsWith(CloudGameFreeTimeClaimedDateKeyPrefix, StringComparison.Ordinal)));
    }


    /// <summary>
    /// 删除自定义游戏按区服保存的全部设置（键形如 <c>install_path_{biz}</c>、<c>launch_profiles_extra_{biz}</c>）。
    /// 自定义游戏的区服 <c>custom_{id}</c> 删掉后不会再出现，这些行只会成为无主数据；官方区服不做处理。
    /// </summary>
    /// <param name="biz">已删除的自定义游戏区服。</param>
    public static void DeleteCustomGameSettings(GameBiz biz)
    {
        if (!biz.IsCustom)
        {
            return;
        }
        // id 是 32 位随机十六进制，按「_区服」结尾匹配不会误删其它区服的键
        string suffix = $"_{biz}";
        DeleteValues(key => key.EndsWith(suffix, StringComparison.Ordinal));
    }


    /// <summary>
    /// 获取指定游戏的安装路径。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>安装目录完整路径或 null。</returns>
    public static string? GetGameInstallPath(GameBiz biz)
    {
        return GetValue<string>(default, $"install_path_{biz}");
    }

    /// <summary>
    /// 设置指定游戏的安装路径。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">安装目录路径。</param>
    public static void SetGameInstallPath(GameBiz biz, string? value)
    {
        SetValue(value, $"install_path_{biz}");
    }


    public static bool GetGameInstallPathRemovable(GameBiz biz)
    {
        return GetValue<bool>(default, $"install_path_removable_{biz}");
    }

    public static void SetGameInstallPathRemovable(GameBiz biz, bool value)
    {
        SetValue(value, $"install_path_removable_{biz}");
    }


    /// <summary>
    /// 安装该区服时在安装对话框里是否选择了硬链接（上次的选择，不核对目录）。
    /// 继续下载、更新、预下载、修复是否沿用，还要核对 <see cref="GetGameInstallHardLinkPath"/> 是否仍是当前安装目录
    /// </summary>
    /// <param name="biz"></param>
    /// <returns>没有记录（更早版本或官方启动器安装的、安装时不能硬链接）时为 <see langword="null"/></returns>
    public static bool? GetGameInstallHardLink(GameBiz biz)
    {
        return bool.TryParse(GetValue<string>(null, $"install_hard_link_{biz}"), out bool value) ? value : null;
    }

    /// <summary>
    /// 做出 <see cref="GetGameInstallHardLink"/> 这次选择时的安装目录（与安装目录同样，便携版在可移动存储上时为相对路径）
    /// </summary>
    /// <param name="biz"></param>
    /// <returns>没有记录时为 <see langword="null"/></returns>
    public static string? GetGameInstallHardLinkPath(GameBiz biz)
    {
        return GetValue<string>(null, $"install_hard_link_path_{biz}");
    }

    /// <summary>
    /// 记录安装该区服时是否选择了硬链接及当时的安装目录，<paramref name="value"/> 为 <see langword="null"/> 时一并清除
    /// </summary>
    /// <param name="biz"></param>
    /// <param name="value"></param>
    /// <param name="installPath">本次安装目录</param>
    public static void SetGameInstallHardLink(GameBiz biz, bool? value, string? installPath)
    {
        SetValue(value?.ToString(), $"install_hard_link_{biz}");
        SetValue(value is null ? null : installPath, $"install_hard_link_path_{biz}");
    }

    /// <summary>
    /// 获取指定游戏上一次被清除的安装路径，供自动查找找回。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>清除前保存的路径（可移动存储上为相对路径）或 null。</returns>
    public static string? GetLastGameInstallPath(GameBiz biz)
    {
        return GetValue<string>(default, $"last_install_path_{biz}");
    }

    /// <summary>
    /// 设置指定游戏上一次被清除的安装路径。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">清除前保存的路径。</param>
    public static void SetLastGameInstallPath(GameBiz biz, string? value)
    {
        SetValue(value, $"last_install_path_{biz}");
    }


    public static bool GetEnableThirdPartyTool(GameBiz biz)
    {
        return GetValue<bool>(default, $"enable_third_party_tool_{biz}");
    }

    public static void SetEnableThirdPartyTool(GameBiz biz, bool value)
    {
        SetValue(value, $"enable_third_party_tool_{biz}");
    }


    public static string? GetThirdPartyToolPath(GameBiz biz)
    {
        return GetValue<string>(default, $"third_party_tool_path_{biz}");
    }

    public static void SetThirdPartyToolPath(GameBiz biz, string? value)
    {
        SetValue(value, $"third_party_tool_path_{biz}");
    }


    public static string? GetStartArgument(GameBiz biz)
    {
        return GetValue<string>(default, $"start_argument_{biz}");
    }

    public static void SetStartArgument(GameBiz biz, string? value)
    {
        SetValue(value, $"start_argument_{biz}");
    }


    /// <summary>
    /// 获取指定游戏的额外启动配置文件列表（不含默认配置文件，默认配置文件的数据仍存于 legacy 键）。
    /// </summary>
    public static List<GameLaunchProfile> GetExtraLaunchProfiles(GameBiz biz)
    {
        var result = new List<GameLaunchProfile>();
        string? json = GetValue<string>(default, $"launch_profiles_extra_{biz}");
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }
        List<GameLaunchProfile>? list;
        try
        {
            list = JsonSerializer.Deserialize<List<GameLaunchProfile>>(json, JsonSerializerOptions);
        }
        catch
        {
            return result;
        }
        if (list is null)
        {
            return result;
        }
        // 仅接受 config2…configN：唯一、不与 config1 冲突，无数量上限。
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { GameLaunchProfile.DefaultId };
        foreach (GameLaunchProfile p in list)
        {
            p.Id = GameLaunchProfile.NormalizeId(p.Id);
            if (string.IsNullOrEmpty(p.Id) || used.Contains(p.Id) || !GameLaunchProfile.IsKnownId(p.Id) || GameLaunchProfile.IsDefaultId(p.Id))
            {
                p.Id = GameLaunchProfile.GetNextAvailableId(used);
                // Id 被重分配后清空名称，由界面按 configN →「配置文件 N」重新生成
                p.Name = "";
            }
            used.Add(p.Id);
            result.Add(p);
        }
        return result;
    }


    /// <summary>
    /// 按内部名获取额外启动配置文件。null/空/none/config1/未找到 时返回 null（config1 由调用方读 legacy 键）。
    /// </summary>
    public static GameLaunchProfile? GetLaunchProfileById(GameBiz biz, string? id)
    {
        id = GameLaunchProfile.NormalizeId(id);
        if (string.IsNullOrEmpty(id) || GameLaunchProfile.IsNoneId(id) || GameLaunchProfile.IsDefaultId(id))
        {
            return null;
        }
        foreach (GameLaunchProfile p in GetExtraLaunchProfiles(biz))
        {
            if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }
        return null;
    }

    /// <summary>
    /// 保存指定游戏的额外启动配置文件列表（不含默认配置文件）。
    /// </summary>
    public static void SetExtraLaunchProfiles(GameBiz biz, List<GameLaunchProfile> profiles)
    {
        try
        {
            string json = JsonSerializer.Serialize(profiles ?? new List<GameLaunchProfile>(), JsonSerializerOptions);
            SetValue(json, $"launch_profiles_extra_{biz}");
        }
        catch { }
    }

    /// <summary>
    /// 获取 config1 的自定义显示名（为 null 时由界面按序号生成为「配置文件1」）。
    /// </summary>
    public static string? GetDefaultLaunchProfileName(GameBiz biz)
    {
        return GetValue<string>(default, $"launch_profile_default_name_{biz}");
    }

    /// <summary>
    /// 设置 config1 的自定义显示名。
    /// </summary>
    public static void SetDefaultLaunchProfileName(GameBiz biz, string? value)
    {
        SetValue(value, $"launch_profile_default_name_{biz}");
    }

    /// <summary>
    /// 获取 config1 绑定的登录账号游戏 UID（米游社工具箱角色）；0 表示不指定。
    /// </summary>
    public static long GetDefaultLaunchLoginUid(GameBiz biz)
    {
        return GetValue<long>(0, $"launch_profile_login_uid_{biz}");
    }

    /// <summary>
    /// 设置 config1 绑定的登录账号游戏 UID；传入 null 或 ≤0 表示清除。
    /// </summary>
    public static void SetDefaultLaunchLoginUid(GameBiz biz, long? value)
    {
        long uid = value is > 0 ? value.Value : 0;
        SetValue<long?>(uid == 0 ? null : uid, $"launch_profile_login_uid_{biz}");
    }


    /// <summary>
    /// 获取 config1 是否跳过启动时自动附加的 <c>-use-d3d12</c>。
    /// </summary>
    public static bool GetDefaultLaunchProfileSkipAutoDx12(GameBiz biz)
    {
        return GetValue<bool>(false, $"launch_profile_skip_auto_dx12_{biz}");
    }


    /// <summary>
    /// 设置 config1 是否跳过启动时自动附加的 <c>-use-d3d12</c>。
    /// </summary>
    public static void SetDefaultLaunchProfileSkipAutoDx12(GameBiz biz, bool value)
    {
        SetValue(value, $"launch_profile_skip_auto_dx12_{biz}");
    }


    /// <summary>
    /// 获取 config1 是否使用 CMD 启动游戏。
    /// </summary>
    /// <returns>未保存过时为 <c>null</c>，由调用方回退到旧全局开关 <see cref="StartGameWithCMD"/>。</returns>
    public static bool? GetDefaultLaunchProfileStartWithCmd(GameBiz biz)
    {
        string? value = GetValue<string>(default, $"launch_profile_start_with_cmd_{biz}");
        return bool.TryParse(value, out bool result) ? result : null;
    }


    /// <summary>
    /// 设置 config1 是否使用 CMD 启动游戏。
    /// </summary>
    public static void SetDefaultLaunchProfileStartWithCmd(GameBiz biz, bool value)
    {
        SetValue(value, $"launch_profile_start_with_cmd_{biz}");
    }


    /// <summary>
    /// 获取 config1 是否在启动后提高游戏的进程优先级。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    public static bool GetDefaultLaunchProfileRaisePriority(GameBiz biz)
    {
        return GetValue(false, $"launch_profile_raise_priority_{biz}");
    }


    /// <summary>
    /// 设置 config1 是否在启动后提高游戏的进程优先级。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="value">是否提高优先级。</param>
    public static void SetDefaultLaunchProfileRaisePriority(GameBiz biz, bool value)
    {
        SetValue(value, $"launch_profile_raise_priority_{biz}");
    }


    /// <summary>
    /// config1 是否已被删除。config1 的数据存在 legacy 键里，没有「不存在」这种状态，靠此标记表示；
    /// 未设置过（旧数据）时为 <see langword="false"/>，即 config1 存在。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    public static bool GetDefaultLaunchProfileDeleted(GameBiz biz)
    {
        return GetValue<bool>(false, $"launch_profile_default_deleted_{biz}");
    }


    /// <summary>
    /// 设置 config1 是否已被删除。删除时应同时调用 <see cref="ResetDefaultLaunchProfile"/> 清空数据。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="value">是否已删除。</param>
    public static void SetDefaultLaunchProfileDeleted(GameBiz biz, bool value)
    {
        SetValue(value, $"launch_profile_default_deleted_{biz}");
    }


    /// <summary>
    /// 把 config1 存在 legacy 键里的数据恢复为新建配置文件的初始值：删除 config1、以及编号空出来后重新新建 config1 时使用。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    public static void ResetDefaultLaunchProfile(GameBiz biz)
    {
        SetStartArgument(biz, null);
        SetThirdPartyToolPath(biz, null);
        SetEnableThirdPartyTool(biz, false);
        SetDefaultLaunchProfileName(biz, null);
        SetDefaultLaunchLoginUid(biz, null);
        SetDefaultLaunchProfileSkipAutoDx12(biz, false);
        // 显式写 false：与新建的其他配置文件一致，不继承旧版全局 CMD 开关
        SetDefaultLaunchProfileStartWithCmd(biz, false);
        SetDefaultLaunchProfileRaisePriority(biz, false);
    }

    /// <summary>
    /// 获取当前在启动参数编辑界面选中的配置文件内部名（configN）。
    /// </summary>
    public static string? GetSelectedLaunchProfileId(GameBiz biz)
    {
        string? id = GetValue<string>(default, $"launch_profile_selected_{biz}");
        id = GameLaunchProfile.NormalizeId(id);
        return string.IsNullOrEmpty(id) ? null : id;
    }

    /// <summary>
    /// 设置当前在启动参数编辑界面选中的配置文件内部名。
    /// </summary>
    public static void SetSelectedLaunchProfileId(GameBiz biz, string? value)
    {
        string? id = GameLaunchProfile.NormalizeId(value);
        SetValue(string.IsNullOrEmpty(id) ? null : id, $"launch_profile_selected_{biz}");
    }


    /// <summary>
    /// 获取当前生效（active）的启动方式内部名：点击「开始游戏」、以及不带 profile 参数的
    /// <c>moonward://startgame/{biz}</c>（「跟随软件设置」）均按此启动。
    /// 与编辑界面用的 <see cref="GetSelectedLaunchProfileId"/> 区分。
    /// 未设置、none 或无效 id 时返回 <see cref="GameLaunchProfile.NoneId"/>。
    /// </summary>
    public static string GetActiveLaunchProfileId(GameBiz biz)
    {
        string? raw = GetValue<string>(default, $"launch_profile_active_{biz}");
        if (GameLaunchProfile.IsNoneId(raw))
        {
            return GameLaunchProfile.NoneId;
        }
        string id = GameLaunchProfile.NormalizeId(raw);
        return string.IsNullOrEmpty(id) ? GameLaunchProfile.NoneId : id;
    }

    /// <summary>
    /// 设置当前生效（active）的启动方式内部名（「选择启动方式」点击「应用」后写入）。
    /// 传入空或 <see cref="GameLaunchProfile.NoneId"/> 表示「无」。
    /// </summary>
    public static void SetActiveLaunchProfileId(GameBiz biz, string? value)
    {
        if (GameLaunchProfile.IsNoneId(value))
        {
            SetValue(GameLaunchProfile.NoneId, $"launch_profile_active_{biz}");
            return;
        }
        string id = GameLaunchProfile.NormalizeId(value);
        SetValue(string.IsNullOrEmpty(id) ? GameLaunchProfile.NoneId : id, $"launch_profile_active_{biz}");
    }


    /// <summary>
    /// 解析启动方式：是否为「无」、以及对应的配置文件（config1 时 profile 为 null，由调用方读 legacy 键）。
    /// 配置文件不存在（已删除，或 URL / 快捷方式里写的编号从未建过）时按「无」启动，与「选择启动方式」下拉框此时显示「无」一致。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="profileId">启动方式 / 配置内部名；null 或 none 表示「无」。</param>
    /// <param name="useNoneLaunchMethod">为 true 时不使用任何启动参数配置（仍可应用 DX12 等全局开关）。</param>
    /// <param name="profile">额外配置文件；config1 或「无」时为 null。</param>
    public static void ResolveLaunchProfile(GameBiz biz, string? profileId, out bool useNoneLaunchMethod, out GameLaunchProfile? profile)
    {
        profile = null;
        if (GameLaunchProfile.IsNoneId(profileId))
        {
            useNoneLaunchMethod = true;
            return;
        }
        if (GameLaunchProfile.IsDefaultId(profileId))
        {
            // config1 删除后 legacy 键已清空，不能再按它启动（StartWithCmd 读不到还会回退旧全局开关）
            useNoneLaunchMethod = GetDefaultLaunchProfileDeleted(biz);
            return;
        }
        profile = GetLaunchProfileById(biz, profileId);
        // 以前找不到时 profile 为 null，会被当成 config1 启动；config1 也可删除后不能再这样回退
        useNoneLaunchMethod = profile is null;
    }


    /// <summary>
    /// 获取指定游戏是否使用无边框（Popup）窗口模式。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    public static bool GetUsePopupWindow(GameBiz biz)
    {
        return GetValue<bool>(false, $"use_popup_window_{biz}");
    }

    /// <summary>
    /// 设置指定游戏是否使用无边框（Popup）窗口模式。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">是否启用。</param>
    public static void SetUsePopupWindow(GameBiz biz, bool value)
    {
        SetValue(value, $"use_popup_window_{biz}");
    }


    /// <summary>
    /// 获取指定游戏在抽卡记录页面最后查看的 UID。
    /// </summary>
    public static long GetLastUidInGachaLogPage(GameBiz biz)
    {
        return GetValue<long>(default, $"last_gacha_uid_{biz}");
    }

    /// <summary>
    /// 保存指定游戏在抽卡记录页面最后查看的 UID。
    /// </summary>
    public static void SetLastUidInGachaLogPage(GameBiz biz, long value)
    {
        SetValue(value, $"last_gacha_uid_{biz}");
    }


    /// <summary>
    /// 获取首页便笺、签到卡片显示的角色 UID；0 表示没在首页选过，跟随米游社工具箱当前选中的角色。
    /// </summary>
    /// <remarks>与工具箱的 <c>last_select_game_record_role_{biz}</c> 分开存，在首页切换不影响工具箱。</remarks>
    public static long GetHomeRoleUid(GameBiz biz)
    {
        return GetValue<long>(0, $"home_role_uid_{biz}");
    }

    /// <summary>
    /// 保存首页便笺、签到卡片显示的角色 UID。
    /// </summary>
    public static void SetHomeRoleUid(GameBiz biz, long value)
    {
        SetValue(value, $"home_role_uid_{biz}");
    }


    /// <summary>
    /// 获取用户给米游社 / HoYoLAB 账号起的备注，登录了多个账号时用来区分。
    /// </summary>
    /// <remarks>不放进 <c>GameRecordUser</c> 表：那张表每次刷新账号信息都会整行覆盖。</remarks>
    /// <param name="isHoyolab">是否国际服账号。</param>
    /// <param name="accountId">通行证 ID。</param>
    /// <returns>备注；没有设置时为 null。</returns>
    public static string? GetGameRecordAccountRemark(bool isHoyolab, string accountId)
    {
        return GetValue<string>(null, $"game_record_account_remark_{(isHoyolab ? "hoyolab" : "hyperion")}_{accountId}");
    }

    /// <summary>
    /// 保存账号备注，null 表示清除。
    /// </summary>
    /// <inheritdoc cref="GetGameRecordAccountRemark"/>
    public static void SetGameRecordAccountRemark(bool isHoyolab, string accountId, string? value)
    {
        SetValue(value, $"game_record_account_remark_{(isHoyolab ? "hoyolab" : "hyperion")}_{accountId}");
    }


    [Obsolete("已不用")]
    public static GameBiz GetLastRegionOfGame(GameBiz game)
    {
        return GetValue<GameBiz>(default, $"last_region_of_{game}");
    }

    [Obsolete("已不用")]
    public static void SetLastRegionOfGame(GameBiz game, GameBiz value)
    {
        SetValue(value, $"last_region_of_{game}");
    }

    //记住用户在这个游戏里“选择了哪些卡池来显示统计”。
    /// <summary>
    /// 获取指定游戏在抽卡统计页面显示哪些卡池的逗号分隔字符串。
    /// </summary>
    public static string? GetDisplayGachaBanners(GameBiz biz)
    {
        return GetValue<string>(default, $"display_gacha_banners_{biz}");
    }

    public static void SetDisplayGachaBanners(GameBiz biz, string value)
    {
        SetValue(value, $"display_gacha_banners_{biz}");
    }


    /// <summary>
    /// 抽卡统计卡片的自定义排列次序（卡池类型逗号串），按游戏持久化；拖拽换位后保存，刷新数据后据此还原相对位置。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    public static string? GetGachaCardOrder(GameBiz biz)
    {
        return GetValue<string>(default, $"gacha_card_order_{biz}");
    }

    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">卡池类型逗号串。</param>
    public static void SetGachaCardOrder(GameBiz biz, string value)
    {
        SetValue(value, $"gacha_card_order_{biz}");
    }


    /// <summary>抽卡记录页「每页卡池数」的默认值：默认窗口宽度下均分 4 张正好是卡片的默认宽度。</summary>
    public const int DefaultGachaCardsPerPage = 4;


    /// <summary>抽卡记录紧凑视图「每行图标数」的默认值：卡片默认宽度下每行 5 个，方块约 44。</summary>
    public const int DefaultGachaCompactColumns = 5;


    /// <summary>
    /// 抽卡记录页一页展示的卡池数，按游戏持久化：卡片按视口宽度均分，不窄于默认宽度。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>每页卡池数；未设置时为 <see cref="DefaultGachaCardsPerPage"/>。</returns>
    public static int GetGachaCardsPerPage(GameBiz biz)
    {
        return GetValue<int>(DefaultGachaCardsPerPage, $"gacha_cards_per_page_{biz}");
    }

    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">每页卡池数。</param>
    public static void SetGachaCardsPerPage(GameBiz biz, int value)
    {
        SetValue(value, $"gacha_cards_per_page_{biz}");
    }


    /// <summary>
    /// 抽卡记录紧凑视图每行图标数，按游戏持久化：方块拉宽铺满一行，窄到放不下时自动少放。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <returns>每行图标数；未设置时为 <see cref="DefaultGachaCompactColumns"/>。</returns>
    public static int GetGachaCompactColumns(GameBiz biz)
    {
        return GetValue<int>(DefaultGachaCompactColumns, $"gacha_compact_columns_{biz}");
    }

    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">每行图标数。</param>
    public static void SetGachaCompactColumns(GameBiz biz, int value)
    {
        SetValue(value, $"gacha_compact_columns_{biz}");
    }


    /// <summary>
    /// 获取指定游戏的外部截图文件夹路径。
    /// </summary>
    public static string? GetExternalScreenshotFolder(GameBiz biz)
    {
        return GetValue<string>(default, $"external_screenshot_folder_{biz}");
    }

    /// <summary>
    /// 设置指定游戏的外部截图文件夹路径。
    /// </summary>
    public static void SetExternalScreenshotFolder(GameBiz biz, string? value)
    {
        SetValue(value, $"external_screenshot_folder_{biz}");
    }


    public static string? GetGameBackgroundIds(GameBiz biz)
    {
        return GetValue<string>(default, $"game_background_ids_{biz}");
    }

    public static void SetGameBackgroundIds(GameBiz biz, string? value)
    {
        SetValue(value, $"game_background_ids_{biz}");
    }


    /// <summary>
    /// 启用 DX12
    /// </summary>
    public static bool GetEnableDX12(GameBiz biz)
    {
        return GetValue<bool>(default, $"enable_dx12_{biz}");
    }

    /// <summary>
    /// 启用 DX12
    /// </summary>
    public static void SetEnableDX12(GameBiz biz, bool value)
    {
        SetValue(value, $"enable_dx12_{biz}");
    }

    /// <summary>
    /// 上次接口返回的「当前显卡可切换 DX12」，启动时先按它显示 DX12 选项，不等接口返回
    /// </summary>
    public static bool GetDX12SwitchAvailable(GameBiz biz)
    {
        return GetValue<bool>(default, $"dx12_switch_available_{biz}");
    }

    /// <summary>
    /// 上次接口返回的「当前显卡可切换 DX12」，启动时先按它显示 DX12 选项，不等接口返回
    /// </summary>
    public static void SetDX12SwitchAvailable(GameBiz biz, bool value)
    {
        SetValue(value, $"dx12_switch_available_{biz}");
    }


    /// <summary>
    /// 预约中游戏详情页宣传视频的音量（0-100），默认 100。
    /// </summary>
    public static int ReservationVideoVolume
    {
        get => Math.Clamp(GetValue(100), 0, 100);
        set => SetValue(Math.Clamp(value, 0, 100));
    }

    /// <summary>
    /// 预约中游戏详情页宣传视频是否静音。
    /// </summary>
    public static bool ReservationVideoMuted
    {
        get => GetValue<bool>();
        set => SetValue(value);
    }


    /// <summary>
    /// 获取指定游戏的背景视频音量（0-100）。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    public static int GetVideoBgVolume(GameBiz biz)
    {
        return Math.Clamp(GetValue(0, $"video_bg_volume_{biz}"), 0, 100);
    }

    /// <summary>
    /// 设置指定游戏的背景视频音量（0-100）。
    /// </summary>
    /// <param name="biz">游戏业务线。</param>
    /// <param name="value">音量值。</param>
    public static void SetVideoBgVolume(GameBiz biz, int value)
    {
        SetValue(value, $"video_bg_volume_{biz}");
    }


    #endregion



    #region Setting Method（设置读写核心实现）


    /// <summary>
    /// 内存中的设置缓存（Key → Value 字符串）。
    /// </summary>
    private static Dictionary<string, string?> _settingCache;


    /// <summary>
    /// 初始化设置缓存（从数据库 Setting 表一次性加载所有键值对）。
    /// </summary>
    private static void InitializeSettingProvider()
    {
        try
        {
            if (_settingCache is null)
            {
                using var dapper = DatabaseService.CreateConnection();
                _settingCache = dapper.Query<(string Key, string? Value)>("SELECT Key, Value FROM Setting;").ToDictionary(x => x.Key, x => x.Value);
            }
        }
        catch { }
    }


    /// <summary>
    /// 获取指定 Key 的设置值（泛型自动转换）。
    /// 优先从内存缓存读取，未命中时从数据库读取并回填缓存。
    /// </summary>
    /// <typeparam name="T">目标类型（通过 TypeConverter 转换）。</typeparam>
    /// <param name="defaultValue">当 Key 不存在或转换失败时返回的默认值。</param>
    /// <param name="key">设置键名。通常由 [CallerMemberName] 自动传入属性名，也可手动指定（用于 per-game 动态设置）。</param>
    /// <returns>转换后的值或 defaultValue。</returns>
    public static T? GetValue<T>(T? defaultValue = default, [CallerMemberName] string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return defaultValue;
        }
        if (string.IsNullOrWhiteSpace(UserDataFolder))
        {
            return defaultValue;
        }
        InitializeSettingProvider();
        if (_settingCache is null)
        {
            return defaultValue;
        }
        try
        {
            if (_settingCache.TryGetValue(key, out string? value))
            {
                return ConvertFromString(value, defaultValue);
            }
            using var dapper = DatabaseService.CreateConnection();
            value = dapper.QueryFirstOrDefault<string>("SELECT Value FROM Setting WHERE Key=@key LIMIT 1;", new { key });
            _settingCache[key] = value;
            return ConvertFromString(value, defaultValue);
        }
        catch
        {
            return defaultValue;
        }
    }


    /// <summary>
    /// 将字符串值通过 TypeConverter 转换为目标类型 T。
    /// </summary>
    /// <typeparam name="T">目标类型。</typeparam>
    /// <param name="value">数据库/缓存中的字符串值。</param>
    /// <param name="defaultValue">转换失败时的回退值。</param>
    private static T? ConvertFromString<T>(string? value, T? defaultValue = default)
    {
        if (value is null)
        {
            return defaultValue;
        }
        var converter = TypeDescriptor.GetConverter(typeof(T));
        if (converter == null)
        {
            return defaultValue;
        }
        return (T?)converter.ConvertFromString(value);
    }


    /// <summary>
    /// 设置指定 Key 的值（会写入数据库并更新内存缓存）。
    /// 如果新值与缓存中的值相同则跳过写入。
    /// </summary>
    /// <typeparam name="T">值类型。</typeparam>
    /// <param name="value">要保存的值（会调用 ToString() 持久化）。</param>
    /// <param name="key">设置键名（通常由 CallerMemberName 提供）。</param>
    public static void SetValue<T>(T? value, [CallerMemberName] string? key = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(UserDataFolder))
        {
            return;
        }
        InitializeSettingProvider();
        if (_settingCache is null)
        {
            return;
        }
        try
        {
            string? val = value?.ToString();
            if (_settingCache.TryGetValue(key, out string? cacheValue) && cacheValue == val)
            {
                return;
            }
            _settingCache[key] = val;
            using var dapper = DatabaseService.CreateConnection();
            dapper.Execute("INSERT OR REPLACE INTO Setting (Key, Value) VALUES (@key, @val);", new { key, val });
        }
        catch { }
    }


    /// <summary>
    /// 删除 Setting 表中所有记录（危险操作，主要用于重置或测试）。
    /// </summary>
    public static void DeleteAllSettings()
    {
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            dapper.Execute("DELETE FROM Setting WHERE TRUE;");
        }
        catch { }
    }


    /// <summary>
    /// 删除全部满足条件的设置项，数据库与内存缓存一并清除。
    /// </summary>
    /// <param name="predicate">按设置键判断是否删除。</param>
    /// <summary>
    /// 按谓词筛出 Setting 表中的键名。缓存已载入整张表，直接在内存里筛，不依赖 LIKE 的通配符语义。
    /// </summary>
    /// <param name="predicate">键名筛选条件。</param>
    /// <returns>匹配的键名；设置未就绪时为空列表。</returns>
    private static List<string> GetKeys(Func<string, bool> predicate)
    {
        if (string.IsNullOrWhiteSpace(UserDataFolder))
        {
            return [];
        }
        InitializeSettingProvider();
        if (_settingCache is null)
        {
            return [];
        }
        return _settingCache.Keys.Where(predicate).ToList();
    }


    private static void DeleteValues(Func<string, bool> predicate)
    {
        if (string.IsNullOrWhiteSpace(UserDataFolder))
        {
            return;
        }
        InitializeSettingProvider();
        if (_settingCache is null)
        {
            return;
        }
        try
        {
            // 缓存在初始化时已载入整张 Setting 表，直接在内存里筛键，避免依赖 LIKE 的通配符语义
            List<string> keys = _settingCache.Keys.Where(predicate).ToList();
            if (keys.Count == 0)
            {
                return;
            }
            using var dapper = DatabaseService.CreateConnection();
            dapper.Execute("DELETE FROM Setting WHERE Key=@key;", keys.Select(x => new { key = x }));
            foreach (string key in keys)
            {
                _settingCache.Remove(key);
            }
        }
        catch { }
    }


    /// <summary>
    /// 清空内存设置缓存（下次 GetValue 时会重新从数据库加载）。
    /// </summary>
    public static void ClearCache()
    {
        _settingCache.Clear();
    }


    #endregion


}

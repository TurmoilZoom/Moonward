using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Starward.Core.Gacha.Genshin;
using Starward.Core.Gacha.StarRail;
using Starward.Core.Gacha.ZZZ;
using Starward.Core.GameNotice;
using Starward.Core.Blackboard;
using Starward.Core.CloudGame;
using Starward.Core.GameRecord;
using Starward.Core.HoYoPlay;
using Starward.Core.MiyoLive;
using Starward.Core.SelfQuery;
using Starward.Features.RedeemCode;
using Starward.Features.TimeNode;
using Starward.Features.Background;
using Starward.Features.CloudBackup;
using Starward.Features.CloudGame;
using Starward.Features.Codec;
using Starward.Features.Database;
using Starward.Features.Feedback;
using Starward.Features.Gacha;
using Starward.Features.Gacha.UIGF;
using Starward.Features.Gacha.ZZZGachaToolbox;
using Starward.Features.GameInstall;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord;
using Starward.Features.GameRecord.AutoRefresh;
using Starward.Features.GameRecord.ActivityCalendar;
using Starward.Features.GameRecord.DailyNote.Notify;
using Starward.Features.GameRecord.SignIn;
using Starward.Features.HoYoPlay;
using Starward.Features.LanSync;
using Starward.Features.PlayTime;
using Starward.Features.RPC;
using Starward.Features.Screenshot;
using Starward.Features.SelfQuery;
using Starward.Features.Startup;
using Starward.Features.Update;
using Starward.Setup.Core;
using System;
using System.IO;
using System.Net;
using System.Net.Http;

namespace Starward;

public static partial class AppConfig
{

    private static IServiceProvider _serviceProvider;


    /// <summary>
    /// 构建并缓存 IServiceProvider（仅首次调用时执行）。
    /// 负责注册所有核心服务（Client、Service、HttpClient 等）。
    /// </summary>
    private static void BuildServiceProvider()
    {
        if (_serviceProvider == null)
        {
            var logFolder = Path.Combine(CacheFolder, "log");
            Directory.CreateDirectory(logFolder);
            LogFile = Path.Combine(logFolder, $"Moonward_{DateTime.Now:yyMMdd}.log");
            Log.Logger = new LoggerConfiguration().WriteTo.File(path: LogFile, shared: true, outputTemplate: $$"""[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u4}] [{{Path.GetFileName(Environment.ProcessPath)}} ({{Environment.ProcessId}})] {SourceContext}{NewLine}{Message}{NewLine}{Exception}{NewLine}""")
                                                  .Enrich.FromLogContext()
                                                  .CreateLogger();
            Log.Information($"Welcome to Moonward v{AppVersion}\r\nSystem: {Environment.OSVersion}\r\nCommand Line: {GameLauncherService.MaskLoginAuthTicket(Environment.CommandLine)}");
            Starward.RPC.Telemetry.Initialize(logFolder, "app", AppVersion);

            var sc = new ServiceCollection();
            sc.AddMemoryCache();
            sc.AddLogging(c => c.AddSerilog(Log.Logger));
            sc.AddHttpClient().ConfigureHttpClientDefaults(ConfigDefaultHttpClient);

            sc.AddSingleton<HoYoPlayClient>();
            sc.AddSingleton<GameNoticeClient>();
            sc.AddSingleton<HoYoPlayService>();
            sc.AddSingleton<BackgroundService>();
            sc.AddSingleton<VideoTranscodeService>();
            sc.AddSingleton<FavorWallpaperService>();
            sc.AddSingleton<GameLauncherService>();
            sc.AddSingleton<GamePackageService>();
            sc.AddSingleton<PlayTimeRecordService>();
            sc.AddSingleton<PlayTimeStatsService>();
            // 局域网同步：共享本机快照 / 从其他设备拉取并增量合并（不含账号 Cookie）
            sc.AddSingleton<LanSyncService>();
            // 云备份：手动备份后上传到用户自己的 WebDAV 服务，还原时可下载
            sc.AddSingleton<CloudBackupService>();
            sc.AddSingleton<GameNoticeService>();

            sc.AddSingleton<GenshinGachaClient>();
            sc.AddSingleton<StarRailGachaClient>();
            sc.AddSingleton<ZZZGachaClient>();
            sc.AddSingleton<GenshinGachaService>();
            sc.AddSingleton<StarRailGachaService>();
            sc.AddSingleton<ZZZGachaService>();
            sc.AddSingleton<GachaItemNameService>();
            sc.AddSingleton<UIGFGachaService>();
            sc.AddSingleton<GenshinBeyondGachaClient>();
            sc.AddSingleton<GenshinBeyondGachaService>();
            // 维护者：将 ZZZ 抽卡元数据提交到 GitHub metadata 分支（PAT 走 PasswordVault）
            sc.AddSingleton<ZZZGachaMetadataPublishService>();
            // 维护者：每天定时获取并提交上述元数据（需有写入权限的 PAT），优先级低于签到等其他后台自动任务
            sc.AddSingleton<ZZZGachaMetadataAutoPublishService>();

            sc.AddSingleton<HoyolabClient>();
            sc.AddSingleton<HyperionClient>();
            // 国服 passport 换票 / 短信登录；Cookie 静默刷新依赖其 stoken 接口
            sc.AddSingleton<Starward.Core.GameRecord.Passport.MihoyoPassportClient>();
            sc.AddSingleton<GameRecordCookieRefreshService>();
            // 国际服 passport 密码登录 / stoken 换票；国际服 Cookie 静默刷新也用它
            sc.AddSingleton<Starward.Core.GameRecord.Passport.HoyoversePassportClient>();
            sc.AddSingleton<GameRecordService>();
            sc.AddSingleton<CaptchaLoginService>();
            sc.AddSingleton<GlobalPasswordLoginService>();
            // 每日签到：业务编排 + 常驻循环（启动先签一轮，之后跨日再签）
            sc.AddSingleton<SignInService>();
            sc.AddSingleton<AutoSignInService>();
            // 自动更新战绩：启动时检查一次到期的账号+板块并补档；进程常驻期间不跨日再跑（与自动签到不同）
            sc.AddSingleton<AutoRecordRefreshService>();
            // 实时便笺提醒：常驻检查各账号便笺，达到阈值时发 Windows 系统通知
            sc.AddSingleton<DailyNoteNotifyService>();
            sc.AddSingleton<ActivityReminderService>();

            // 首页时间节点：百科 blackboard 卡池 / 活动倒计时（公开接口，无 Cookie）
            sc.AddSingleton<BlackboardClient>();
            sc.AddSingleton<TimeNodeService>();

            // 首页兑换码：国服前瞻直播 miyolive（公开接口，无 Cookie，只展示）
            sc.AddSingleton<MiyoLiveClient>();
            sc.AddSingleton<RedeemCodeService>();
            // 兑换码放出时发系统通知：常驻，按游戏开关，直播期间每分钟查一次
            sc.AddSingleton<RedeemCodeNotifyService>();

            // 云游戏可用时长：凭证由当前登录账号的通行证 stoken 自动换取，无需用户手动输入
            sc.AddSingleton<CloudGameClient>();
            sc.AddSingleton<CloudGameClientCredentialProvider>();
            sc.AddSingleton<CloudGameWalletService>();
            sc.AddSingleton<AutoCloudGameFreeTimeService>();

            sc.AddSingleton<SelfQueryClient>();
            sc.AddSingleton<SelfQueryService>();

            // ReleaseClient 只用于从 GitHub 拉取发行说明（更新本身由 Velopack 负责），用默认 HttpClient 即可。
            sc.AddHttpClient<ReleaseClient>();
            // 发行说明窗口与更新窗口共用的发行版本列表（落盘缓存，避开 GitHub 匿名限流）
            sc.AddSingleton<ReleaseNotesService>();
            sc.AddSingleton<UpdateService>();

            sc.AddSingleton<RpcService>();
            sc.AddSingleton<GameInstallService>();

            sc.AddSingleton<GameAuthLoginService>();

            sc.AddSingleton<IssueReportService>();

            sc.AddSingleton<ScreenCaptureService>();

            // 命令行启动模式处理器（职责链）：注册顺序即匹配优先级，由 App.OnLaunched 在环境初始化后依次询问。
            sc.AddSingleton<IStartupHandler, RpcStartupHandler>();
            sc.AddSingleton<IStartupHandler, FrameRateAccessStartupHandler>();
            sc.AddSingleton<IStartupHandler, FirewallAccessStartupHandler>();
            sc.AddSingleton<IStartupHandler, GamePriorityStartupHandler>();
            sc.AddSingleton<IStartupHandler, PlayTimeStartupHandler>();
            sc.AddSingleton<IStartupHandler, StartGameStartupHandler>();
            sc.AddSingleton<IStartupHandler, UrlProtocolStartupHandler>();
            sc.AddSingleton<IStartupHandler, NotificationActivationStartupHandler>();

            _serviceProvider = sc.BuildServiceProvider();
        }
    }

    /// <summary>
    /// 获取指定类型的服务实例（通过内部 DI 容器）。
    /// 首次调用时会触发 BuildServiceProvider。
    /// </summary>
    /// <typeparam name="T">要获取的服务类型。</typeparam>
    /// <returns>服务实例（非空）。</returns>
    public static T GetService<T>()
    {
        BuildServiceProvider();
        return _serviceProvider.GetService<T>()!;
    }

    /// <summary>
    /// 获取指定类型的 ILogger 实例。
    /// </summary>
    /// <typeparam name="T">日志类别类型（通常是当前类）。</typeparam>
    public static ILogger<T> GetLogger<T>()
    {
        BuildServiceProvider();
        return _serviceProvider.GetService<ILogger<T>>()!;
    }

    /// <summary>
    /// 创建一个新的 SQLite 数据库连接（委托给 DatabaseService）。
    /// </summary>
    public static SqliteConnection CreateDatabaseConnection()
    {
        return DatabaseService.CreateConnection();
    }


    /// <summary>
    /// 为普通的 HttpClient 配置默认设置（User-Agent、HTTP 版本策略、自动解压、多路复用等）。
    /// 由 <c>sc.AddHttpClient().ConfigureHttpClientDefaults(...)</c> 调用。
    /// </summary>
    /// <param name="builder">IHttpClientBuilder。</param>
    private static void ConfigDefaultHttpClient(this IHttpClientBuilder builder)
    {
        builder.RemoveAllLoggers();
        builder.ConfigureHttpClient(client =>
        {
            client.DefaultRequestHeaders.Clear();
#if DEBUG
            client.DefaultRequestHeaders.Add("User-Agent", $"Moonward.Debug/{AppVersion}");
#else
            client.DefaultRequestHeaders.Add("User-Agent", $"Moonward/{AppVersion}");
#endif
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
        });
        builder.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            EnableMultipleHttp2Connections = true,
            EnableMultipleHttp3Connections = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        });
    }

}
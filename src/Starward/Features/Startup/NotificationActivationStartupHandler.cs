using Serilog;
using Starward.Core;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord.ActivityCalendar;
using Starward.Features.GameRecord;
using Starward.Features.GameSelector;
using Starward.Features.Notification;
using Starward.Features.UrlProtocol;
using Starward.Helpers;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.Startup;

/// <summary>
/// 点击系统通知后的协议激活（见 <see cref="NotificationActivation"/>）：
/// <c>moonward-notify://open/?biz=…</c> 打开主窗口，<c>moonward-notify://copy/?text=…</c>（通知按钮）复制文本，
/// <c>moonward-notify://calendar/?…</c> 查看活动或启动游戏，
/// <c>moonward-notify://transfer/?…</c> 打开局域网传输窗口。
/// <para>
/// 通知平台总以普通权限拉起本进程，常驻实例却可能是提权的，所以不走 <c>AppInstance.RedirectActivationToAsync</c>，
/// 而是经 <see cref="ResidentInstanceMessenger"/>（已放行低 → 高的 <c>WM_COPYDATA</c>）请常驻实例打开主窗口，随后退出。
/// 没有常驻实例时（Moonward 已退出、点的是通知中心里的旧通知）放行，本进程照常启动并打开主窗口。
/// </para>
/// <para>
/// 复制不经常驻实例：本进程自己写剪贴板并 Flush 后退出，Moonward 已经退出时点通知中心里的旧通知也能复制。
/// </para>
/// </summary>
internal sealed class NotificationActivationStartupHandler : IStartupHandler
{

    public bool CanHandle(StartupContext context) =>
        context.Args is [var arg, ..] && NotificationActivation.IsActivationArgument(arg);


    public async Task<StartupOutcome> HandleAsync(StartupContext context)
    {
        if (NotificationActivation.TryParseCopy(context.Args[0], out string text))
        {
            bool copied = await ClipboardHelper.SetTextAndFlushAsync(text);
            Log.Information("Notification copy button: copied {copied} ({length} chars).", copied, text.Length);
            return StartupOutcome.Exit;
        }
        if (NotificationActivation.TryParseTransfer(context.Args[0], out bool isGame, out bool isReceive))
        {
            // 没有常驻实例时传输早已结束，只打开主窗口
            return ResidentInstanceMessenger.NotifyOpenLanTransfer(isGame, isReceive) ? StartupOutcome.Exit : StartupOutcome.Continue;
        }
        if (NotificationActivation.TryParseCalendar(context.Args[0], out var calendar, out bool launch))
        {
            if (launch && ActivityReminderStore.Read(calendar.Biz, calendar.Uid).Any(x => x.Batch == calendar.Batch)
                && AppConfig.GetService<GameRecordService>().GetGameRoles(calendar.Biz).Any(x => x.Uid == calendar.Uid))
            {
                // 只从本机已发送且仍有效的通知启动，复用快捷方式的配置、运行中检查和失败提示。
                GameBiz game = SelectGameBizMessage.ResolveLaunchTarget(AppConfig.CurrentGameBiz, calendar.Biz, CanLaunch);
                string url = UrlProtocolService.BuildStartGameUrl(game, loginUid: calendar.Uid);
                if (await UrlProtocolService.HandleUrlProtocolAsync(url, context))
                {
                    return GameLaunchStartupCoordinator.ResolveOutcome(context);
                }
            }
            if (ResidentInstanceMessenger.NotifyOpenMainWindow(calendar.Biz, calendar.Uid, calendar.Batch))
            {
                return StartupOutcome.Exit;
            }
            context.CalendarTarget = calendar;
            AppConfig.CurrentGameBiz = SelectGameBizMessage.ResolveTarget(AppConfig.CurrentGameBiz, calendar.Biz);
            return StartupOutcome.Continue;
        }
        NotificationActivation.TryParseOpen(context.Args[0], out GameBiz? biz, out long uid);
        if (ResidentInstanceMessenger.NotifyOpenMainWindow(biz, uid))
        {
            return StartupOutcome.Exit;
        }
        // 主窗口建好后游戏选择器按「当前游戏」设置初始化，先写进去
        if (biz is { } target && target.IsKnown())
        {
            AppConfig.CurrentGameBiz = SelectGameBizMessage.ResolveTarget(AppConfig.CurrentGameBiz, target);
        }
        return StartupOutcome.Continue;
    }


    /// <summary>按当前生效的启动配置判断区服能否启动。自定义启动程序（如胡桃）不需要登记安装目录。</summary>
    /// <param name="biz">区服。</param>
    /// <returns>已安装，或启用并填写了自定义启动程序时为 true。</returns>
    private static bool CanLaunch(GameBiz biz)
    {
        if (GameLauncherService.GetGameInstallPath(biz) is not null)
        {
            return true;
        }
        AppConfig.ResolveLaunchProfile(biz, AppConfig.GetActiveLaunchProfileId(biz), out bool useNone, out GameLaunchProfile? profile);
        return !useNone
            && (profile?.EnableThirdPartyTool ?? AppConfig.GetEnableThirdPartyTool(biz))
            && !string.IsNullOrWhiteSpace(profile is null ? AppConfig.GetThirdPartyToolPath(biz) : profile.ThirdPartyToolPath);
    }

}

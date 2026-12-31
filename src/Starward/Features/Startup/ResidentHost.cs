using Microsoft.UI.Dispatching;
using Serilog;
using Starward.Features.CloudGame;
using Starward.Features.Gacha;
using Starward.Features.Gacha.ZZZGachaToolbox;
using Starward.Features.GamepadControl;
using Starward.Features.GameRecord.AutoRefresh;
using Starward.Features.GameRecord.ActivityCalendar;
using Starward.Features.GameRecord.DailyNote.Notify;
using Starward.Features.GameRecord.SignIn;
using Starward.Features.PlayTime;
using Starward.Features.RedeemCode;
using Starward.Features.RPC;
using Starward.Features.Setting;
using Starward.Features.Update;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Startup;

/// <summary>
/// 常驻实例的后台宿主：全局热键、手柄驱动、GameBar 引导键接管、RPC 环境下发、抽卡物品名缓存、自动签到与云游戏免费时长常驻循环、实时便笺提醒、兑换码通知、后台静默更新、接续中断的游戏时长记录。
/// <para>
/// 这些职责过去全挂在 <c>MainView_Loaded</c> 上，导致仅托盘驻留（<c>--hide</c>）或快捷方式启动时统统缺席
/// —— 用户按 Alt+D 截不了图，手柄与引导键接管也不生效。现由系统托盘窗口（常驻实例中唯一必然存在
/// 且永不销毁的窗口）统一拉起，与主窗口彻底解耦。
/// </para>
/// <para>
/// 含「后台检查并静默下载更新」，但不含弹窗：展示更新说明与新版本提示都要弹 UI，
/// 仍留在 <c>MainView</c>，随主窗口激活时触发。
/// </para>
/// </summary>
internal static class ResidentHost
{

    /// <summary>保证常驻职责每个进程只启动一次。</summary>
    private static int _started;


    /// <summary>
    /// 启动常驻后台职责。幂等：多次调用只生效一次。
    /// </summary>
    /// <param name="hotkeyOwnerHandle">承载全局热键的窗口句柄，须是生命周期与进程等长的窗口（系统托盘窗口）。</param>
    /// <param name="dispatcherQueue">UI 线程调度器，供手柄模拟输入提示窗口使用。</param>
    public static void Start(nint hotkeyOwnerHandle, DispatcherQueue dispatcherQueue)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }
        try
        {
            HotkeyManager.Initialize(hotkeyOwnerHandle, dispatcherQueue);
            // 自愈：上次进程被强杀/崩溃可能把 GameBar 引导键停在「已接管」状态，
            // 当前配置并非「总是接管」时先还原，避免注册表残留导致引导键永久失灵。
            GamepadController.RestoreGamepadGuideButtonIfNotAlwaysTakenOver();
            // 接续被中断的游戏时长记录：如更新窗口点重启时 Update.exe 把记录进程一并结束了，游戏还开着。
            _ = Task.Run(() => AppConfig.GetService<PlayTimeRecordService>().ResumeInterruptedRecordings());
            // 启动时为三个游戏按当前语言确保物品名称映射缓存；首次启动/更新后会一次性迁移存量记录名称。
            _ = Task.Run(() => AppConfig.GetService<GachaItemNameService>().EnsureCurrentLanguageOnStartupAsync());
            // 启动后批量签到，并在进程常驻期间跨日再签（绝对到期 + 休眠唤醒补判）。
            AutoSignInService autoSignIn = AppConfig.GetService<AutoSignInService>();
            autoSignIn.StartResident();
            // 自动领云游戏每日免费时长：排在签到首轮之后，之后按云游戏日界（UTC+8 4:00）跨日再领。
            AutoCloudGameFreeTimeService autoCloudGameFreeTime = AppConfig.GetService<AutoCloudGameFreeTimeService>();
            autoCloudGameFreeTime.StartResident(autoSignIn.StartupBatchCompleted);
            // 实时便笺提醒：排在签到首轮之后，之后按检查间隔与推算的到点时刻常驻检查
            AppConfig.GetService<DailyNoteNotifyService>().StartResident(autoSignIn.StartupBatchCompleted);
            AppConfig.GetService<ActivityReminderService>().StartResident(autoSignIn.StartupBatchCompleted);
            // 前瞻直播兑换码通知：同样排在签到首轮之后，之后按直播开播 / 结束时间常驻检查
            AppConfig.GetService<RedeemCodeNotifyService>().StartResident(autoSignIn.StartupBatchCompleted);
            // 自动更新战绩：等前面两轮启动批量都打完再检查一次到期板块。只判这一次，不跨日重判。
            // 挂在这里而不是主窗口：用户不必开启开机自启，软件（含仅托盘驻留）跑起来就有效。
            AutoRecordRefreshService autoRecordRefresh = AppConfig.GetService<AutoRecordRefreshService>();
            autoRecordRefresh.StartStartupCheck(autoCloudGameFreeTime.StartupBatchCompleted);
            // 维护者定时提交绝区零抽卡元数据：优先级最低，排在上面这条启动链之后；未开启时只挂着等设置变化
            AppConfig.GetService<ZZZGachaMetadataAutoPublishService>().StartResident(autoRecordRefresh.StartupCheckCompleted);
            AppConfig.GetService<RpcService>().TrySetEnviromentAsync();
            // 后台驻留期间也检查并静默下载更新：仅托盘驻留或主窗口长期最小化时，
            // MainView 那条「窗口激活才查」的路径永远不会触发。
            AppConfig.GetService<UpdateService>().StartResidentSilentUpdate();
            _ = InitializeGamepadAsync(dispatcherQueue);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Start resident host");
        }
    }


    /// <summary>
    /// 初始化手柄驱动（含 GameBar 引导键 / 分享键接管）。未开启手柄支持时直接跳过。
    /// </summary>
    /// <param name="dispatcherQueue">UI 线程调度器。</param>
    private static async Task InitializeGamepadAsync(DispatcherQueue dispatcherQueue)
    {
        if (!AppConfig.EnableGamepadController)
        {
            return;
        }
        // 延后初始化，避免与首屏布局/输入抢占同一时刻
        await Task.Delay(1000);
        await Task.Run(() => GamepadController.Initialize(dispatcherQueue));
    }

}

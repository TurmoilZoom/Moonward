using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Features.Notification;
using Starward.Features.Overlay;
using Starward.Features.Startup;
using Starward.Features.TimeNode;
using Starward.Language;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Notifications;

namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>活动结束提醒。只查询开启了提醒的角色，临近到期时重新取得角色进度。</summary>
internal sealed class ActivityReminderService(GameRecordService records, ILogger<ActivityReminderService> logger)
{
    /// <summary>断网、发送失败或系统关闭通知时的重试间隔（秒）。</summary>
    private const long TransientRetry = 30 * 60;

    /// <summary>登录失效、风控等需要用户处理的错误，后台重试解决不了，拉长间隔（秒）。与便笺提醒一致。</summary>
    private const long BlockedRetry = 2 * 3600;

    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly ConcurrentDictionary<string, long> _next = new();
    /// <summary>有提醒在等游戏退出的角色，只在常驻循环里读写。</summary>
    private readonly HashSet<string> _afterGame = [];
    private int _started;


    /// <summary>配置窗口和后台使用同一批账号，按游戏、区服及 UID 区分。</summary>
    /// <returns>支持活动日历且有登录信息的角色。</returns>
    public IEnumerable<GameRecordRole> GetRoles() => records.GetAllGameRoles()
        .Where(r => r.Uid > 0 && new GameBiz(r.GameBiz).Game is GameBiz.hk4e or GameBiz.hkrpg or GameBiz.nap)
        .DistinctBy(ActivityReminderStore.RoleKey);


    /// <summary>托盘启动一次。与便笺一样排在启动批量签到之后。</summary>
    /// <param name="startup">首批自动签到的完成信号。</param>
    public void StartResident(Task startup)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _ = Task.Run(() => RunAsync(startup));
        }
    }


    /// <summary>选项变化时只唤醒对应角色。</summary>
    /// <param name="role">修改设置的角色。</param>
    public void NotifyConfigChanged(GameRecordRole role)
    {
        _next[ActivityReminderStore.RoleKey(role)] = 0;
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }


    /// <summary>按绝对时间安排下一次检查，休眠后最多五分钟重新核对到期时间。</summary>
    /// <param name="startup">签到结束信号。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task RunAsync(Task startup, CancellationToken cancellationToken = default)
    {
        // 用户手动开启时不必等待启动批次超时。
        using (var initial = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            var changed = _wake.WaitAsync(initial.Token);
            if (await Task.WhenAny(changed, startup, Task.Delay(TimeSpan.FromMinutes(15), initial.Token)) != changed)
            {
                await Task.WhenAny(changed, Task.Delay(TimeSpan.FromSeconds(30), initial.Token));
            }
            initial.Cancel();
        }
        while (!cancellationToken.IsCancellationRequested)
        {
            long wakeAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1800;
            try
            {
                foreach (var role in GetRoles())
                {
                    var options = ActivityReminderStore.Load(role);
                    if (!options.Enabled)
                    {
                        continue;
                    }
                    string key = ActivityReminderStore.RoleKey(role);
                    long next = _next.GetOrAdd(key, 0);
                    if (next <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    {
                        // 等待请求期间若用户改了设置，保留新排的立即检查。
                        _next[key] = long.MaxValue;
                        next = await CheckRoleAsync(role, options, cancellationToken);
                        _next.TryUpdate(key, next, long.MaxValue);
                        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                    }
                    wakeAt = Math.Min(wakeAt, next);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Activity reminder loop");
                wakeAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 900;
            }

            long left;
            while ((left = wakeAt - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) > 0)
            {
                if (await _wake.WaitAsync(TimeSpan.FromSeconds(Math.Min(left, _afterGame.Count > 0 ? 60 : 300)), cancellationToken))
                {
                    break;
                }
                if (_afterGame.Count > 0 && !IsSilent())
                {
                    // 重新取进度，玩家可能刚在游戏里做完
                    foreach (string key in _afterGame)
                    {
                        _next[key] = 0;
                    }
                    _afterGame.Clear();
                    break;
                }
            }
        }
    }


    /// <summary>请求新数据，过滤已提醒和已完成的活动。失败时不使用过期快照。</summary>
    /// <param name="role">战绩角色。</param>
    /// <param name="options">检查开始时的选项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>下一次检查的 Unix 秒。</returns>
    private async Task<long> CheckRoleAsync(GameRecordRole role, ActivityReminderOptions options, CancellationToken cancellationToken = default)
    {
        GameBiz biz = role.GameBiz;
        string key = ActivityReminderStore.RoleKey(role);
        _afterGame.Remove(key);
        try
        {
            // 系统关了通知就发不出去，只看本机开关，不请求接口
            if (!CanNotify(out _))
            {
                return DateTimeOffset.UtcNow.ToUnixTimeSeconds() + TransientRetry;
            }
            using var silent = records.SuppressInteractiveRiskChallenge();
            using var activity = BackgroundAutomationActivity.Enter();
            // 活动名称要直接写进通知。请求语言平时由工具箱设置，没打开过工具箱时是英文
            using var language = records.UseLanguage(CultureInfo.CurrentUICulture.Name);
            if (!biz.IsGlobalServer())
            {
                await records.EnsureHyperionDeviceFpAsync(false, cancellationToken);
            }
            List<CalendarEntry> entries = [];
            long retry = 0;
            switch (biz.Game)
            {
                case GameBiz.hk4e:
                    entries.AddRange(ActivityReminderRules.FromGenshin(await records.GetGenshinActivityCalendarAsync(role, cancellationToken)));
                    break;
                case GameBiz.hkrpg:
                    entries.AddRange(ActivityReminderRules.FromStarRail(await records.GetStarRailActivityCalendarAsync(role, cancellationToken)));
                    break;
                case GameBiz.nap:
                    if ((options.Categories & (ActivityReminderCategory.Events | ActivityReminderCategory.Other)) != 0)
                    {
                        try
                        {
                            entries.AddRange(ActivityReminderRules.FromZZZ(await records.GetZZZActivityCalendarAsync(role, cancellationToken)));
                        }
                        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                        {
                            logger.LogWarning(ex, "Fetch ZZZ activity reminders");
                            retry = GetRetryDelay(ex);
                        }
                    }
                    if (options.DaysFor(ActivityReminderCategory.Challenges) > 0)
                    {
                        var (challenges, error) = await GetZZZChallengesAsync(role, cancellationToken);
                        entries.AddRange(challenges);
                        if (error is not null)
                        {
                            retry = Math.Max(retry, GetRetryDelay(error));
                        }
                    }
                    break;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (ActivityReminderStore.Load(role) != options)
            {
                return now;
            }
            var sent = ActivityReminderStore.Read(biz, role.Uid);
            var (due, next) = ActivityReminderRules.Plan(entries, options, sent, now);
            if (IsSilent())
            {
                int count = due.Count;
                (due, next) = ActivityReminderRules.DeferWhileGaming(due, next, now);
                if (due.Count < count)
                {
                    _afterGame.Add(key);
                }
            }
            if (due.Count > 0 && !Send(role, due, now))
            {
                retry = Math.Max(retry, TransientRetry);
            }
            return retry > 0 ? Math.Min(next, now + retry) : next;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Check activity reminders ({biz}, {uid})", biz, role.Uid);
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() + GetRetryDelay(ex);
        }
    }


    /// <summary>按错误能否靠重试恢复决定间隔。</summary>
    /// <param name="ex">请求时的异常。</param>
    /// <returns>重试间隔（秒）。</returns>
    private static long GetRetryDelay(Exception ex)
        => ex is miHoYoApiException or HttpRequestException
            && MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GameRecord).RecoveryAction is not MiHoYoApiRecoveryAction.None
            ? BlockedRetry : TransientRetry;


    /// <summary>Windows 是否允许本应用发通知。</summary>
    /// <param name="setting">系统开关；首次发送前尚未创建设置项时为空，视为允许。</param>
    /// <returns>可以发送时为 true。</returns>
    private static bool CanNotify(out NotificationSetting? setting)
        => SystemNotificationService.TryGetSetting(out setting) && setting is null or NotificationSetting.Enabled;


    /// <summary>用户选了游戏运行时不弹出，且正有游戏在运行。</summary>
    /// <returns>此时发送只会进通知中心。</returns>
    private static bool IsSilent() => AppConfig.DailyNoteNotifySilentWhenGameRunning && RunningGameService.GetRunningGameCount() > 0;


    /// <summary>绝区零的周期挑战来自两份独立战绩。其中一份不可用时，另一份仍可展示和提醒。</summary>
    /// <param name="role">绝区零角色。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>当期有明确时间的挑战，以及遇到的第一个请求错误。没有开放的挑战不算错误。</returns>
    public async Task<(List<CalendarEntry> Entries, Exception? Error)> GetZZZChallengesAsync(GameRecordRole role, CancellationToken cancellationToken = default)
    {
        using var silent = records.SuppressInteractiveRiskChallenge();
        List<CalendarEntry> entries = [];
        Exception? error = null;
        try
        {
            var data = await records.GetCurrentShiyuAsync(role, cancellationToken);
            if (ActivityReminderRules.Shiyu(data, Lang.HoyolabToolboxPage_ShiyuDefense) is { } item)
            {
                entries.Add(item);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            error = ex;
            logger.LogWarning(ex, "Get Shiyu calendar");
        }
        try
        {
            var data = await records.GetCurrentDeadlyAssaultAsync(role, cancellationToken);
            var offset = TimeSpan.FromHours(TimeNodeTimeHelper.ResolveServerOffsetHours(role.GameBiz, role.Uid));
            if (ActivityReminderRules.Assault(data, offset, Lang.HoyolabToolboxPage_DeadlyAssault) is { } item)
            {
                entries.Add(item);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            error ??= ex;
            logger.LogWarning(ex, "Get Deadly Assault calendar");
        }
        return (entries, error);
    }


    /// <summary>每个角色合并一条，发送失败释放本批去重记录。系统关闭通知时不消耗提醒。</summary>
    /// <param name="role">被提醒的角色。</param>
    /// <param name="items">按截止时间排序的活动及挑战。</param>
    /// <param name="now">当前 Unix 秒。</param>
    /// <returns>是否已交给系统。</returns>
    private bool Send(GameRecordRole role, List<CalendarEntry> items, long now)
    {
        if (!CanNotify(out var setting))
        {
            return false;
        }

        GameBiz biz = role.GameBiz;
        long uid = role.Uid;
        var target = new ActivityCalendarTarget(biz, uid, Guid.NewGuid());
        string open = NotificationActivation.BuildCalendarUri(target);
        var notification = new SystemNotification
        {
            Title = string.Format(Lang.ActivityReminder_Title, biz.ToGameName(), items.Count),
            Attribution = $"{role.Nickname} · UID {uid}",
            Lines = items.Select(x => $"{x.Name} · {string.Format(Lang.ActivityCalendarPage_EndsIn, ActivityCalendarViewBuilder.FormatDuration(x.End - now))}").ToList(),
            Group = $"{role.GameBiz}_{uid}",
            Tag = $"calendar_{target.Batch:N}",
            LaunchUri = open,
            Buttons = [new(Lang.ActivityReminder_View, open), new(Lang.CmdArg_March7th_Game, NotificationActivation.BuildCalendarUri(target, launch: true))],
            SuppressPopup = IsSilent(),
        };
        ActivityReminderStore.SetBatch(biz, uid, target.Batch, items);
        bool shown = SystemNotificationService.Show(notification, () =>
        {
            ActivityReminderStore.SetBatch(biz, uid, target.Batch, null);
            _next[$"{biz}_{uid}"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + TransientRetry;
        });
        if (!shown || (setting is null && SystemNotificationService.TryGetSetting(out var after) && after is not null and not NotificationSetting.Enabled))
        {
            ActivityReminderStore.SetBatch(biz, uid, target.Batch, null);
            return false;
        }
        return true;
    }
}

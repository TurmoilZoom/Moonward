using Starward.Core;
using Starward.Core.GameRecord.Genshin.ActivityCalendar;
using Starward.Core.GameRecord.StarRail.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>每个日历条目只属于一类，账号可以同时订阅多类。</summary>
[Flags]
internal enum ActivityReminderCategory
{
    None = 0,
    Events = 1,
    Challenges = 2,
    Other = 4,
    All = Events | Challenges | Other,
}


/// <summary>按账号保存类别和各自的提前天数。关闭类别后保留天数。</summary>
internal readonly record struct ActivityReminderOptions(ActivityReminderCategory Categories, int EventDays = 1,
    int ChallengeDays = 1, int OtherDays = 1, bool Daily = false)
{
    public const int MaximumDays = 30;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Enabled => Categories != ActivityReminderCategory.None;

    /// <summary>兼容旧菜单中分别选择的 1 天或 3 天，不默认开启新类别和每日提醒。</summary>
    /// <param name="events">原限时活动设置。</param>
    /// <param name="challenges">原周期挑战设置。</param>
    /// <returns>该账号的弹窗初始设置。</returns>
    public static ActivityReminderOptions FromLegacy(int events, int challenges)
    {
        var categories = ActivityReminderCategory.None;
        if (events is 1 or 3)
        {
            categories |= ActivityReminderCategory.Events;
        }
        if (challenges is 1 or 3)
        {
            categories |= ActivityReminderCategory.Challenges;
        }
        return new(categories, events == 3 ? 3 : 1, challenges == 3 ? 3 : 1);
    }


    /// <summary>忽略未知类别，保证从数据库读到的天数在输入框范围内。</summary>
    /// <returns>有效的提醒设置。</returns>
    public ActivityReminderOptions Normalize() => new(Categories & ActivityReminderCategory.All,
        Math.Clamp(EventDays, 1, MaximumDays), Math.Clamp(ChallengeDays, 1, MaximumDays), Math.Clamp(OtherDays, 1, MaximumDays), Daily);


    /// <summary>获取某个类别的有效提前量。</summary>
    /// <param name="category">单个条目的类别。</param>
    /// <returns>提前天数，关闭时为零。</returns>
    public int DaysFor(ActivityReminderCategory category) => (Categories & category) switch
    {
        ActivityReminderCategory.Events => EventDays,
        ActivityReminderCategory.Challenges => ChallengeDays,
        ActivityReminderCategory.Other => OtherDays,
        _ => 0,
    };
}


/// <summary>本机已发送的期次和批次。旧记录没有发送时间，默认只提醒一次。</summary>
internal sealed record ActivityReminderReceipt(string Key, long End, Guid Batch, long SentAt = 0);


/// <summary>一次活动或挑战。原神常驻挑战共用 id 0，须用类型和期末时间区分。</summary>
internal sealed record CalendarEntry(string Id, string Name, long Start, long End, ActivityReminderCategory Category, bool Completed = false, bool Open = true)
{
    public string Key => $"{Id}:{End}";
}

/// <summary>按服务器时间和角色进度筛选本期提醒，时间均为 Unix 秒。</summary>
internal static class ActivityReminderRules
{
    /// <summary>游戏一直开着时，最迟在截止前这么多秒发出，不再等游戏退出。词条 ActivityReminder_SilentHint 写明了 2 小时，改动时一并更新。</summary>
    public const long LastChanceSeconds = 2 * 3600;


    /// <summary>绝区零的活动接口只有菲林数量，认不出不含抽卡奖励的活动，因此没有「其它」。</summary>
    /// <param name="biz">角色所属游戏。</param>
    /// <returns>该游戏可以订阅的类别。</returns>
    public static ActivityReminderCategory SupportedCategories(GameBiz biz) => biz.Game == GameBiz.nap
        ? ActivityReminderCategory.Events | ActivityReminderCategory.Challenges
        : ActivityReminderCategory.All;


    /// <summary>原神只检查完整奖励列表，首页展示的物品不一定是原石。</summary>
    /// <param name="data">角色活动日历。</param>
    /// <returns>含抽卡奖励的限时活动、常驻挑战和其它未完成的活动。</returns>
    public static IEnumerable<CalendarEntry> FromGenshin(GenshinActivityCalendar data)
    {
        foreach (var act in data.ActList)
        {
            if (act.Id <= 0 || act.IsFinished is not false || act.DoubleDetail is { Total: > 0, Left: <= 0 })
            {
                continue;
            }
            bool pullReward = act.RewardList.Any(r => r.ItemId is 201 or 223 or 224 && r.Num > 0);
            yield return new($"event:{act.Id}", act.Name, act.StartTimestamp, act.EndTimestamp,
                pullReward ? ActivityReminderCategory.Events : ActivityReminderCategory.Other, Open: act.Status == 2);
        }
        foreach (var act in data.FixedActList)
        {
            if (act.IsFinished is false && !string.IsNullOrEmpty(act.Type) && act.TowerDetail is not { IsUnlock: false }
                && !(act.TowerDetail is { MaxStar: > 0 } tower && tower.TotalStar >= tower.MaxStar))
            {
                yield return new($"fixed:{act.Type}", act.Name, act.StartTimestamp, act.EndTimestamp, ActivityReminderCategory.Challenges, Open: act.Status == 2);
            }
        }
    }


    /// <summary>星铁部分活动只返回主奖励，挑战进度按星数判定。</summary>
    /// <param name="data">角色活动日历。</param>
    /// <returns>限时活动、其它活动及有明确进度目标的挑战。</returns>
    public static IEnumerable<CalendarEntry> FromStarRail(StarRailActivityCalendar data)
    {
        static bool IsWarpReward(StarRailCalendarReward? reward) => reward is { ItemId: 1 or 101 or 102, Num: > 0 };
        foreach (var act in data.ActList)
        {
            if (act.Id > 0 && act.AllFinished is false && act.TimeInfo is { } time
                && act.ActTimeType != "ActTimeTypeLong")
            {
                bool pullReward = IsWarpReward(act.SpecialReward) || act.RewardList.Any(IsWarpReward);
                yield return new($"event:{act.Id}", act.Name, time.StartTs, time.EndTs,
                    pullReward ? ActivityReminderCategory.Events : ActivityReminderCategory.Other,
                    Open: !act.ActStatus.Contains("Unopened", StringComparison.OrdinalIgnoreCase));
            }
        }
        foreach (var c in data.ChallengeList)
        {
            if (c.TimeInfo is { } time && c.CurrentProgress >= 0 && c.CurrentProgress < c.TotalProgress)
            {
                yield return new($"challenge:{c.ChallengeType}:{c.GroupId}", c.Name, time.StartTs, time.EndTs,
                    ActivityReminderCategory.Challenges, Open: !c.Status.Contains("Unopened", StringComparison.OrdinalIgnoreCase));
            }
        }
    }


    /// <summary>母带不计入菲林统计。没有物品进度时只接受明确的未完成标记。</summary>
    /// <param name="act">活动日历条目。</param>
    /// <returns>是否还有可辨认的抽卡奖励。</returns>
    public static bool HasPendingZZZReward(ZZZCalendarActivity act)
        => act.IsFinished is not true &&
           ((act.MonochromeGotCnt is >= 0 && act.MonochromeGotCnt < act.MonochromeCnt)
            || act.RewardList?.Any(r => r.ItemId is 100 or 110 or 111 && r.Num > 0
                && (r.GotNum is int got ? got >= 0 && got < r.Num : act.IsFinished is false)) == true);


    /// <summary>绝区零仅需活动日历，不请求调频卡池。</summary>
    /// <param name="data">角色活动日历。</param>
    /// <returns>还有抽卡奖励的活动，或能确认未完成的其它活动。</returns>
    public static IEnumerable<CalendarEntry> FromZZZ(ZZZActivityCalendar data)
    {
        foreach (var act in data.ActivityList)
        {
            if (act.ActivityId <= 0 || act.IsFinished is true)
            {
                continue;
            }
            bool pullReward = HasPendingZZZReward(act);
            // 已领完菲林或母带的活动不降级到「其它」，没有领取数据也不能推断为未完成。
            if (!pullReward && (act.MonochromeCnt > 0 || act.RewardList?.Any(r => r.ItemId is 100 or 110 or 111 && r.Num > 0) == true
                || (act.IsFinished is not false && act.RewardList?.Any(r => r.GotNum is >= 0 && r.GotNum < r.Num) != true)))
            {
                continue;
            }
            yield return new($"event:{act.ActivityId}", act.Name, act.StartTs, act.EndTs,
                pullReward ? ActivityReminderCategory.Events : ActivityReminderCategory.Other, Open: act.State == "STATE_IN_PROGRESS");
        }
    }


    /// <summary>式舆按接口版本识别末层通关，时间使用带区服信息的 Unix 时间戳。</summary>
    /// <param name="data">当期式舆。</param>
    /// <param name="name">本地化名称。</param>
    /// <returns>当期挑战，缺少期号时为空。</returns>
    public static CalendarEntry? Shiyu(ShiyuDefenseWrapper data, string name) => data.HadalVer switch
    {
        "v2" when data.InfoV2 is { ScheduleId: > 0 } v2 => new($"shiyu:{v2.ScheduleId}", name,
            v2.BeginTime.ToUnixTimeSeconds(), v2.EndTime.ToUnixTimeSeconds(), ActivityReminderCategory.Challenges, v2.PassFifthFloor),
        "v1" when data.InfoV1 is { ScheduleId: > 0 } v1 => new($"shiyu:{v1.ScheduleId}", name,
            v1.BeginTime.ToUnixTimeSeconds(), v1.EndTime.ToUnixTimeSeconds(), ActivityReminderCategory.Challenges, v1.MaxLayer >= 7),
        _ => null,
    };


    /// <summary>危局返回区服墙钟时间，按所属服务器转换，避免受电脑时区影响。</summary>
    /// <param name="data">当期危局。</param>
    /// <param name="offset">区服 UTC 偏移。</param>
    /// <param name="name">本地化名称。</param>
    /// <returns>当期挑战，缺少期号或时间时为空。</returns>
    public static CalendarEntry? Assault(DeadlyAssaultInfo data, TimeSpan offset, string name)
    {
        if (data.ZoneId <= 0 || data.StartTime == default || data.EndTime <= data.StartTime)
        {
            return null;
        }
        // 以 6 星的菲林奖励为提醒目标，不因剩余的非菲林奖励继续催促。
        return new($"assault:{data.ZoneId}", name, new DateTimeOffset(data.StartTime, offset).ToUnixTimeSeconds(),
            new DateTimeOffset(data.EndTime, offset).ToUnixTimeSeconds(), ActivityReminderCategory.Challenges, data.TotalStar >= 6);
    }


    /// <summary>同一角色到期项目按截止时间合并；最迟六小时刷新一次，临近阈值时提前复核。</summary>
    /// <param name="entries">刚获取的活动和挑战。</param>
    /// <param name="options">当前角色的提醒设置。</param>
    /// <param name="notified">此角色已发出的各期提醒。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>本次待提醒的项目和下次检查时间。</returns>
    public static (List<CalendarEntry> Due, long Next) Plan(IEnumerable<CalendarEntry> entries, ActivityReminderOptions options,
        IEnumerable<ActivityReminderReceipt> notified, long now)
    {
        long next = now + 6 * 3600;
        List<CalendarEntry> due = [];
        // 同一活动可能有多个仍可点击的历史通知，按最近一次成功发送时间去重。
        var lastSent = notified.GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Max(y => y.SentAt));
        foreach (var item in entries.DistinctBy(x => x.Key).OrderBy(x => x.End))
        {
            int days = options.DaysFor(item.Category);
            if (days is < 1 or > ActivityReminderOptions.MaximumDays || item.Start <= 0 || item.End <= now || item.End <= item.Start || item.Completed
                || string.IsNullOrWhiteSpace(item.Name))
            {
                continue;
            }
            long at = Math.Max(item.Start, item.End - days * 86400L);
            if (lastSent.TryGetValue(item.Key, out long sentAt))
            {
                if (!options.Daily || sentAt <= 0)
                {
                    continue;
                }
                // 按实际发送时间隔 24 小时复查，避免跨午夜或重启后连续弹两次。
                at = Math.Max(at, sentAt + 86400L);
            }
            if (at >= item.End)
            {
                continue;
            }
            if (at > now)
            {
                next = Math.Min(next, at);
            }
            else if (item.Open)
            {
                due.Add(item);
            }
        }
        return (due, next);
    }


    /// <summary>游戏运行时通知只进通知中心，默认又只提醒一次，容易错过。时间充足的先留着，等游戏退出再发。</summary>
    /// <param name="due">本次待提醒的项目。</param>
    /// <param name="next">原定的下次检查时间。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>临近截止、不能再等的项目，以及不晚于其余项目最后时限的下次检查时间。</returns>
    public static (List<CalendarEntry> Urgent, long Next) DeferWhileGaming(List<CalendarEntry> due, long next, long now)
    {
        List<CalendarEntry> urgent = [];
        foreach (var item in due)
        {
            long lastChance = item.End - LastChanceSeconds;
            if (lastChance <= now)
            {
                urgent.Add(item);
            }
            else
            {
                next = Math.Min(next, lastChance);
            }
        }
        return (urgent, next);
    }
}

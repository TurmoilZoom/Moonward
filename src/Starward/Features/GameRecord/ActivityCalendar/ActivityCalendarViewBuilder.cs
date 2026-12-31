using Starward.Core.GameRecord.Genshin.ActivityCalendar;
using Starward.Core.GameRecord.StarRail.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Core.Localization;
using Starward.Language;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;


namespace Starward.Features.GameRecord.ActivityCalendar;


/// <summary>
/// 把三款游戏的活动日历接口映射成 <see cref="ActivityCalendarView"/>。
/// 时间按起止时间戳和传入的当前时间自己算（不用接口给的倒计时），已结束的条目不显示。
/// </summary>
internal static class ActivityCalendarViewBuilder
{

    /// <summary>剩余不足这么多秒时，时间用醒目色。</summary>
    private const long UrgentSeconds = 24 * 3600;

    /// <summary>绝区零活动奖励（菲林）图标，与绳网月报同一张。</summary>
    private const string ZZZPolychromeIcon = "ms-appx:///Assets/Image/IconCurrency.png";



    #region Genshin


    /// <summary>
    /// 原神：卡池分角色 / 武器 / 集录三组，活动来自 act_list，挑战来自 fixed_act_list（剧诗、深渊）。
    /// </summary>
    /// <param name="data">活动日历接口数据。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>页面数据。</returns>
    public static ActivityCalendarView FromGenshin(GenshinActivityCalendar data, DateTimeOffset now)
    {
        var view = new ActivityCalendarView();
        AddPoolTab(view, CoreLang.GachaType_CharacterEventWish, data.AvatarCardPoolList, now, CreateGenshinPool);
        AddPoolTab(view, CoreLang.GachaType_WeaponEventWish, data.WeaponCardPoolList, now, CreateGenshinPool);
        AddPoolTab(view, CoreLang.GachaType_ChronicledWish, data.MixedCardPoolList, now, CreateGenshinPool);
        view.Activities = SortActivities(data.ActList.Select(x => CreateGenshinActivity(x, now)));
        view.Challenges = SortActivities(data.FixedActList.Select(x => CreateGenshinActivity(x, now, challenge: true)));
        return view;
    }


    /// <summary>
    /// 原神卡池：角色与武器图标都是透明底，垫稀有度底图。
    /// </summary>
    private static ActivityCalendarPoolView? CreateGenshinPool(GenshinCalendarCardPool pool, DateTimeOffset now)
    {
        var time = DescribeTime(pool.StartTimestamp, pool.EndTimestamp, now);
        if (time.IsEnded)
        {
            return null;
        }
        var items = new List<ActivityCalendarItemView>();
        items.AddRange(pool.Avatars.Where(x => !x.IsInvisible).Select(x => new ActivityCalendarItemView
        {
            Name = x.Name,
            Icon = x.Icon,
            Background = GetGenshinRarityBackground(x.Rarity),
        }));
        items.AddRange(pool.Weapon.Select(x => new ActivityCalendarItemView
        {
            Name = x.Name,
            Icon = x.Icon,
            Background = GetGenshinRarityBackground(x.Rarity),
        }));
        return new ActivityCalendarPoolView
        {
            Version = pool.VersionName,
            Name = pool.PoolName,
            TimeText = time.Text,
            TimeGlyph = time.Glyph,
            Opacity = time.IsUpcoming ? 0.6 : 1,
            Items = items,
            PeriodText = FormatPeriod(pool.StartTimestamp, pool.EndTimestamp, now),
            HasDetail = true,
        };
    }


    /// <summary>
    /// 原神活动 / 挑战行。status 1 是未开启（地脉移涌这类时间未定的也是 1，起止时间为 0）。
    /// </summary>
    private static (ActivityCalendarActivityView? View, bool Upcoming, long Start) CreateGenshinActivity(GenshinCalendarActivity act, DateTimeOffset now, bool challenge = false)
    {
        var time = DescribeTime(act.StartTimestamp, act.EndTimestamp, now);
        if (time.IsEnded)
        {
            return (null, false, 0);
        }
        bool upcoming = time.IsUpcoming || act.Status == 1;
        var reward = act.RewardList.FirstOrDefault(x => x.HomepageShow);
        var view = new ActivityCalendarActivityView
        {
            Name = act.Name,
            ReminderKey = challenge ? $"fixed:{act.Type}:{act.EndTimestamp}" : $"event:{act.Id}:{act.EndTimestamp}",
            Description = CleanDescription(act.Desc, act.Name),
            TimeText = time.Text,
            TimeGlyph = upcoming ? ActivityCalendarGlyphs.Lock : ActivityCalendarGlyphs.Clock,
            IsUrgent = time.IsUrgent,
            RewardIcon = NullIfWhiteSpace(reward?.Icon),
            RewardName = reward?.Name ?? "",
            RewardText = reward is { Num: > 0 } ? reward.Num.ToString() : "",
            PeriodText = FormatPeriod(act.StartTimestamp, act.EndTimestamp, now),
            Rewards = act.RewardList.Select(x => CreateReward(x.Name, x.Icon, x.Num, GetGenshinRarityBackground(x.Rarity))).ToList(),
            StrategyUri = ParseHttpUri(act.Strategy),
        };
        if (upcoming)
        {
            SetStatus(view, ActivityCalendarStatusKind.NotStarted);
        }
        else if (act.IsFinished is true || act.TowerDetail is { MaxStar: > 0 } full && full.TotalStar >= full.MaxStar)
        {
            SetStatus(view, ActivityCalendarStatusKind.Completed);
        }
        else
        {
            SetStatus(view, ActivityCalendarStatusKind.InProgress);
        }
        if (!upcoming && act.DoubleDetail is { Total: > 0 } doubleDetail)
        {
            // 地脉移涌等双倍掉落：状态改为剩余次数
            view.StatusText = string.Format(Lang.ActivityCalendarPage_RemainingTimes, doubleDetail.Left, doubleDetail.Total);
        }
        if (act.TowerDetail is { HasData: true, MaxStar: > 0 } tower)
        {
            view.ProgressText = FormatStars(tower.TotalStar, tower.MaxStar);
        }
        return (view, upcoming, act.StartTimestamp);
    }


    /// <summary>
    /// 原神稀有度底图（与抽卡记录页同一套）。
    /// </summary>
    private static string? GetGenshinRarityBackground(int rarity)
    {
        return rarity is >= 1 and <= 5 ? $"ms-appx:///Assets/Image/Rarity_{rarity}_Background.png" : null;
    }


    #endregion



    #region StarRail


    /// <summary>
    /// 星穹铁道：卡池分角色 / 光锥两组，活动来自 act_list，挑战来自 challenge_list。
    /// </summary>
    /// <param name="data">活动日历接口数据。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>页面数据。</returns>
    public static ActivityCalendarView FromStarRail(StarRailActivityCalendar data, DateTimeOffset now)
    {
        var view = new ActivityCalendarView();
        AddPoolTab(view, CoreLang.GachaType_CharacterEventWarp, data.AvatarCardPoolList, now, CreateStarRailPool);
        AddPoolTab(view, CoreLang.GachaType_LightConeEventWarp, data.EquipCardPoolList, now, CreateStarRailPool);
        view.Activities = SortActivities(data.ActList.Select(x => CreateStarRailActivity(x, now)));
        view.Challenges = SortActivities(data.ChallengeList.Select(x => CreateStarRailChallenge(x, now)));
        return view;
    }


    /// <summary>
    /// 星铁卡池：角色头像是竖版且自带底色，光锥是透明底（垫稀有度框）。
    /// </summary>
    private static ActivityCalendarPoolView? CreateStarRailPool(StarRailCalendarCardPool pool, DateTimeOffset now)
    {
        var time = DescribeTime(pool.TimeInfo?.StartTs ?? 0, pool.TimeInfo?.EndTs ?? 0, now);
        if (time.IsEnded)
        {
            return null;
        }
        var items = new List<ActivityCalendarItemView>();
        items.AddRange(pool.AvatarList.Select(x => new ActivityCalendarItemView
        {
            Name = x.ItemName,
            Icon = x.IconUrl ?? "",
            Width = 52,
            Height = 60,
        }));
        items.AddRange(pool.EquipList.Select(x => new ActivityCalendarItemView
        {
            Name = x.ItemName,
            Icon = x.ItemUrl ?? "",
            Background = GetStarRailRarityBackground(x.Rarity),
        }));
        return new ActivityCalendarPoolView
        {
            Version = pool.Version,
            Name = pool.Name,
            TimeText = time.Text,
            TimeGlyph = time.Glyph,
            Opacity = time.IsUpcoming ? 0.6 : 1,
            Items = items,
            PeriodText = FormatPeriod(pool.TimeInfo?.StartTs ?? 0, pool.TimeInfo?.EndTs ?? 0, now),
            HasDetail = true,
        };
    }


    /// <summary>
    /// 星铁活动行。双倍奖励与签到的状态文案由服务端拼好（剩余次数、未签到），其余按状态取本地文案。
    /// </summary>
    private static (ActivityCalendarActivityView? View, bool Upcoming, long Start) CreateStarRailActivity(StarRailCalendarActivity act, DateTimeOffset now)
    {
        long start = act.TimeInfo?.StartTs ?? 0;
        long end = act.TimeInfo?.EndTs ?? 0;
        var time = DescribeTime(start, end, now);
        if (time.IsEnded)
        {
            return (null, false, 0);
        }
        bool upcoming = time.IsUpcoming || act.ActStatus.Contains("Unopened", StringComparison.OrdinalIgnoreCase);
        var reward = act.SpecialReward is { ItemId: > 0 } r ? r : null;
        var view = new ActivityCalendarActivityView
        {
            Name = act.Name,
            ReminderKey = $"event:{act.Id}:{end}",
            Description = CleanDescription(act.PanelDesc, act.Name),
            // 长期活动（如货币战争）没有起止时间
            TimeText = start == 0 && end == 0 ? Lang.ActivityCalendarPage_LongTerm : time.Text,
            TimeGlyph = upcoming ? ActivityCalendarGlyphs.Lock : ActivityCalendarGlyphs.Clock,
            IsUrgent = time.IsUrgent,
            RewardIcon = NullIfWhiteSpace(reward?.Icon),
            RewardName = reward?.Name ?? "",
            RewardText = reward is { Num: > 0 } ? reward.Num.ToString() : "",
            PeriodText = start == 0 && end == 0 ? Lang.ActivityCalendarPage_LongTerm : FormatPeriod(start, end, now),
            Rewards = CreateStarRailRewards(act.RewardList, reward),
            StrategyUri = ParseHttpUri(act.Strategy),
        };
        if (upcoming)
        {
            SetStatus(view, ActivityCalendarStatusKind.NotStarted);
        }
        else if (act.AllFinished is true)
        {
            SetStatus(view, ActivityCalendarStatusKind.Completed);
        }
        else
        {
            SetStatus(view, ActivityCalendarStatusKind.InProgress);
            bool isDouble = act.ActType.Equals("ActivityTypeDouble", StringComparison.OrdinalIgnoreCase);
            bool isSign = act.ActType.Equals("ActivityTypeSign", StringComparison.OrdinalIgnoreCase);
            if ((isDouble || isSign) && !string.IsNullOrWhiteSpace(act.ShowText))
            {
                view.StatusText = act.ShowText;
            }
            // 双倍奖励的剩余次数已在服务端文案里，不再重复显示进度；只有一步的活动进度 0/1 没有意义
            if (!isDouble && act.TotalProgress > 1)
            {
                view.ProgressText = $"{act.CurrentProgress}/{act.TotalProgress}";
            }
        }
        return (view, upcoming, start);
    }


    /// <summary>
    /// 星铁挑战行：进度是星数。
    /// </summary>
    private static (ActivityCalendarActivityView? View, bool Upcoming, long Start) CreateStarRailChallenge(StarRailCalendarChallenge challenge, DateTimeOffset now)
    {
        long start = challenge.TimeInfo?.StartTs ?? 0;
        var time = DescribeTime(start, challenge.TimeInfo?.EndTs ?? 0, now);
        if (time.IsEnded)
        {
            return (null, false, 0);
        }
        bool upcoming = time.IsUpcoming || challenge.Status.Contains("Unopened", StringComparison.OrdinalIgnoreCase);
        var reward = challenge.SpecialReward is { ItemId: > 0 } r ? r : null;
        var view = new ActivityCalendarActivityView
        {
            Name = challenge.Name,
            ReminderKey = $"challenge:{challenge.ChallengeType}:{challenge.GroupId}:{challenge.TimeInfo?.EndTs}",
            TimeText = time.Text,
            TimeGlyph = upcoming ? ActivityCalendarGlyphs.Lock : ActivityCalendarGlyphs.Clock,
            IsUrgent = time.IsUrgent,
            RewardIcon = NullIfWhiteSpace(reward?.Icon),
            RewardName = reward?.Name ?? "",
            RewardText = reward is { Num: > 0 } ? reward.Num.ToString() : "",
            PeriodText = FormatPeriod(start, challenge.TimeInfo?.EndTs ?? 0, now),
            Rewards = CreateStarRailRewards(challenge.RewardList, reward),
        };
        if (upcoming)
        {
            SetStatus(view, ActivityCalendarStatusKind.NotStarted);
        }
        else
        {
            bool full = challenge.TotalProgress > 0 && challenge.CurrentProgress >= challenge.TotalProgress;
            SetStatus(view, full ? ActivityCalendarStatusKind.Completed : ActivityCalendarStatusKind.InProgress);
            if (challenge.TotalProgress > 0)
            {
                view.ProgressText = FormatStars(challenge.CurrentProgress, challenge.TotalProgress);
            }
        }
        return (view, upcoming, start);
    }


    /// <summary>
    /// 星铁详情里的奖励：优先全部奖励，没有时退回行上的主要奖励（如奇库寻遗只给 special_reward）。
    /// </summary>
    private static List<ActivityCalendarRewardView> CreateStarRailRewards(List<StarRailCalendarReward> rewards, StarRailCalendarReward? special)
    {
        IEnumerable<StarRailCalendarReward> source = rewards.Count > 0 ? rewards : special is null ? [] : [special];
        return source.Where(x => x.ItemId > 0)
                     .Select(x => CreateReward(x.Name, x.Icon, x.Num, GetStarRailRarityBackground(x.Rarity)))
                     .ToList();
    }


    /// <summary>
    /// 星铁透明底图标（光锥、道具）垫的稀有度框。
    /// </summary>
    private static string? GetStarRailRarityBackground(int rarity)
    {
        return rarity is >= 1 and <= 5 ? $"ms-appx:///Assets/Image/FrameIconRarity0{rarity}.png" : null;
    }


    #endregion



    #region ZZZ


    /// <summary>
    /// 绝区零：卡池分独家频段 / 音擎频段两组（接口不给频段名，用分组名），活动来自 activity_calendar，没有挑战块。
    /// </summary>
    /// <param name="activity">活动日历接口数据。</param>
    /// <param name="gacha">调频日历接口数据。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>页面数据。</returns>
    public static ActivityCalendarView FromZZZ(ZZZActivityCalendar activity, ZZZGachaCalendar gacha, DateTimeOffset now)
    {
        var view = new ActivityCalendarView();
        string avatarTitle = CoreLang.GachaType_ExclusiveChannel;
        string weaponTitle = CoreLang.GachaType_WEngineChannel;
        AddPoolTab(view, avatarTitle, gacha.AvatarGachaScheduleList, now, (x, n) => CreateZZZPool(x, avatarTitle, n));
        AddPoolTab(view, weaponTitle, gacha.WeaponGachaScheduleList, now, (x, n) => CreateZZZPool(x, weaponTitle, n));
        view.Activities = SortActivities(activity.ActivityList.Select(x => CreateZZZActivity(x, now)));
        return view;
    }


    /// <summary>
    /// 绝区零频段：代理人头像竖版自带底色，音擎透明底；都叠 S / A 角标。
    /// </summary>
    private static ActivityCalendarPoolView? CreateZZZPool(ZZZGachaSchedule schedule, string name, DateTimeOffset now)
    {
        var time = DescribeTime(schedule.StartTs, schedule.EndTs, now);
        if (time.IsEnded)
        {
            return null;
        }
        var items = new List<ActivityCalendarItemView>();
        items.AddRange(schedule.AvatarList.Select(x => new ActivityCalendarItemView
        {
            Name = string.IsNullOrWhiteSpace(x.FullName) ? x.AvatarName : x.FullName,
            Icon = x.Icon,
            RankBadge = GetZZZRankBadge(x.Rarity),
            Width = 52,
            Height = 60,
        }));
        items.AddRange(schedule.WeaponList.Select(x => new ActivityCalendarItemView
        {
            // 接口没有音擎名，提示里显示效果标题
            Name = x.TalentTitle,
            Icon = x.Icon,
            RankBadge = GetZZZRankBadge(x.Rarity),
        }));
        return new ActivityCalendarPoolView
        {
            Version = schedule.Version,
            Name = name,
            TimeText = time.Text,
            TimeGlyph = time.Glyph,
            Opacity = time.IsUpcoming ? 0.6 : 1,
            Items = items,
            // 官方页频段不可点：音擎没有名称，详情里没有多出来的内容
            HasDetail = false,
        };
    }


    /// <summary>
    /// 绝区零活动行：奖励是菲林，进行中显示「已领 / 总数」，未开启只显示总数（与官方页一致）。
    /// </summary>
    private static (ActivityCalendarActivityView? View, bool Upcoming, long Start) CreateZZZActivity(ZZZCalendarActivity act, DateTimeOffset now)
    {
        var time = DescribeTime(act.StartTs, act.EndTs, now);
        if (time.IsEnded)
        {
            return (null, false, 0);
        }
        bool upcoming = time.IsUpcoming || act.State.Equals("STATE_NOT_START", StringComparison.OrdinalIgnoreCase);
        var view = new ActivityCalendarActivityView
        {
            Name = act.Name,
            ReminderKey = $"event:{act.ActivityId}:{act.EndTs}",
            TimeText = time.Text,
            TimeGlyph = upcoming ? ActivityCalendarGlyphs.Lock : ActivityCalendarGlyphs.Clock,
            IsUrgent = time.IsUrgent,
        };
        if (act.MonochromeCnt > 0)
        {
            view.RewardIcon = ZZZPolychromeIcon;
            view.RewardText = upcoming || act.MonochromeGotCnt is null ? act.MonochromeCnt.ToString() : $"{act.MonochromeGotCnt}/{act.MonochromeCnt}";
        }
        if (upcoming)
        {
            SetStatus(view, ActivityCalendarStatusKind.NotStarted);
        }
        else
        {
            bool done = act.IsFinished is true || (act.MonochromeCnt > 0 && act.MonochromeGotCnt >= act.MonochromeCnt
                && !ActivityReminderRules.HasPendingZZZReward(act));
            SetStatus(view, done ? ActivityCalendarStatusKind.Completed : ActivityCalendarStatusKind.InProgress);
        }
        return (view, upcoming, act.StartTs);
    }


    /// <summary>把额外取得的式舆和危局映射到现有挑战区。</summary>
    /// <param name="entries">当期挑战。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>未结束的挑战。</returns>
    public static List<ActivityCalendarActivityView> ZZZChallenges(IEnumerable<CalendarEntry> entries, DateTimeOffset now)
    {
        List<ActivityCalendarActivityView> result = [];
        foreach (var entry in entries.OrderBy(x => x.End))
        {
            var time = DescribeTime(entry.Start, entry.End, now);
            if (time.IsEnded || entry.End <= 0)
            {
                continue;
            }
            var item = new ActivityCalendarActivityView
            {
                Name = entry.Name,
                ReminderKey = entry.Key,
                TimeText = time.Text,
                TimeGlyph = time.Glyph,
                IsUrgent = time.IsUrgent,
            };
            SetStatus(item, time.IsUpcoming ? ActivityCalendarStatusKind.NotStarted
                : entry.Completed ? ActivityCalendarStatusKind.Completed : ActivityCalendarStatusKind.InProgress);
            result.Add(item);
        }
        return result;
    }


    /// <summary>
    /// 绝区零等级角标图（与养成指南同一套）。
    /// </summary>
    private static string? GetZZZRankBadge(string rarity)
    {
        return rarity switch
        {
            "S" => "ms-appx:///Assets/Image/S_Level_S.png",
            "A" => "ms-appx:///Assets/Image/A_Level_S.png",
            "B" => "ms-appx:///Assets/Image/B_Level_S.png",
            _ => null,
        };
    }


    #endregion



    #region Common


    /// <summary>
    /// 一段时间的状态与文案。
    /// </summary>
    /// <param name="Text">「剩余 x」/「x 后开启」；时间未知为空串。</param>
    /// <param name="Glyph">时钟或锁。</param>
    /// <param name="IsUpcoming">还没开始。</param>
    /// <param name="IsEnded">已经结束。</param>
    /// <param name="IsUrgent">进行中且剩余不足一天。</param>
    private readonly record struct CalendarTime(string Text, string Glyph, bool IsUpcoming, bool IsEnded, bool IsUrgent);


    /// <summary>
    /// 按起止时间戳描述当前所处阶段。时间戳为 0 表示未知（时间未定的活动、长期活动）。
    /// </summary>
    /// <param name="start">开始时间（秒）。</param>
    /// <param name="end">结束时间（秒）。</param>
    /// <param name="now">当前时间。</param>
    /// <returns>阶段与文案。</returns>
    private static CalendarTime DescribeTime(long start, long end, DateTimeOffset now)
    {
        long current = now.ToUnixTimeSeconds();
        if (start > 0 && current < start)
        {
            return new(string.Format(Lang.ActivityCalendarPage_StartsIn, FormatDuration(start - current)), ActivityCalendarGlyphs.Lock, true, false, false);
        }
        if (end > 0 && current >= end)
        {
            return new("", ActivityCalendarGlyphs.Clock, false, true, false);
        }
        if (end > 0)
        {
            long left = end - current;
            return new(string.Format(Lang.ActivityCalendarPage_EndsIn, FormatDuration(left)), ActivityCalendarGlyphs.Clock, false, false, left < UrgentSeconds);
        }
        return new("", ActivityCalendarGlyphs.Clock, false, false, false);
    }


    /// <summary>
    /// 时长取两级精度：满一天显示天和小时，满一小时显示小时和分钟，否则显示分钟（不足一分钟按一分钟）。
    /// </summary>
    /// <param name="seconds">秒数，大于 0。</param>
    /// <returns>本地化时长。</returns>
    internal static string FormatDuration(long seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalDays >= 1)
        {
            return string.Format(Lang.ActivityCalendarPage_DurationDaysHours, (int)span.TotalDays, span.Hours);
        }
        if (span.TotalHours >= 1)
        {
            return string.Format(Lang.ActivityCalendarPage_DurationHoursMinutes, span.Hours, span.Minutes);
        }
        return string.Format(Lang.ActivityCalendarPage_DurationMinutes, Math.Max(1, (int)Math.Ceiling(span.TotalMinutes)));
    }


    /// <summary>
    /// 详情里的起止时间（本地时区）。今年内的时间省略年份；只知道一端时只写那一端。
    /// </summary>
    /// <param name="start">开始时间（秒），0 为未知。</param>
    /// <param name="end">结束时间（秒），0 为未知。</param>
    /// <param name="now">当前时间，用来判断是否省略年份。</param>
    /// <returns>如「11/27 10:00 ~ 12/07 03:59」；两端都未知时为空串。</returns>
    private static string FormatPeriod(long start, long end, DateTimeOffset now)
    {
        int year = now.ToLocalTime().Year;
        string Format(long seconds)
        {
            var time = DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();
            return time.ToString(time.Year == year ? "MM/dd HH:mm" : "yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
        }
        return (start > 0, end > 0) switch
        {
            (true, true) => $"{Format(start)} ~ {Format(end)}",
            (true, false) => $"{Format(start)} ~",
            (false, true) => $"~ {Format(end)}",
            _ => "",
        };
    }


    /// <summary>
    /// 详情里的一格奖励。数量 0 表示不定（经验书、摩拉等），不显示数量。
    /// </summary>
    private static ActivityCalendarRewardView CreateReward(string name, string icon, int num, string? background)
    {
        return new ActivityCalendarRewardView
        {
            Name = name,
            Icon = icon,
            Background = background,
            CountText = num > 0 ? num.ToString("N0", CultureInfo.CurrentCulture) : "",
        };
    }


    /// <summary>
    /// 攻略链接只认 http(s)，其余（空串、站内协议）当作没有。
    /// </summary>
    private static Uri? ParseHttpUri(string? value)
    {
        return Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
    }


    /// <summary>
    /// 星数进度，如「★ 36/36」。
    /// </summary>
    private static string FormatStars(int current, int total) => $"★ {current}/{total}";


    /// <summary>
    /// 按状态设置状态文案。
    /// </summary>
    private static void SetStatus(ActivityCalendarActivityView view, ActivityCalendarStatusKind kind)
    {
        view.StatusKind = kind;
        view.StatusText = kind switch
        {
            ActivityCalendarStatusKind.NotStarted => Lang.ActivityCalendarPage_NotStarted,
            ActivityCalendarStatusKind.Completed => Lang.ActivityCalendarPage_Completed,
            _ => Lang.ActivityCalendarPage_InProgress,
        };
    }


    /// <summary>
    /// 生成一组卡池，没有可显示的卡池时不加这一组。
    /// </summary>
    private static void AddPoolTab<T>(ActivityCalendarView view, string title, IEnumerable<T>? pools, DateTimeOffset now, Func<T, DateTimeOffset, ActivityCalendarPoolView?> create)
    {
        var list = (pools ?? []).Select(x => create(x, now)).OfType<ActivityCalendarPoolView>().ToList();
        if (list.Count > 0)
        {
            view.PoolTabs.Add(new ActivityCalendarPoolTab { Title = title, Pools = list });
        }
    }


    /// <summary>
    /// 去掉已结束的条目；进行中的保持接口顺序排在前面，未开启的按开始时间排在后面。
    /// </summary>
    private static List<ActivityCalendarActivityView> SortActivities(IEnumerable<(ActivityCalendarActivityView? View, bool Upcoming, long Start)> items)
    {
        // OrderBy 是稳定排序，进行中的一组内仍是接口顺序
        return items.Where(x => x.View is not null)
                    .OrderBy(x => x.Upcoming ? 1 : 0)
                    .ThenBy(x => x.Upcoming ? (x.Start > 0 ? x.Start : long.MaxValue) : 0)
                    .Select(x => x.View!)
                    .ToList();
    }


    private static string? NullIfWhiteSpace(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;


    /// <summary>
    /// 活动简介：原神的换行是字面的反斜杠加 n，换成真换行；星铁有的简介只是活动名本身（魔术请柬），当作没有。
    /// </summary>
    private static string? CleanDescription(string? desc, string name)
    {
        string? text = NullIfWhiteSpace(desc?.Replace(@"\n", "\n").Trim());
        return text is null || text == name.Trim() ? null : text;
    }


    #endregion


}

using Microsoft.UI.Xaml;
using System;
using System.Collections.Generic;


namespace Starward.Features.GameRecord.ActivityCalendar;


/// <summary>
/// 活动日历页的整页数据：三款游戏的接口各不相同，统一映射成「卡池分组 + 活动 + 挑战」。
/// </summary>
public sealed class ActivityCalendarView
{

    /// <summary>卡池分组（角色 / 武器 / 集录等），只含有卡池的分组。</summary>
    public List<ActivityCalendarPoolTab> PoolTabs { get; set; } = [];

    /// <summary>限时活动。</summary>
    public List<ActivityCalendarActivityView> Activities { get; set; } = [];

    /// <summary>常驻挑战（原神深渊 / 剧诗，星铁忘却 / 虚构 / 末日 / 异相）；绝区零启用挑战提醒时补充式舆和危局。</summary>
    public List<ActivityCalendarActivityView> Challenges { get; set; } = [];

    /// <summary>三块都没有内容。</summary>
    public bool IsEmpty => PoolTabs.Count == 0 && Activities.Count == 0 && Challenges.Count == 0;

}



/// <summary>
/// 卡池分组（对应分段切换的一项）。
/// </summary>
public sealed class ActivityCalendarPoolTab
{

    public string Title { get; set; } = "";

    public List<ActivityCalendarPoolView> Pools { get; set; } = [];

}



/// <summary>
/// 一个卡池。
/// </summary>
public sealed class ActivityCalendarPoolView
{

    /// <summary>版本号角标，如 7.2、3.4~3.5。</summary>
    public string Version { get; set; } = "";

    public Visibility VersionVisibility => string.IsNullOrWhiteSpace(Version) ? Visibility.Collapsed : Visibility.Visible;

    public string Name { get; set; } = "";

    /// <summary>「剩余 x」/「x 后开启」。</summary>
    public string TimeText { get; set; } = "";

    public Visibility TimeVisibility => string.IsNullOrWhiteSpace(TimeText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>进行中为时钟，未开启为锁。</summary>
    public string TimeGlyph { get; set; } = ActivityCalendarGlyphs.Clock;

    /// <summary>未开启的卡池调淡。</summary>
    public double Opacity { get; set; } = 1;

    public List<ActivityCalendarItemView> Items { get; set; } = [];

    /// <summary>起止时间，如「11/24 18:00 ~ 12/15 14:59」；时间未知为空串。</summary>
    public string PeriodText { get; set; } = "";

    public Visibility PeriodVisibility => string.IsNullOrWhiteSpace(PeriodText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>可点开详情（与官方页一致：原神、星铁有，绝区零没有）。</summary>
    public bool HasDetail { get; set; }

    public Visibility DetailVisibility => HasDetail ? Visibility.Visible : Visibility.Collapsed;

}



/// <summary>
/// 卡池里的角色 / 武器图标格。
/// </summary>
public sealed class ActivityCalendarItemView
{

    public string Name { get; set; } = "";

    public string Icon { get; set; } = "";

    /// <summary>稀有度底图（透明底图标用）；自带底色的头像为 null。</summary>
    public string? Background { get; set; }

    public Visibility BackgroundVisibility => Background is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>绝区零 S / A 等级角标图。</summary>
    public string? RankBadge { get; set; }

    public Visibility RankBadgeVisibility => RankBadge is null ? Visibility.Collapsed : Visibility.Visible;

    public double Width { get; set; } = 56;

    public double Height { get; set; } = 56;

}



/// <summary>
/// 活动状态，决定状态文字的颜色。
/// </summary>
public enum ActivityCalendarStatusKind
{
    InProgress,
    NotStarted,
    Completed,
}



/// <summary>
/// 一行活动或挑战。
/// </summary>
public sealed class ActivityCalendarActivityView
{
    /// <summary>与通知去重记录使用相同的活动期次标识。</summary>
    internal string ReminderKey { get; set; } = "";

    /// <summary>从通知进入时只高亮本批仍未完成的行。</summary>
    public bool Highlight { get; set; }


    public string Name { get; set; } = "";

    /// <summary>活动简介，悬停名称显示；没有简介时为 null（不弹空提示）。</summary>
    public string? Description { get; set; }

    public string TimeText { get; set; } = "";

    public Visibility TimeVisibility => string.IsNullOrWhiteSpace(TimeText) ? Visibility.Collapsed : Visibility.Visible;

    public string TimeGlyph { get; set; } = ActivityCalendarGlyphs.Clock;

    /// <summary>剩余不足一天，时间用醒目色。</summary>
    public bool IsUrgent { get; set; }

    public Visibility NormalTimeVisibility => IsUrgent ? Visibility.Collapsed : Visibility.Visible;

    public Visibility UrgentTimeVisibility => IsUrgent ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>行上展示的主要奖励图标（原石、星琼、菲林等）。</summary>
    public string? RewardIcon { get; set; }

    public string RewardName { get; set; } = "";

    public string RewardText { get; set; } = "";

    public Visibility RewardVisibility => RewardIcon is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>进度，如 0/7、★ 36/36。</summary>
    public string ProgressText { get; set; } = "";

    public Visibility ProgressVisibility => string.IsNullOrWhiteSpace(ProgressText) ? Visibility.Collapsed : Visibility.Visible;

    public string StatusText { get; set; } = "";

    public ActivityCalendarStatusKind StatusKind { get; set; }

    public Visibility InProgressStatusVisibility => StatusKind is ActivityCalendarStatusKind.InProgress ? Visibility.Visible : Visibility.Collapsed;

    public Visibility NotStartedStatusVisibility => StatusKind is ActivityCalendarStatusKind.NotStarted ? Visibility.Visible : Visibility.Collapsed;

    public Visibility CompletedStatusVisibility => StatusKind is ActivityCalendarStatusKind.Completed ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>未开启的活动调淡。</summary>
    public double Opacity => StatusKind is ActivityCalendarStatusKind.NotStarted ? 0.6 : 1;

    public Visibility DescriptionVisibility => string.IsNullOrWhiteSpace(Description) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>起止时间，如「11/27 10:00 ~ 12/07 03:59」；长期活动为「长期」，时间未知为空串。</summary>
    public string PeriodText { get; set; } = "";

    public Visibility PeriodVisibility => string.IsNullOrWhiteSpace(PeriodText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>详情里的全部奖励。</summary>
    public List<ActivityCalendarRewardView> Rewards { get; set; } = [];

    public Visibility RewardsVisibility => Rewards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>攻略链接；没有为 null。</summary>
    public Uri? StrategyUri { get; set; }

    public Visibility StrategyVisibility => StrategyUri is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>有行上看不到的内容（简介、全部奖励、攻略）时可点开详情。</summary>
    public bool HasDetail => Description is not null || Rewards.Count > 0 || StrategyUri is not null;

    public Visibility DetailVisibility => HasDetail ? Visibility.Visible : Visibility.Collapsed;

}



/// <summary>
/// 活动详情里的一格奖励。
/// </summary>
public sealed class ActivityCalendarRewardView
{

    public string Name { get; set; } = "";

    public string Icon { get; set; } = "";

    /// <summary>稀有度底图；没有稀有度时为 null。</summary>
    public string? Background { get; set; }

    public Visibility BackgroundVisibility => Background is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>数量；接口给 0（数量不定，如经验书、摩拉）时为空串。</summary>
    public string CountText { get; set; } = "";

    public Visibility CountVisibility => string.IsNullOrWhiteSpace(CountText) ? Visibility.Collapsed : Visibility.Visible;

}



/// <summary>
/// 页面用到的 Segoe Fluent 图标。
/// </summary>
internal static class ActivityCalendarGlyphs
{

    /// <summary>时钟。</summary>
    public const string Clock = "\uE823";

    /// <summary>日历（详情里的起止时间）。</summary>
    public const string Calendar = "\uE787";

    /// <summary>锁（未开启）。</summary>
    public const string Lock = "\uE72E";

}

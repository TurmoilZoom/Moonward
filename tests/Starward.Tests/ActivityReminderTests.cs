using Starward.Core;
using Starward.Core.GameRecord.Genshin.ActivityCalendar;
using Starward.Core.GameRecord.StarRail.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Features.GameRecord.ActivityCalendar;
using Starward.Features.GameSelector;
using Starward.Features.Notification;
using Starward.Features.TimeNode;
using System;
using System.Linq;
using Xunit;

namespace Starward.Tests;

public class ActivityReminderTests
{
    private const long Now = 1800000000;
    private const long Day = 86400;
    private static readonly CalendarEntry Event = new("event:1", "A", Now - Day, Now + Day, ActivityReminderCategory.Events);
    private static readonly CalendarEntry Challenge = new("fixed:tower", "B", Now - Day, Now + 2 * Day, ActivityReminderCategory.Challenges);


    [Fact]
    public void Plan_UsesSeparateWindows_AndSchedulesAtThreshold()
    {
        CalendarEntry[] entries = [Challenge, Event];
        Assert.Empty(ActivityReminderRules.Plan(entries, default, [], Now).Due);
        Assert.Equal([Event], ActivityReminderRules.Plan(entries, ActivityReminderOptions.FromLegacy(1, 0), [], Now).Due);
        Assert.Equal([Challenge], ActivityReminderRules.Plan(entries, ActivityReminderOptions.FromLegacy(0, 3), [], Now).Due);
        Assert.Equal([Event, Challenge], ActivityReminderRules.Plan(entries, ActivityReminderOptions.FromLegacy(1, 3), [], Now).Due);
        var before = ActivityReminderRules.Plan(entries, ActivityReminderOptions.FromLegacy(1, 1), [], Now - 1);
        Assert.Empty(before.Due);
        Assert.Equal(Now, before.Next);
        Assert.Equal(Now + 6 * 3600, ActivityReminderRules.Plan([Challenge], ActivityReminderOptions.FromLegacy(0, 1), [], Now).Next);
    }


    [Fact]
    public void Plan_RejectsClosedCompletedExpiredAndInvalidEntries()
    {
        CalendarEntry[] entries = [
            Event with { Id = "0", End = Now },
            Event with { Id = "1", Open = false },
            Event with { Id = "2", Completed = true },
            Event with { Id = "3", Start = Now + 30 },
            Event with { Id = "4", Start = Event.End },
            Event with { Id = "5", Name = "" },
            Event with { Id = "6", Start = 0 },
        ];
        var plan = ActivityReminderRules.Plan(entries, ActivityReminderOptions.FromLegacy(1, 3), [], Now);
        Assert.Empty(plan.Due);
        Assert.Equal(Now + 30, plan.Next);
    }


    [Fact]
    public void Plan_DeduplicatesOnlySameRoleAndPeriod()
    {
        var next = Event with { End = Now + 2 * Day };
        var options = ActivityReminderOptions.FromLegacy(3, 3);
        Assert.Equal([Event], ActivityReminderRules.Plan([Event, Event], options, [], Now).Due);
        Assert.Equal([next], ActivityReminderRules.Plan([Event, next], options, [new(Event.Key, Event.End, Guid.NewGuid())], Now).Due);
        Assert.Equal([Event], ActivityReminderRules.Plan([Event], options, [], Now).Due);
    }


    [Fact]
    public void AllAndPartialSelections_RespectEachLeadTime()
    {
        var other = new CalendarEntry("event:2", "C", Now - Day, Now + 5 * Day, ActivityReminderCategory.Other);
        CalendarEntry[] entries = [other, Challenge, Event];
        var options = new ActivityReminderOptions(ActivityReminderCategory.All, 1, 2, 5);
        Assert.Equal([Event, Challenge, other], ActivityReminderRules.Plan(entries, options, [], Now).Due);
        var partial = options with { Categories = ActivityReminderCategory.Other | ActivityReminderCategory.Events };
        Assert.Equal([Event, other], ActivityReminderRules.Plan(entries, partial, [], Now).Due);
        var onlyOther = options with { Categories = ActivityReminderCategory.Other };
        Assert.Equal([other], ActivityReminderRules.Plan(entries, onlyOther, [], Now).Due);
        Assert.Empty(ActivityReminderRules.Plan(entries, onlyOther with { OtherDays = 4 }, [], Now).Due);
        Assert.False((options with { Categories = ActivityReminderCategory.None }).Enabled);
    }


    [Fact]
    public void Daily_UsesLatestSuccessfulDeliveryAndChecksFreshProgress()
    {
        var options = new ActivityReminderOptions(ActivityReminderCategory.Challenges, ChallengeDays: 5, Daily: true);
        ActivityReminderReceipt[] history = [
            new(Challenge.Key, Challenge.End, Guid.NewGuid(), Now - 2 * Day),
            new(Challenge.Key, Challenge.End, Guid.NewGuid(), Now - Day),
        ];
        var early = ActivityReminderRules.Plan([Challenge], options, history, Now - 1);
        Assert.Empty(early.Due);
        Assert.Equal(Now, early.Next);
        Assert.Equal([Challenge], ActivityReminderRules.Plan([Challenge], options, history, Now).Due);
        Assert.Empty(ActivityReminderRules.Plan([Challenge with { Completed = true }], options, history, Now).Due);
        Assert.Empty(ActivityReminderRules.Plan([Challenge], options, history, Challenge.End).Due);
        Assert.Empty(ActivityReminderRules.Plan([Challenge], options with { Daily = false }, history, Now).Due);
        Assert.Empty(ActivityReminderRules.Plan([Challenge], options, [.. history, new(Challenge.Key, Challenge.End, Guid.NewGuid(), Now)], Now + 1).Due);
    }


    [Fact]
    public void Daily_MissedChecksSendOnceOnlyWithinTheWindow()
    {
        var options = new ActivityReminderOptions(ActivityReminderCategory.Events, EventDays: 7, Daily: true);
        var entry = Event with { Start = Now - 8 * Day };
        ActivityReminderReceipt[] history = [new(entry.Key, entry.End, Guid.NewGuid(), Now - 4 * Day)];
        Assert.Single(ActivityReminderRules.Plan([entry, entry], options, history, Now).Due);
        Assert.Empty(ActivityReminderRules.Plan([entry], options, history, Now + Day).Due);
        Assert.Empty(ActivityReminderRules.Plan([entry], options with { Categories = ActivityReminderCategory.None }, history, Now).Due);
    }


    [Fact]
    public void Options_PreserveLegacyChoicesWithoutEnablingDailyOrOther()
    {
        var previous = ActivityReminderOptions.FromLegacy(1, 3);
        Assert.Equal(1, previous.DaysFor(ActivityReminderCategory.Events));
        Assert.Equal(3, previous.DaysFor(ActivityReminderCategory.Challenges));
        Assert.Equal(0, previous.DaysFor(ActivityReminderCategory.Other));
        Assert.False(previous.Daily);
        Assert.False(ActivityReminderOptions.FromLegacy(0, 0).Enabled);
        Assert.False(ActivityReminderOptions.FromLegacy(-1, 9).Enabled);
        var invalid = new ActivityReminderOptions((ActivityReminderCategory)255, 0, 31, -1).Normalize();
        Assert.Equal(new(ActivityReminderCategory.All, 1, 30, 1), invalid);
    }


    [Fact]
    public void Other_IncludesDoubleDropsAndSkipsUnavailableOrCollectedRewards()
    {
        var genshin = new GenshinActivityCalendar
        {
            ActList = [
                new() { Id = 1, IsFinished = false, DoubleDetail = new() { Total = 3, Left = 2 } },
                new() { Id = 2, IsFinished = false, DoubleDetail = new() { Total = 3, Left = 0 } },
            ],
        };
        Assert.Equal(ActivityReminderCategory.Other, Assert.Single(ActivityReminderRules.FromGenshin(genshin)).Category);
        var starRail = new StarRailActivityCalendar
        {
            ActList = [new() { Id = 1, AllFinished = false, TimeInfo = new(), ActType = "ActivityTypeDouble" }],
        };
        Assert.Equal(ActivityReminderCategory.Other, Assert.Single(ActivityReminderRules.FromStarRail(starRail)).Category);
        var zzz = new ZZZActivityCalendar
        {
            ActivityList = [
                new() { ActivityId = 1, IsFinished = false, MonochromeCnt = 10, MonochromeGotCnt = 10 },
                new() { ActivityId = 2 },
                new() { ActivityId = 3, IsFinished = false },
                new() { ActivityId = 4, IsFinished = true },
            ],
        };
        var other = Assert.Single(ActivityReminderRules.FromZZZ(zzz));
        Assert.Equal(ActivityReminderCategory.Other, other.Category);
        Assert.Equal("event:3", other.Id);
    }


    [Theory]
    [InlineData(201)]
    [InlineData(223)]
    [InlineData(224)]
    public void Genshin_RequiresExplicitUnfinishedStatusAndPullReward(int itemId)
    {
        var act = new GenshinCalendarActivity
        {
            Id = 1, Status = 2, RewardList = [new() { ItemId = 202, Num = 50 }, new() { ItemId = itemId, Num = 1 }]
        };
        var data = new GenshinActivityCalendar { ActList = [act] };
        Assert.Empty(ActivityReminderRules.FromGenshin(data));
        act.IsFinished = false;
        Assert.Equal(ActivityReminderCategory.Events, Assert.Single(ActivityReminderRules.FromGenshin(data)).Category);
        act.IsFinished = true;
        Assert.Empty(ActivityReminderRules.FromGenshin(data));
        act.IsFinished = false;
        act.RewardList.RemoveAt(1);
        Assert.Equal(ActivityReminderCategory.Other, Assert.Single(ActivityReminderRules.FromGenshin(data)).Category);
    }


    [Fact]
    public void Genshin_FixedActivitiesDistinguishZeroIdsAndSkipFullStars()
    {
        var data = new GenshinActivityCalendar
        {
            FixedActList = [
                new() { Type = "tower", IsFinished = false, TowerDetail = new() { IsUnlock = true, MaxStar = 36, TotalStar = 35 } },
                new() { Type = "theater", IsFinished = false },
            ]
        };
        Assert.Equal(2, ActivityReminderRules.FromGenshin(data).Select(x => x.Key).Distinct().Count());
        var tower = data.FixedActList[0].TowerDetail!;
        tower.IsUnlock = false;
        Assert.Equal("fixed:theater", Assert.Single(ActivityReminderRules.FromGenshin(data)).Id);
        tower.IsUnlock = true;
        tower.TotalStar = 36;
        Assert.Equal("fixed:theater", Assert.Single(ActivityReminderRules.FromGenshin(data)).Id);
    }


    [Theory]
    [InlineData(1)]
    [InlineData(101)]
    [InlineData(102)]
    public void StarRail_AcceptsSpecialOrListRewardAndExcludesLongTerm(int itemId)
    {
        var reward = new StarRailCalendarReward { ItemId = itemId, Num = 1 };
        var act = new StarRailCalendarActivity { Id = 1, TimeInfo = new(), SpecialReward = reward, AllFinished = false };
        var data = new StarRailActivityCalendar { ActList = [act] };
        Assert.Equal(ActivityReminderCategory.Events, Assert.Single(ActivityReminderRules.FromStarRail(data)).Category);
        act.SpecialReward = null;
        act.RewardList = [reward];
        Assert.Equal(ActivityReminderCategory.Events, Assert.Single(ActivityReminderRules.FromStarRail(data)).Category);
        act.ActTimeType = "ActTimeTypeLong";
        Assert.Empty(ActivityReminderRules.FromStarRail(data));
        act.ActTimeType = "";
        act.AllFinished = true;
        Assert.Empty(ActivityReminderRules.FromStarRail(data));
        act.AllFinished = null;
        Assert.Empty(ActivityReminderRules.FromStarRail(data));
    }


    [Fact]
    public void StarRail_RequiresChallengeProgressTarget()
    {
        var data = new StarRailActivityCalendar
        {
            ChallengeList = [
                new() { GroupId = 1, TimeInfo = new(), CurrentProgress = 11, TotalProgress = 12 },
                new() { GroupId = 2, TimeInfo = new(), CurrentProgress = 12, TotalProgress = 12 },
                new() { GroupId = 3, TimeInfo = new() },
            ]
        };
        Assert.Equal(ActivityReminderCategory.Challenges, Assert.Single(ActivityReminderRules.FromStarRail(data)).Category);
    }


    [Theory]
    [InlineData(110)]
    [InlineData(111)]
    public void ZZZ_RequiresRemainingRewardOrKnownUnfinishedTicket(int itemId)
    {
        var act = new ZZZCalendarActivity { MonochromeCnt = 60 };
        Assert.False(ActivityReminderRules.HasPendingZZZReward(act));
        act.MonochromeGotCnt = 0;
        Assert.True(ActivityReminderRules.HasPendingZZZReward(act));
        act.MonochromeGotCnt = 60;
        Assert.False(ActivityReminderRules.HasPendingZZZReward(act));
        act.RewardList = [new() { ItemId = itemId, Num = 10 }];
        Assert.False(ActivityReminderRules.HasPendingZZZReward(act));
        act.RewardList[0].GotNum = 9;
        Assert.True(ActivityReminderRules.HasPendingZZZReward(act));
        act.RewardList[0].GotNum = 10;
        Assert.False(ActivityReminderRules.HasPendingZZZReward(act));
    }


    [Fact]
    public void ZZZ_OnlyOpenActivitiesWithRewardsReachTheReminder()
    {
        var data = new ZZZActivityCalendar
        {
            ActivityList = [
                new() { ActivityId = 42, State = "STATE_IN_PROGRESS", Name = "A", MonochromeCnt = 60, MonochromeGotCnt = 50, StartTs = Now - Day, EndTs = Now + Day },
                new() { ActivityId = 43, State = "STATE_NOT_START", Name = "B", MonochromeCnt = 60, MonochromeGotCnt = 0, StartTs = Now - Day, EndTs = Now + Day },
                new() { ActivityId = 44, State = "STATE_IN_PROGRESS", Name = "C", MonochromeCnt = 60, MonochromeGotCnt = 0, IsFinished = true, StartTs = Now - Day, EndTs = Now + Day },
            ]
        };
        var plan = ActivityReminderRules.Plan(ActivityReminderRules.FromZZZ(data), ActivityReminderOptions.FromLegacy(1, 0), [], Now);
        Assert.Equal($"event:42:{Now + Day}", Assert.Single(plan.Due).Key);
    }


    [Fact]
    public void ZZZ_UsesServerClockAndChallengeProgress()
    {
        var start = new DateTime(2026, 11, 1, 4, 0, 0);
        var data = new DeadlyAssaultInfo { ZoneId = 2, StartTime = start, EndTime = start.AddDays(14), TotalStar = 5 };
        var offset = TimeSpan.FromHours(8);
        var entry = Assert.IsType<CalendarEntry>(ActivityReminderRules.Assault(data, offset, "A"));
        Assert.Equal(new DateTimeOffset(start, offset).ToUnixTimeSeconds(), entry.Start);
        Assert.False(entry.Completed);
        data.TotalStar = 6;
        Assert.True(ActivityReminderRules.Assault(data, offset, "A")!.Completed);
        var shiyu = new ShiyuDefenseWrapper { HadalVer = "v2", InfoV2 = new() { ScheduleId = 2, PassFifthFloor = true } };
        Assert.True(ActivityReminderRules.Shiyu(shiyu, "B")!.Completed);
    }


    [Theory]
    [InlineData(GameBiz.nap_cn, 12003500L, 8)]
    [InlineData(GameBiz.nap_global, 1012345678L, -5)]
    [InlineData(GameBiz.nap_global, 1512345678L, 1)]
    [InlineData(GameBiz.nap_global, 1312345678L, 8)]
    [InlineData(GameBiz.nap_global, 1712345678L, 8)]
    [InlineData(GameBiz.nap_global, null, 8)]
    [InlineData(GameBiz.hk4e_global, 612345678L, -5)]
    [InlineData(GameBiz.hk4e_global, 712345678L, 1)]
    [InlineData(GameBiz.hk4e_global, 812345678L, 8)]
    [InlineData(GameBiz.hkrpg_global, 612345678L, -5)]
    [InlineData(GameBiz.hk4e_bilibili, 512345678L, 8)]
    public void DeadlyAssault_UsesOffsetOfRoleServer(string biz, long? uid, int hours)
    {
        int offset = TimeNodeTimeHelper.ResolveServerOffsetHours(biz, uid);
        Assert.Equal(hours, offset);
        var start = new DateTime(2026, 11, 1, 4, 0, 0);
        var data = new DeadlyAssaultInfo { ZoneId = 2, StartTime = start, EndTime = start.AddDays(14) };
        var entry = ActivityReminderRules.Assault(data, TimeSpan.FromHours(offset), "A")!;
        Assert.Equal(new DateTimeOffset(2026, 11, 15, 4, 0, 0, TimeSpan.FromHours(hours)).ToUnixTimeSeconds(), entry.End);
    }


    [Fact]
    public void Gaming_KeepsRemindersUntilTheLastChance()
    {
        const long margin = ActivityReminderRules.LastChanceSeconds;
        var soon = Event with { Id = "event:3", End = Now + margin };
        var (urgent, next) = ActivityReminderRules.DeferWhileGaming([soon, Event, Challenge], Now + 7 * Day, Now);
        Assert.Equal([soon], urgent);
        Assert.Equal(Event.End - margin, next);
        Assert.Equal([Event], ActivityReminderRules.DeferWhileGaming([Event], Now + 7 * Day, next).Urgent);
        Assert.Equal(Now + 60, ActivityReminderRules.DeferWhileGaming([Event], Now + 60, Now).Next);
        Assert.Equal((0, Now + 60), (ActivityReminderRules.DeferWhileGaming([], Now + 60, Now).Urgent.Count, ActivityReminderRules.DeferWhileGaming([], Now + 60, Now).Next));
    }


    [Fact]
    public void SupportedCategories_ExcludeOtherOnlyForZZZ()
    {
        Assert.Equal(ActivityReminderCategory.Events | ActivityReminderCategory.Challenges, ActivityReminderRules.SupportedCategories(GameBiz.nap_cn));
        Assert.Equal(ActivityReminderCategory.Events | ActivityReminderCategory.Challenges, ActivityReminderRules.SupportedCategories(GameBiz.nap_global));
        Assert.Equal(ActivityReminderCategory.All, ActivityReminderRules.SupportedCategories(GameBiz.hk4e_cn));
        Assert.Equal(ActivityReminderCategory.All, ActivityReminderRules.SupportedCategories(GameBiz.hkrpg_global));
    }


    [Theory]
    [InlineData(GameBiz.hkrpg_cn, GameBiz.hk4e_cn, GameBiz.hk4e_bilibili, GameBiz.hk4e_bilibili)]
    [InlineData(GameBiz.hkrpg_cn, GameBiz.hk4e_cn, "hk4e_cn,hk4e_bilibili", GameBiz.hk4e_cn)]
    [InlineData(GameBiz.hkrpg_cn, GameBiz.hk4e_cn, "", GameBiz.hk4e_cn)]
    [InlineData(GameBiz.hk4e_bilibili, GameBiz.hk4e_cn, "hk4e_cn,hk4e_bilibili", GameBiz.hk4e_bilibili)]
    [InlineData(GameBiz.hk4e_cn, GameBiz.nap_cn, GameBiz.nap_bilibili, GameBiz.nap_bilibili)]
    [InlineData(GameBiz.hk4e_cn, GameBiz.hk4e_global, GameBiz.hk4e_bilibili, GameBiz.hk4e_global)]
    public void LaunchTarget_FallsBackToInstalledBilibili(string current, string target, string installed, string expected)
    {
        var games = installed.Split(',');
        Assert.Equal(expected, SelectGameBizMessage.ResolveLaunchTarget(current, target, x => games.Contains(x.ToString())).ToString());
    }


    [Fact]
    public void CalendarActions_LeaveOtherNotificationLinksIntact()
    {
        string open = NotificationActivation.BuildOpenUri(GameBiz.hk4e_cn, 123456789);
        Assert.True(NotificationActivation.TryParseOpen(open, out var game, out var uid));
        Assert.Equal(GameBiz.hk4e_cn, game?.Value);
        Assert.Equal(123456789, uid);
        Assert.True(NotificationActivation.TryParseCopy(NotificationActivation.BuildCopyUri("A&B"), out var text));
        Assert.Equal("A&B", text);
        Assert.True(NotificationActivation.TryParseTransfer(NotificationActivation.BuildTransferUri(true, false), out var isGame, out var isReceive));
        Assert.True(isGame);
        Assert.False(isReceive);
    }


    [Theory]
    [InlineData(GameBiz.hk4e_cn, false)]
    [InlineData(GameBiz.hkrpg_global, true)]
    [InlineData(GameBiz.nap_cn, true)]
    public void CalendarActions_RoundTripAndRejectModifiedFields(string biz, bool launch)
    {
        var target = new ActivityCalendarTarget(biz, 123456789, Guid.NewGuid());
        string uri = NotificationActivation.BuildCalendarUri(target, launch);
        Assert.True(NotificationActivation.TryParseCalendar(uri, out var parsed, out bool action));
        Assert.Equal(target, parsed);
        Assert.Equal(launch, action);
        Assert.False(NotificationActivation.TryParseCalendar(uri + "&uid=1", out _, out _));
        Assert.False(NotificationActivation.TryParseCalendar(uri.Replace(biz, GameBiz.bh3_cn), out _, out _));
        Assert.False(NotificationActivation.TryParseCalendar(uri.Replace("123456789", "0"), out _, out _));
        Assert.False(NotificationActivation.TryParseCalendar(uri.Replace(target.Batch.ToString("N"), "invalid"), out _, out _));
        Assert.False(NotificationActivation.TryParseCalendar(uri + "&path=invalid", out _, out _));
        Assert.False(NotificationActivation.TryParseCalendar(NotificationActivation.BuildOpenUri(biz, target.Uid), out _, out _));
    }
}

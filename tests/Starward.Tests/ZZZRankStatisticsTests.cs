using Starward.Core.GameRecord.ZZZ;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Features.GameRecord.ZZZ;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Starward.Tests;

public class ZZZRankStatisticsTests
{


    private static List<ZZZAvatar> Team(params int[] ids) => ids.Select(x => new ZZZAvatar { Id = x }).ToList();


    private static ZZZRankPeriod Period(int day, params ZZZRankBattle[] battles)
        => new() { StartTime = new DateTime(2026, 1, 1).AddDays(day), Battles = [.. battles] };



    [Fact]
    public void GetTeams_IgnoresAvatarOrder_AndUsesLatestLineup()
    {
        var teams = ZZZRankStatistics.GetTeams(
        [
            Period(0, new ZZZRankBattle { Avatars = Team(1, 2, 3), Score = 500, Buddy = new ZZZBuddy { Id = 10 } }),
            Period(14, new ZZZRankBattle { Avatars = Team(3, 1, 2), Score = 300, Buddy = new ZZZBuddy { Id = 11 } }),
            Period(14, new ZZZRankBattle { Avatars = Team(4, 5, 6), Score = 900 }),
        ], 10);

        Assert.Equal(2, teams.Count);
        Assert.Equal(2, teams[0].BattleCount);
        Assert.Equal(500, teams[0].BestScore);
        Assert.Equal([3, 1, 2], teams[0].Avatars.Select(x => x.Id));
        // 两只邦布各用过一次，取最近的
        Assert.Equal(11, teams[0].Buddy?.Id);
        Assert.Null(teams[1].Buddy);
    }


    [Fact]
    public void GetTeams_SameCount_HigherScoreFirst_AndRespectsLimit()
    {
        var teams = ZZZRankStatistics.GetTeams(
        [
            Period(0,
                new ZZZRankBattle { Avatars = Team(1, 2, 3), Score = 100 },
                new ZZZRankBattle { Avatars = Team(4, 5, 6), Score = 300 },
                new ZZZRankBattle { Avatars = Team(7, 8, 9), Score = 200 }),
        ], 2);

        Assert.Equal([300, 200], teams.Select(x => x.BestScore));
    }


    [Fact]
    public void GetAgents_CountsOncePerPeriod()
    {
        var agents = ZZZRankStatistics.GetAgents(
        [
            // 同一期里 1 号既打常规又打绝境
            Period(0, new ZZZRankBattle { Avatars = Team(1, 2) }, new ZZZRankBattle { Avatars = Team(1, 3) }),
            Period(14, new ZZZRankBattle { Avatars = Team(1, 3) }),
        ], 10);

        Assert.Equal([(1, 2), (3, 2), (2, 1)], agents.Select(x => (x.Avatar.Id, x.PeriodCount)));
    }


    [Fact]
    public void FromDeadlyAssault_IgnoresHardRankWithoutHardMode_AndMergesNodes()
    {
        var node = new DeadlyAssaultNode { Avatars = Team(1, 2, 3), Score = 100 };
        var empty = new DeadlyAssaultNode();

        var normal = ZZZRankStatistics.FromDeadlyAssault(new DeadlyAssaultInfo { RankPercent = 729, HasHard = false, HardRankPercent = 500, AllNodes = [node, empty] });
        Assert.Equal(729, normal.RankPercent);
        Assert.Equal(0, normal.HardRankPercent);
        Assert.Single(normal.Battles);

        var hard = ZZZRankStatistics.FromDeadlyAssault(new DeadlyAssaultInfo { HasHard = true, HardRankPercent = 500, AllNodes = [node], HardList = [node] });
        Assert.Equal(500, hard.HardRankPercent);
        Assert.Equal(2, hard.Battles.Count);
    }


    [Fact]
    public void FromShiyuDefense_ToleratesMissingDetails()
    {
        var brief = ZZZRankStatistics.FromShiyuDefense(new ShiyuDefenseInfoV2 { Brief = new ShiyuDefenseV2Brief { RankPercent = 1925, Score = 110293 } });
        Assert.Equal(1925, brief.RankPercent);
        Assert.Equal(110293, brief.Score);
        Assert.Empty(brief.Battles);

        Assert.Equal(0, ZZZRankStatistics.FromShiyuDefense(new ShiyuDefenseInfoV2()).RankPercent);
    }


    [Theory]
    [InlineData(5, "0.05%")]
    [InlineData(729, "7.29%")]
    [InlineData(10000, "100.00%")]
    public void FormatRank(int value, string expected) => Assert.Equal(expected, ZZZRankStatistics.FormatRank(value));


    [Theory]
    [InlineData(0, 38.44, 0, 40, 10)]
    [InlineData(0, 48.67, 0, 60, 20)]
    [InlineData(0, 0.05, 0, 0.06, 0.02)]
    [InlineData(92373, 144946, 80000, 160000, 20000)]
    public void CreateAxis_RoundsToCleanSteps(double min, double max, double axisMin, double axisMax, double step)
    {
        var axis = LineChartMath.CreateAxis(min, max);
        Assert.Equal(axisMin, axis.Min, 6);
        Assert.Equal(axisMax, axis.Max, 6);
        Assert.Equal(step, axis.Step, 6);
    }


    [Theory]
    [InlineData(0)]
    [InlineData(120000)]
    public void CreateAxis_SingleValue_HasRange(double value)
    {
        var axis = LineChartMath.CreateAxis(value, value);
        Assert.True(axis.Min <= value && value < axis.Max);
        Assert.InRange(axis.IntervalCount, 1, 4);
    }


    [Fact]
    public void MonotoneTangents_DoNotOvershoot()
    {
        (double X, double Y)[] points = [(0, 10), (1, 10), (2, 40), (3, 41), (4, 5), (5, 30)];
        double[] tangents = LineChartMath.GetMonotoneTangents(points);
        for (int i = 0; i < points.Length - 1; i++)
        {
            double low = Math.Min(points[i].Y, points[i + 1].Y), high = Math.Max(points[i].Y, points[i + 1].Y);
            for (double t = 0; t <= 1; t += 0.05)
            {
                // 三次埃尔米特插值，区间宽度为 1
                double y = (2 * t * t * t - 3 * t * t + 1) * points[i].Y
                    + (t * t * t - 2 * t * t + t) * tangents[i]
                    + (-2 * t * t * t + 3 * t * t) * points[i + 1].Y
                    + (t * t * t - t * t) * tangents[i + 1];
                Assert.InRange(y, low - 1e-9, high + 1e-9);
            }
        }
    }


    [Fact]
    public void MonotoneTangents_ShortInput()
    {
        Assert.Empty(LineChartMath.GetMonotoneTangents([]));
        Assert.Equal([0], LineChartMath.GetMonotoneTangents([(0, 1)]));
        Assert.Equal([2, 2], LineChartMath.GetMonotoneTangents([(0, 1), (1, 3)]));
    }


}

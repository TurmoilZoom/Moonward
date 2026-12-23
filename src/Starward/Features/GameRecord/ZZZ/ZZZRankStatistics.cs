using Starward.Core.GameRecord.ZZZ;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameRecord.ZZZ;

/// <summary>
/// 一期危局强袭战或式舆防卫战的排名、总分与出战阵容。
/// </summary>
public sealed class ZZZRankPeriod
{

    public DateTime StartTime { get; set; }

    public DateTime EndTime { get; set; }

    /// <summary>全服排名，以 0.01% 为单位，越小越靠前；0 表示没有排名。</summary>
    public int RankPercent { get; set; }

    /// <summary>危局强袭战绝境模式的全服排名，单位同上；0 表示该期没有绝境或没有排名。</summary>
    public int HardRankPercent { get; set; }

    public int Score { get; set; }

    public List<ZZZRankBattle> Battles { get; set; } = [];

}


/// <summary>
/// 一次出战：一支队伍打一个节点。
/// </summary>
public sealed class ZZZRankBattle
{

    public List<ZZZAvatar> Avatars { get; set; } = [];

    public ZZZBuddy? Buddy { get; set; }

    /// <summary>该节点得分；0 表示接口没有给出（式舆防卫战第四防线）。</summary>
    public int Score { get; set; }

}


/// <summary>
/// 一支队伍的出战统计。
/// </summary>
public sealed class ZZZTeamUsage
{

    /// <summary>队伍成员，顺序与头像取最近一次出战。</summary>
    public List<ZZZAvatar> Avatars { get; set; } = [];

    /// <summary>这支队伍最常带的邦布。</summary>
    public ZZZBuddy? Buddy { get; set; }

    public int BattleCount { get; set; }

    /// <summary>单节点最高得分；0 表示没有得分数据。</summary>
    public int BestScore { get; set; }

}


/// <summary>
/// 一名代理人的出场统计。
/// </summary>
public sealed class ZZZAgentUsage
{

    public ZZZAvatar Avatar { get; set; } = null!;

    /// <summary>出场的期数；同一期内多次出战只算一期。</summary>
    public int PeriodCount { get; set; }

}


/// <summary>
/// 危局强袭战、式舆防卫战的跨期统计。纯计算，不读数据库、不依赖 WinUI。
/// </summary>
public static class ZZZRankStatistics
{


    /// <summary>
    /// 取一期危局强袭战的统计数据，常规与绝境节点都算出战。
    /// </summary>
    public static ZZZRankPeriod FromDeadlyAssault(DeadlyAssaultInfo info)
    {
        return new ZZZRankPeriod
        {
            StartTime = info.StartTime,
            EndTime = info.EndTime,
            RankPercent = info.RankPercent,
            // 没有绝境的期数接口也会给 0
            HardRankPercent = info.HasHard ? info.HardRankPercent : 0,
            Score = info.TotalScore,
            Battles = [.. (info.HardList ?? []).Concat(info.AllNodes ?? [])
                .Where(x => x.Avatars is { Count: > 0 })
                .Select(x => new ZZZRankBattle { Avatars = x.Avatars, Buddy = x.Buddy, Score = x.Score })],
        };
    }


    /// <summary>
    /// 取一期新版式舆防卫战的统计数据，第五防线与第四防线都算出战。旧版没有排名，不参与统计。
    /// </summary>
    public static ZZZRankPeriod FromShiyuDefense(ShiyuDefenseInfoV2 info)
    {
        var fifth = (info.FifthLayerDetail?.LayerChallenges ?? [])
            .Where(x => x.AvatarList is { Count: > 0 })
            .Select(x => new ZZZRankBattle { Avatars = x.AvatarList, Buddy = x.Buddy, Score = x.Score });
        var fourth = (info.FourthLayerDetail?.LayerChallenges ?? [])
            .Where(x => x.AvatarList is { Count: > 0 })
            .Select(x => new ZZZRankBattle { Avatars = x.AvatarList, Buddy = x.Buddy });
        return new ZZZRankPeriod
        {
            StartTime = info.BeginTime.LocalDateTime,
            EndTime = info.EndTime.LocalDateTime,
            RankPercent = info.Brief?.RankPercent ?? 0,
            Score = info.Brief?.Score ?? 0,
            Battles = [.. fifth.Concat(fourth)],
        };
    }


    /// <summary>
    /// 按出战次数统计队伍，成员相同即视为同一支，与站位顺序无关。
    /// </summary>
    /// <param name="periods">参与统计的期数，顺序不限</param>
    /// <param name="maxCount">最多返回几支队伍</param>
    /// <returns>按出战次数从多到少；次数相同时最高得分高的在前</returns>
    public static List<ZZZTeamUsage> GetTeams(IEnumerable<ZZZRankPeriod> periods, int maxCount)
    {
        return periods
            .OrderByDescending(x => x.StartTime)
            .SelectMany(x => x.Battles)
            .GroupBy(x => string.Join(',', x.Avatars.Select(a => a.Id).Order()))
            .Select(group => new ZZZTeamUsage
            {
                Avatars = group.First().Avatars,
                // 次数相同时 OrderBy 保持原有顺序，即取最近用过的
                Buddy = group.Where(x => x.Buddy is not null).GroupBy(x => x.Buddy!.Id).OrderByDescending(x => x.Count()).FirstOrDefault()?.First().Buddy,
                BattleCount = group.Count(),
                BestScore = group.Max(x => x.Score),
            })
            .OrderByDescending(x => x.BattleCount)
            .ThenByDescending(x => x.BestScore)
            .Take(maxCount)
            .ToList();
    }


    /// <summary>
    /// 按出场期数统计代理人。
    /// </summary>
    /// <param name="periods">参与统计的期数，顺序不限</param>
    /// <param name="maxCount">最多返回几名代理人</param>
    /// <returns>按出场期数从多到少；期数相同时最近出场的在前</returns>
    public static List<ZZZAgentUsage> GetAgents(IEnumerable<ZZZRankPeriod> periods, int maxCount)
    {
        return periods
            .OrderByDescending(x => x.StartTime)
            .SelectMany(x => x.Battles.SelectMany(b => b.Avatars).DistinctBy(a => a.Id))
            .GroupBy(x => x.Id)
            .Select(group => new ZZZAgentUsage { Avatar = group.First(), PeriodCount = group.Count() })
            .OrderByDescending(x => x.PeriodCount)
            .Take(maxCount)
            .ToList();
    }


    /// <summary>
    /// 排名文本，如 729 → 7.29%。
    /// </summary>
    /// <param name="value">排名，以 0.01% 为单位</param>
    public static string FormatRank(int value)
    {
        return $"{value / 100}.{value % 100:D2}%";
    }


}

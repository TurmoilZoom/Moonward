using Starward.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Starward.Features.CustomGame;

/// <summary>
/// 合并其他设备或备份里的游戏时长时，对照两边的自定义游戏。只做 JSON 计算，不碰数据库与界面，便于单元测试。
/// </summary>
/// <remarks>
/// 每台设备添加自定义游戏时各自随机生成 id，时长按 <c>custom_{id}</c> 记，同一个游戏在两边的 id 不同。
/// 这里按 exe 完整路径认定同一个游戏，把对方的 id 对应到本机的；本机没有的游戏记进「已移除」，以后添加同一个 exe 时沿用对方的 id 接回时长。
/// 只认完全相同的路径（不区分大小写）：只是文件名相同不算，launcher.exe 这类常见文件名容易把两个游戏的时长合错。
/// </remarks>
internal static class CustomGameMerge
{

    /// <summary>
    /// 算出对方的自定义游戏该怎么对应到本机。
    /// </summary>
    /// <remarks>
    /// 对方的每个游戏依次：
    /// <list type="number">
    /// <item>本机列表里有同 id 的：同一个游戏，不用处理；</item>
    /// <item>本机列表里有同一个 exe 的：对方的 id 对应到它；</item>
    /// <item>本机移除过同一个 exe 的：对应到那条记录的 id（按路径找回时取最后一条，与添加时一致），重新添加后两边的时长一起接回；</item>
    /// <item>都没有：记进「已移除」。同一 id 而路径不同时以对方为准并挪到末尾。</item>
    /// </list>
    /// </remarks>
    /// <param name="localGames">本机的 <c>CustomGames</c>。</param>
    /// <param name="localRemoved">本机的 <c>RemovedCustomGames</c>。</param>
    /// <param name="otherGames">对方的 <c>CustomGames</c>。</param>
    /// <param name="otherRemoved">对方的 <c>RemovedCustomGames</c>。</param>
    /// <returns>对应关系与新的「已移除」列表。JSON 为空或损坏的一方按空列表处理。</returns>
    public static CustomGameMergePlan Plan(string? localGames, string? localRemoved, string? otherGames, string? otherRemoved)
    {
        var plan = new CustomGameMergePlan();
        List<CustomGameInfo> games = Parse(localGames);
        HashSet<string> active = games.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        List<CustomGameInfo> removed = Parse(localRemoved);
        bool changed = false;
        // 对方已移除的在前、仍在列表里的在后，后者更新
        foreach (CustomGameInfo info in Parse(otherRemoved).Concat(Parse(otherGames)))
        {
            if (string.IsNullOrWhiteSpace(info.Id) || active.Contains(info.Id))
            {
                continue;
            }
            CustomGameInfo? same = games.FirstOrDefault(x => IsSamePath(x.ExePath, info.ExePath))
                                   ?? removed.LastOrDefault(x => IsSamePath(x.ExePath, info.ExePath));
            if (same is not null)
            {
                if (same.Id != info.Id)
                {
                    plan.IdMap[info.Id] = same.Id;
                }
                continue;
            }
            removed.RemoveAll(x => x.Id == info.Id);
            // 图标文件不跟着走，记下来也用不上
            removed.Add(new CustomGameInfo { Id = info.Id, Name = info.Name, ExePath = info.ExePath });
            changed = true;
        }
        if (changed)
        {
            plan.RemovedCustomGames = JsonSerializer.Serialize(removed, CustomGameJsonContext.Default.ListCustomGameInfo);
        }
        return plan;
    }


    /// <summary>
    /// 两个 exe 路径是否指向同一个文件（不区分大小写，规范化 <c>..</c> 与分隔符）。
    /// </summary>
    /// <param name="a">路径。</param>
    /// <param name="b">路径。</param>
    /// <returns>都不为空且相同时为 <see langword="true"/>。</returns>
    private static bool IsSamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }
        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

        static string Normalize(string path)
        {
            path = path.Trim();
            try
            {
                // 只规范化完整路径；相对路径会按当前目录展开，不碰
                return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : path;
            }
            catch
            {
                return path;
            }
        }
    }


    /// <summary>
    /// 解析自定义游戏列表的 JSON。
    /// </summary>
    /// <param name="json">JSON 数组。</param>
    /// <returns>为空或损坏时为空列表。</returns>
    private static List<CustomGameInfo> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.ListCustomGameInfo) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

}



/// <summary>
/// <see cref="CustomGameMerge.Plan"/> 的结果。
/// </summary>
internal sealed class CustomGameMergePlan
{

    /// <summary>
    /// 对方的 id → 本机的 id：对方这些游戏的时长要改记到本机的 id 下。
    /// </summary>
    public Dictionary<string, string> IdMap { get; } = new(StringComparer.Ordinal);


    /// <summary>
    /// 需要改写时为新的 <c>RemovedCustomGames</c>，不用改时为 <see langword="null"/>。
    /// </summary>
    public string? RemovedCustomGames { get; set; }


    /// <summary>
    /// <see cref="IdMap"/> 换成时长记录里的区服值：(对方的, 本机的)。
    /// </summary>
    public IEnumerable<(string From, string To)> GameBizMap => IdMap.Select(x => (GameBiz.CustomPrefix + x.Key, GameBiz.CustomPrefix + x.Value));

}

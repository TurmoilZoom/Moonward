using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;

namespace Starward.Features.CustomGame;

/// <summary>
/// 覆盖还原时自定义游戏的处理。只做 JSON 计算，不碰数据库与界面，便于单元测试。
/// </summary>
internal static class CustomGameRestore
{

    /// <summary>
    /// 算出覆盖还原后本机「已移除的自定义游戏」：本机原有的条目不动，并入备份里有、本机自定义游戏列表里没有的游戏。
    /// </summary>
    /// <remarks>
    /// 覆盖还原不改设置，本机的自定义游戏列表保持原样，但游戏时长整表换成了备份的。
    /// 备份里那些本机没有的游戏，时长按区服留在库里却没有对应的游戏；记进「已移除」后，重新添加同一个 exe 时会沿用原 id，时长就能接上。
    /// 同一 id 而路径不同时以备份里的为准并挪到末尾：按路径找回时取最后一条，优先接上备份里有时长的那个。
    /// </remarks>
    /// <param name="localGames">本机的 <c>CustomGames</c>。</param>
    /// <param name="localRemoved">本机的 <c>RemovedCustomGames</c>。</param>
    /// <param name="backupGames">备份里的 <c>CustomGames</c>。</param>
    /// <param name="backupRemoved">备份里的 <c>RemovedCustomGames</c>。</param>
    /// <param name="merged">需要改写时为新的 <c>RemovedCustomGames</c>，否则为 <see langword="null"/>。</param>
    /// <returns>备份带来了本机没有的条目、需要改写时为 <see langword="true"/>。JSON 损坏的一方按空列表处理。</returns>
    public static bool TryMergeRemoved(string? localGames, string? localRemoved, string? backupGames, string? backupRemoved, [NotNullWhen(true)] out string? merged)
    {
        merged = null;
        HashSet<string> active = Parse(localGames).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        List<CustomGameInfo> result = Parse(localRemoved);
        bool changed = false;
        // 备份里已移除的在前、仍在列表里的在后，后者离备份时间更近
        foreach (CustomGameInfo info in Parse(backupRemoved).Concat(Parse(backupGames)))
        {
            if (string.IsNullOrWhiteSpace(info.Id) || active.Contains(info.Id))
            {
                continue;
            }
            // 本机已经记着同一个游戏（例如备份之后才移除的）就不动
            if (result.Any(x => x.Id == info.Id && string.Equals(x.ExePath, info.ExePath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            result.RemoveAll(x => x.Id == info.Id);
            result.Add(new CustomGameInfo { Id = info.Id, Name = info.Name, ExePath = info.ExePath });
            changed = true;
        }
        if (changed)
        {
            merged = JsonSerializer.Serialize(result, CustomGameJsonContext.Default.ListCustomGameInfo);
        }
        return changed;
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

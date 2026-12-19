using Starward.Core.Gacha;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha;

/// <summary>已校验的抽卡链接及接口返回的 UID。UID 为 0 表示近期无记录，不能据此保存链接。</summary>
internal sealed class GachaLogSource(string url, long uid)
{
    public string Url { get; } = url;
    public long Uid { get; } = uid;
}


/// <summary>当前游戏的缓存快照。快捷键同时更新颂愿时，还要核对普通祈愿实际返回的 UID。</summary>
internal readonly record struct RunningGachaGame(Task<GachaCacheSnapshot> Snapshot, string? InstallPath = null, long? RequiredUid = null);


/// <summary>普通抽卡与千星奇域颂愿共用的更新来源选择规则。</summary>
internal static class GachaLogUrlResolver
{
    /// <summary>运行中仅查游戏缓存；关闭后只查选中账号，优先使用该账号已保存的链接。</summary>
    /// <param name="game">游戏进程的识别线索，未运行时为 null。</param>
    /// <param name="selectedUid">点击更新时选中的 UID。</param>
    /// <param name="getSaved">按 UID 读取本地链接。</param>
    /// <param name="getCandidates">按新到旧的顺序读取游戏缓存，只有需要时才调用。</param>
    /// <param name="getUid">校验链接并返回 UID，不写入本地数据。</param>
    /// <param name="cancellationToken">取消后停止校验后续链接。</param>
    /// <returns>符合更新条件的来源，找不到时返回 null。</returns>
    /// <exception cref="GachaApiException">非过期的接口错误，或运行时最新链接已过期。</exception>
    /// <exception cref="HttpRequestException">网络请求失败或运行时最新链接返回 401。</exception>
    public static async Task<GachaLogSource?> ResolveAsync(RunningGachaGame? game, long? selectedUid,
        Func<long, string?> getSaved, Func<IReadOnlyList<string>> getCandidates,
        Func<string, Task<long>> getUid, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (game is { } running)
        {
            var snapshot = await running.Snapshot.WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            string? latest = await Task.Run(() => snapshot.SelectLatest(getCandidates()), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (latest is null)
            {
                return null;
            }
            // 旧链接可能属于上一个账号。最新链接失效、无记录或与同次祈愿冲突时都不能再向前查找。
            try
            {
                long uid = await getUid(latest);
                cancellationToken.ThrowIfCancellationRequested();
                return uid == 0 || running.RequiredUid is null || uid == running.RequiredUid
                    ? new GachaLogSource(latest, uid) : null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        if (selectedUid is not > 0)
        {
            return null;
        }
        string? saved = getSaved(selectedUid.Value);
        foreach (string url in Candidates(saved, getCandidates))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                long uid = await getUid(url);
                cancellationToken.ThrowIfCancellationRequested();
                if (uid == selectedUid || (uid == 0 && url == saved))
                {
                    return new GachaLogSource(url, uid);
                }
            }
            catch (Exception ex) when (ex is GachaApiException { RequiresUrlRefresh: true }
                or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } or ArgumentException)
            {
                // 游戏关闭时有明确目标 UID，可以继续检查其他链接。
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }


    /// <summary>仅在已保存的链接不可用时扫描缓存。</summary>
    /// <param name="saved">选中账号已保存的链接。</param>
    /// <param name="getCandidates">按新到旧读取的缓存链接。</param>
    /// <returns>按校验顺序排列的链接。</returns>
    private static IEnumerable<string> Candidates(string? saved, Func<IReadOnlyList<string>> getCandidates)
    {
        if (!string.IsNullOrWhiteSpace(saved))
        {
            yield return saved;
        }
        foreach (string url in getCandidates())
        {
            if (url != saved)
            {
                yield return url;
            }
        }
    }
}

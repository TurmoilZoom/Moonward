using Starward.Core.Gacha;
using Starward.Features.Gacha;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>用模拟链接验证抽卡更新来源，测试不访问真实游戏缓存或网络。</summary>
public class GachaLogUrlResolverTests
{
    private const long A = 101;
    private const long B = 202;


    /// <summary>游戏关闭时优先用已保存链接，正常命中无需访问游戏目录。</summary>
    [Theory]
    [InlineData(A)]
    [InlineData(B)]
    public async Task Closed_UsesSelectedUidOnly(long selected)
    {
        var saved = new Dictionary<long, string> { [A] = "first", [B] = "last" };
        var result = await GachaLogUrlResolver.ResolveAsync(null, selected,
            uid => saved[uid], () => throw new InvalidOperationException(),
            url => Task.FromResult(url == "first" ? A : B));

        Assert.Equal(selected, result?.Uid);
        Assert.Equal(saved[selected], result?.Url);
    }


    /// <summary>链接过期、损坏或属于其他账号时，只接受后面能确认属于 A 的链接。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("expired")]
    [InlineData("refresh")]
    [InlineData("unauthorized")]
    [InlineData("malformed")]
    [InlineData("other")]
    public async Task Closed_FindsMatchingUidAfterOtherCandidates(string? saved)
    {
        var checkedUrls = new List<string>();
        var result = await GachaLogUrlResolver.ResolveAsync(null, A, _ => saved,
            () => ["expired", "other", "unknown", "matching", "unused"],
            url =>
            {
                checkedUrls.Add(url);
                return Task.FromResult(url switch
                {
                    "expired" => throw new GachaApiException(-101, null),
                    "refresh" => throw new GachaApiException(-100, null),
                    "unauthorized" => throw new HttpRequestException(null, null, System.Net.HttpStatusCode.Unauthorized),
                    "malformed" => throw new ArgumentException(),
                    "other" => B,
                    "unknown" => 0L,
                    "matching" => A,
                    _ => throw new InvalidOperationException()
                });
            });

        Assert.Equal(A, result?.Uid);
        Assert.Equal("matching", result?.Url);
        Assert.Single(checkedUrls, x => x == "expired");
    }


    /// <summary>无匹配的候选时，即使 B 的链接有效也不更新 B。</summary>
    [Fact]
    public async Task Closed_RejectsOtherAndUnidentifiedAccounts()
    {
        var result = await GachaLogUrlResolver.ResolveAsync(null, A, _ => null,
            () => ["other", "unknown", "expired"], url => Task.FromResult(url switch
            {
                "other" => B,
                "unknown" => 0L,
                _ => throw new GachaApiException(-1, null)
            }));
        Assert.Null(result);
    }


    /// <summary>首次使用没有 UID，游戏关闭时不访问任何链接。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    public async Task Closed_NoUidDoesNotReadCache(long? uid)
    {
        Assert.Null(await GachaLogUrlResolver.ResolveAsync(null, uid,
            _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException()));
    }


    /// <summary>模拟启动时的快照和上次退出的指纹。</summary>
    private static RunningGachaGame Running(string[]? initial = null, string[]? previous = null)
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(1700000000);
        return new RunningGachaGame(Task.FromResult(new GachaCacheSnapshot(start, previous ?? [], initial ?? [])));
    }


    /// <summary>运行时仅查本次启动后的链接，已保存的链接和页面选择均不参与。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(A)]
    [InlineData(B)]
    public async Task Running_IgnoresSelectionAndOldLinks(long? selected)
    {
        var game = Running(["old"], [GachaCacheSnapshot.Fingerprint("exit")]);
        var result = await GachaLogUrlResolver.ResolveAsync(game, selected,
            _ => throw new InvalidOperationException(), () => ["old", "exit", "current"],
            url => Task.FromResult(url == "current" ? B : A));
        Assert.Equal(B, result?.Uid);
    }


    /// <summary>无新链接时不探测旧账号，也不查数据库。</summary>
    [Theory]
    [InlineData("previous")]
    [InlineData("old?timestamp=1699999999")]
    [InlineData("at-start")]
    public async Task Running_NoNewLinkDoesNotQueryAccount(string url)
    {
        var game = Running(["at-start"], [GachaCacheSnapshot.Fingerprint("previous")]);
        Assert.Null(await GachaLogUrlResolver.ResolveAsync(game, A,
            _ => throw new InvalidOperationException(), () => [url], _ => throw new InvalidOperationException()));
    }


    /// <summary>同次游戏切号后即使新账号没有记录，也不回退到旧账号。</summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(B)]
    public async Task Running_AccountChangeIsRetainedAcrossUpdates(long latest)
    {
        var game = Running();
        var first = await GachaLogUrlResolver.ResolveAsync(game, B, _ => null, () => ["old"], _ => Task.FromResult(A));
        Assert.Equal(A, first?.Uid);
        for (int i = 0; i < 2; i++)
        {
            var result = await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => ["old", "new"],
                url => Task.FromResult(url == "new" ? latest : throw new InvalidOperationException()));
            Assert.Equal(latest, result?.Uid);
        }
        Assert.Null(await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => ["old"], _ => throw new InvalidOperationException()));
    }


    /// <summary>最新链接失败时不能把更旧的其他账号当成当前账号。</summary>
    [Theory]
    [InlineData(-100)]
    [InlineData(-101)]
    [InlineData(-1)]
    [InlineData(401)]
    [InlineData(0)]
    public async Task Running_DoesNotFallBackAfterNewestLinkFails(int code)
    {
        var game = Running();
        var attempted = new List<string>();
        const string newest = "new?timestamp=1700000060";
        var task = GachaLogUrlResolver.ResolveAsync(game, A, _ => null,
            () => ["old?timestamp=1700000010", newest], url =>
            {
                attempted.Add(url);
                if (url != newest)
                {
                    return Task.FromResult(A);
                }
                throw code switch
                {
                    401 => new HttpRequestException(null, null, System.Net.HttpStatusCode.Unauthorized),
                    0 => new ArgumentException(),
                    _ => new GachaApiException(code, null)
                };
            });
        if (code == 0)
        {
            Assert.Null(await task);
        }
        else if (code == 401)
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => task);
        }
        else
        {
            await Assert.ThrowsAsync<GachaApiException>(() => task);
        }
        Assert.Equal([newest], attempted);
    }


    /// <summary>快捷键同步普通祈愿和颂愿时，允许无记录，拒绝另一个 UID。</summary>
    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(A, null)]
    [InlineData(B, B)]
    public async Task Running_OnlyAcceptsMatchingOdeUidOrEmpty(long actual, long? expected)
    {
        var game = Running() with { RequiredUid = B };
        var result = await GachaLogUrlResolver.ResolveAsync(game, A, _ => null,
            () => ["new"], _ => Task.FromResult(actual));
        Assert.Equal(expected, result?.Uid);
    }


    /// <summary>晚于游戏启动时仍能按秒和毫秒时间戳选择本次较新的链接。</summary>
    [Fact]
    public async Task Running_LateDiscoveryUsesCurrentLaunchTimes()
    {
        const string latest = "new?x=1&timestamp=1700000060123#history";
        string[] urls = ["unknown", "old?timestamp=1700000060", latest];
        var game = Running(urls);
        var result = await GachaLogUrlResolver.ResolveAsync(game, A,
            _ => throw new InvalidOperationException(), () => urls, url => Task.FromResult(url == latest ? B : A));
        Assert.Equal(B, result?.Uid);
    }


    /// <summary>新链接先后不明确时停止，重新打开记录页产生唯一变化后可以恢复。</summary>
    [Theory]
    [InlineData("first", "second")]
    [InlineData("first?timestamp=bad", "second?timestamp=1700000001")]
    [InlineData("first?timestamp=1700000001", "second?timestamp=1700000001000")]
    public async Task Running_AmbiguityRequiresAnotherChange(string first, string second)
    {
        var game = Running();
        var snapshot = await game.Snapshot;
        Assert.Null(snapshot.SelectLatest([first, second]));
        Assert.Null(snapshot.SelectLatest([second, first]));
        Assert.Equal("opened", snapshot.SelectLatest([second, "opened", first]));
    }


    /// <summary>读取不到启动时间时仅依赖基线，基线读取失败时首次成功扫描不能误选旧账号。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Running_UnknownStartRequiresChange(bool failed)
    {
        const string old = "old?timestamp=1700000010";
        var snapshot = new GachaCacheSnapshot(null, [], failed ? null : [old]);
        Assert.Null(snapshot.SelectLatest([old]));
        Assert.Equal("new", snapshot.SelectLatest([old, "new"]));
    }


    /// <summary>退出后仅保存不可逆指纹，下次启动屏蔽旧链接，游戏关闭后仍按目标 UID 更新。</summary>
    [Fact]
    public async Task ExitSnapshot_BlocksPreviousLaunchOnlyWhileRunning()
    {
        const string old = "old?timestamp=1700000050";
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            GachaCacheSnapshot.Save(file, ["before"]);
            GachaCacheSnapshot.Save(file, [old, old]);
            var fingerprints = File.ReadAllLines(file);
            Assert.Equal(GachaCacheSnapshot.Fingerprint(old), Assert.Single(fingerprints));
            Assert.DoesNotContain(old, File.ReadAllText(file));
            var game = Running(previous: fingerprints);
            Assert.Null(await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => [old], _ => throw new InvalidOperationException()));
            var closed = await GachaLogUrlResolver.ResolveAsync(null, A, _ => null, () => [old], _ => Task.FromResult(A));
            Assert.Equal(A, closed?.Uid);
        }
        finally
        {
            File.Delete(file);
        }
    }


    /// <summary>缓存文件重排让旧链接重新出现时不能覆盖已经看到的最新链接。</summary>
    [Fact]
    public async Task Running_ReorderingAndOlderLinksNeverReplaceLatest()
    {
        const string current = "current?timestamp=1700000030";
        const string old = "old?timestamp=1700000010";
        var snapshot = await Running().Snapshot;
        Assert.Equal(current, snapshot.SelectLatest([current]));
        Assert.Equal(current, snapshot.SelectLatest([old, current]));
        Assert.Equal(current, snapshot.SelectLatest([current, old]));
        Assert.Null(snapshot.SelectLatest([old]));
        Assert.Null(snapshot.SelectLatest([current, old, "earlier?timestamp=1700000020"]));
        Assert.Equal("new?timestamp=1700000040", snapshot.SelectLatest(["new?timestamp=1700000040", old]));
    }


    /// <summary>启动时已见到的本次链接不能压过之后新出现的唯一无时间戳链接。</summary>
    [Fact]
    public async Task Running_ChangeAfterInitialScanSupersedesInitialAccount()
    {
        const string first = "first?timestamp=1700000030";
        var snapshot = await Running([first]).Snapshot;
        Assert.Equal("next", snapshot.SelectLatest([first, "next"]));
    }


    /// <summary>不同记录页各自维护基线，退出前观察到的变化不会影响另一页。</summary>
    [Fact]
    public async Task Running_DifferentSnapshotsHaveIndependentBaselines()
    {
        var normal = await Running(["existing"]).Snapshot;
        var beyond = await Running().Snapshot;
        Assert.Null(normal.SelectLatest(["existing"]));
        Assert.Equal("existing", beyond.SelectLatest(["existing"]));
        Assert.Equal("new", normal.SelectLatest(["new", "existing"]));
        Assert.Equal("existing", beyond.SelectLatest(["existing"]));
    }


    /// <summary>后台建立基线期间取消，不读取候选或发起账号查询。</summary>
    [Fact]
    public async Task Running_CancelWhileWaitingForSnapshot()
    {
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<GachaCacheSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = GachaLogUrlResolver.ResolveAsync(new RunningGachaGame(pending.Task), A,
            _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }


    /// <summary>已知链接返回 UID 0 表示近期无记录，不继续尝试其他账号。</summary>
    [Fact]
    public async Task Closed_EmptyHistoryIsNotExpired()
    {
        var result = await GachaLogUrlResolver.ResolveAsync(null, A, _ => "saved",
            () => throw new InvalidOperationException(), _ => Task.FromResult(0L));
        Assert.Equal(0L, result?.Uid);
    }


    /// <summary>网络错误与其他接口错误直接交给页面反馈。</summary>
    [Fact]
    public async Task Closed_PropagatesNetworkAndApiErrors()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => GachaLogUrlResolver.ResolveAsync(null, A,
            _ => "saved", () => throw new InvalidOperationException(), _ => throw new HttpRequestException()));
        await Assert.ThrowsAsync<GachaApiException>(() => GachaLogUrlResolver.ResolveAsync(null, A,
            _ => "saved", () => throw new InvalidOperationException(), _ => throw new GachaApiException(123, null)));
    }


    /// <summary>校验期间取消，不再返回来源或继续查找。</summary>
    [Fact]
    public async Task CancelledDuringLookup_StopsBeforeUpdating()
    {
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GachaLogUrlResolver.ResolveAsync(null, A,
            _ => "saved", () => throw new InvalidOperationException(), _ =>
            {
                cancel.Cancel();
                return Task.FromResult(A);
            }, cancel.Token));
    }
}

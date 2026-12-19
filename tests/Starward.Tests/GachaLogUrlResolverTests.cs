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
        var game = Running(["at-start", "old?timestamp=1699999999"], [GachaCacheSnapshot.Fingerprint("previous")]);
        Assert.Null(await GachaLogUrlResolver.ResolveAsync(game, A,
            _ => throw new InvalidOperationException(), () => [url], _ => throw new InvalidOperationException()));
    }


    /// <summary>原神打开记录页时可能沿用数天前的时间戳，只有本次新出现的指纹可以参与更新。</summary>
    [Theory]
    [InlineData("1699740800")]
    [InlineData("1699740800000")]
    public async Task Running_NewFingerprintWithPreLaunchTimestampIsUsable(string timestamp)
    {
        string old = $"old?timestamp={timestamp}";
        string opened = $"opened?timestamp={timestamp}";
        var game = Running([old], [GachaCacheSnapshot.Fingerprint("previous")]);
        for (int i = 0; i < 2; i++)
        {
            var result = await GachaLogUrlResolver.ResolveAsync(game, A,
                _ => throw new InvalidOperationException(), () => [old, "previous", opened],
                url => Task.FromResult(url == opened ? B : throw new InvalidOperationException()));
            Assert.Equal(B, result?.Uid);
        }
    }


    /// <summary>切号后新链接携带早于启动时间的时间戳，不能因此继续更新旧账号。</summary>
    [Fact]
    public async Task Running_PreLaunchTimestampCannotKeepPreviousAccountSelected()
    {
        const string first = "first?timestamp=1700000030";
        const string second = "second?timestamp=1699740800";
        var snapshot = await Running().Snapshot;
        Assert.Equal([first], snapshot.SelectCandidates([first]));
        Assert.Equal([second], snapshot.SelectCandidates([first, second]));
        Assert.Empty(snapshot.SelectCandidates([first]));
    }


    /// <summary>上次退出的旧链接即使在本次启动扫描后重新出现也不能使用。</summary>
    [Fact]
    public async Task Running_PreviousExitFingerprintIsNotNew()
    {
        const string previous = "previous?timestamp=1699740800";
        var snapshot = await Running(previous: [GachaCacheSnapshot.Fingerprint(previous)]).Snapshot;
        Assert.Empty(snapshot.SelectCandidates([previous]));
    }


    /// <summary>区分缓存为空、无新增、多条待尝试和成功选中，重复更新不重复计数。</summary>
    [Fact]
    public void Running_ScanReportsOnlyCountsAndSelection()
    {
        const string old = "old?timestamp=1699740800";
        const string next = "next?timestamp=1699740800";
        var reports = new List<(int Candidates, int Added, bool Selected)>();
        var snapshot = new GachaCacheSnapshot(DateTimeOffset.FromUnixTimeSeconds(1700000000), [], [old],
            (count, added, selected) => reports.Add((count, added, selected)));
        snapshot.SelectCandidates([]);
        snapshot.SelectCandidates([old, "unknown1", "unknown2"]);
        snapshot.SelectCandidates([old, next]);
        snapshot.SelectCandidates([next, old]);

        Assert.Equal([(1, 0, false), (0, 0, false), (3, 2, true), (2, 1, true), (2, 0, true)], reports);
    }


    /// <summary>读不到进程启动时间时也不能让旧账号的时间戳压过新的指纹。</summary>
    [Fact]
    public void Running_UnknownStartUsesFingerprintChangesOnly()
    {
        const string first = "first?timestamp=1700000030";
        const string second = "second?timestamp=1699740800";
        var snapshot = new GachaCacheSnapshot(null, [], []);
        Assert.Equal([first], snapshot.SelectCandidates([first]));
        Assert.Equal([second], snapshot.SelectCandidates([first, second]));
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


    /// <summary>同批新链接先后不明时按缓存顺序尝试，后续仅复用已成功的链接。</summary>
    [Theory]
    [InlineData("first", "second")]
    [InlineData("first?timestamp=bad", "second?timestamp=1700000001")]
    [InlineData("first?timestamp=1700000001", "second?timestamp=1700000001000")]
    [InlineData("first?timestamp=1699740800", "second?timestamp=1699740800")]
    [InlineData("first?timestamp=1699740800", "second?timestamp=1699740801")]
    [InlineData("first?timestamp=1699740800", "second?timestamp=1700000001")]
    public async Task Running_UnorderedBatchTriesNextUntilSuccess(string first, string second)
    {
        var game = Running(["baseline"]);
        var attempts = new List<string>();
        var result = await GachaLogUrlResolver.ResolveAsync(game, A,
            _ => throw new InvalidOperationException(), () => [first, "baseline", second],
            url =>
            {
                attempts.Add(url);
                return Task.FromResult(url == first ? throw new GachaApiException(-101, null) : B);
            });
        Assert.Equal([first, second], attempts);
        Assert.Equal(B, result?.Uid);
        var snapshot = await game.Snapshot;
        Assert.Equal([second], snapshot.SelectCandidates([first, second]));
        Assert.Equal(["opened"], snapshot.SelectCandidates([second, "opened", first]));
    }


    /// <summary>同批先后不明时直接使用首个成功结果，包含近期无记录。</summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(B)]
    public async Task Running_FirstSuccessStopsFurtherRequests(long uid)
    {
        var game = Running();
        var result = await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => ["first", "second"],
            url => Task.FromResult(url == "first" ? uid : throw new InvalidOperationException()));
        Assert.Equal(uid, result?.Uid);
        Assert.Equal("first", result?.Url);
    }


    /// <summary>只尝试并列最新的链接，分页拉取时才过期也可以换用同批的另一条。</summary>
    [Fact]
    public async Task Running_RefreshDuringDownloadTriesOnlyTiedNewest()
    {
        const string old = "old?timestamp=1700000001";
        const string first = "first?timestamp=1700000002";
        const string second = "second?timestamp=1700000002000";
        var game = Running();
        var downloads = new List<string>();
        var result = await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => [old, first, second],
            url => Task.FromResult(url == old ? throw new InvalidOperationException() : B),
            source =>
            {
                downloads.Add(source.Url);
                return source.Url == first ? throw new GachaApiException(-100, null) : Task.CompletedTask;
            });
        Assert.Equal([first, second], downloads);
        Assert.Equal(second, result?.Url);
        var snapshot = await game.Snapshot;
        Assert.Empty(snapshot.SelectCandidates([old, first]));
    }


    /// <summary>同批全部失败时保留错误，下次重试仍限于原批次，不恢复之前的成功链接。</summary>
    [Fact]
    public async Task Running_AllFailedRetriesSameBatchOnly()
    {
        var game = Running();
        var snapshot = await game.Snapshot;
        Assert.Equal(["before"], snapshot.SelectCandidates(["before"]));
        var attempts = new List<string>();
        await Assert.ThrowsAsync<HttpRequestException>(() => GachaLogUrlResolver.ResolveAsync(game, A, _ => null,
            () => ["before", "broken", "expired"], url =>
            {
                attempts.Add(url);
                if (url == "broken")
                {
                    throw new ArgumentException();
                }
                throw new HttpRequestException(null, null, System.Net.HttpStatusCode.Unauthorized);
            }));
        Assert.Equal(["broken", "expired"], attempts);
        Assert.Equal(["broken", "expired"], snapshot.SelectCandidates(["expired", "before", "broken"]));
    }


    /// <summary>快捷键同步颂愿时同批另一个账号不能抢在普通祈愿的账号之前。</summary>
    [Fact]
    public async Task Running_OdeRequiresMatchingUidBeforeDownloading()
    {
        var game = Running() with { RequiredUid = B };
        var result = await GachaLogUrlResolver.ResolveAsync(game, A, _ => null, () => ["other", "match"],
            url => Task.FromResult(url == "other" ? A : B),
            source => source.Uid == B ? Task.CompletedTask : throw new InvalidOperationException());
        Assert.Equal("match", result?.Url);
    }


    /// <summary>取消和非链接错误不应重试，避免重复写入或在断网时反复请求。</summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("network")]
    [InlineData("write")]
    [InlineData("api")]
    public async Task Running_NonLinkFailuresStopBatch(string reason)
    {
        using var cancel = new CancellationTokenSource();
        var attempted = new List<string>();
        var task = GachaLogUrlResolver.ResolveAsync(Running(), A, _ => null, () => ["first", "second"],
            url =>
            {
                attempted.Add(url);
                return Task.FromResult(B);
            },
            _ =>
            {
                if (reason == "cancel")
                {
                    cancel.Cancel();
                    throw new GachaApiException(-101, null);
                }
                throw reason switch
                {
                    "network" => new HttpRequestException(),
                    "write" => new ArgumentException(),
                    _ => new GachaApiException(123, null),
                };
            }, cancel.Token);
        var exception = await Record.ExceptionAsync(() => task);
        Assert.Equal(reason switch
        {
            "cancel" => typeof(OperationCanceledException),
            "network" => typeof(HttpRequestException),
            "write" => typeof(ArgumentException),
            _ => typeof(GachaApiException),
        }, exception?.GetType());
        Assert.Equal(["first"], attempted);
    }


    /// <summary>先完成较早批次的网络请求不能覆盖之后新发现的链接。</summary>
    [Fact]
    public async Task Running_LateCompletionCannotOverwriteNewerBatch()
    {
        var snapshot = await Running().Snapshot;
        Assert.Equal(["first", "second"], snapshot.SelectCandidates(["first", "second"]));
        Assert.Equal(["new"], snapshot.SelectCandidates(["first", "second", "new"]));
        snapshot.Confirm("second");
        Assert.Equal(["new"], snapshot.SelectCandidates(["first", "second", "new"]));
    }


    /// <summary>读取不到启动时间时仅依赖基线，基线读取失败时首次成功扫描不能误选旧账号。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Running_UnknownStartRequiresChange(bool failed)
    {
        const string old = "old?timestamp=1700000010";
        var snapshot = new GachaCacheSnapshot(null, [], failed ? null : [old]);
        Assert.Empty(snapshot.SelectCandidates([old]));
        Assert.Equal(["new"], snapshot.SelectCandidates([old, "new"]));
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
        Assert.Equal([current], snapshot.SelectCandidates([current]));
        Assert.Equal([current], snapshot.SelectCandidates([old, current]));
        Assert.Equal([current], snapshot.SelectCandidates([current, old]));
        Assert.Empty(snapshot.SelectCandidates([old]));
        Assert.Empty(snapshot.SelectCandidates([current, old, "earlier?timestamp=1700000020"]));
        Assert.Equal(["new?timestamp=1700000040"], snapshot.SelectCandidates(["new?timestamp=1700000040", old]));
    }


    /// <summary>启动时已见到的本次链接不能压过之后新出现的唯一无时间戳链接。</summary>
    [Fact]
    public async Task Running_ChangeAfterInitialScanSupersedesInitialAccount()
    {
        const string first = "first?timestamp=1700000030";
        var snapshot = await Running([first]).Snapshot;
        Assert.Equal(["next"], snapshot.SelectCandidates([first, "next"]));
    }


    /// <summary>不同记录页各自维护基线，退出前观察到的变化不会影响另一页。</summary>
    [Fact]
    public async Task Running_DifferentSnapshotsHaveIndependentBaselines()
    {
        var normal = await Running(["existing"]).Snapshot;
        var beyond = await Running().Snapshot;
        Assert.Empty(normal.SelectCandidates(["existing"]));
        Assert.Equal(["existing"], beyond.SelectCandidates(["existing"]));
        Assert.Equal(["new"], normal.SelectCandidates(["new", "existing"]));
        Assert.Equal(["existing"], beyond.SelectCandidates(["existing"]));
    }


    /// <summary>后台建立基线期间取消，不读取候选或发起账号查询。</summary>
    [Fact]
    public async Task Running_CancelWhileWaitingForSnapshot()
    {
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<GachaCacheSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = GachaLogUrlResolver.ResolveAsync(new RunningGachaGame(pending.Task), A,
            _ => throw new InvalidOperationException(), () => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(), cancellationToken: cancel.Token);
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
            }, cancellationToken: cancel.Token));
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Starward.Features.LanTransfer;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 局域网传输期间，发送端开始更新、修复或卸载正在发送的游戏。
/// </summary>
public sealed class LanTransferBusyTests : IDisposable
{

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = Path.Join(Path.GetTempPath(), $"lan_transfer_busy_{Guid.NewGuid():N}");


    public LanTransferBusyTests()
    {
        Directory.CreateDirectory(_root);
    }


    public void Dispose() => Directory.Delete(_root, true);


    private static LanTransferServer StartServer(LanTransferSpeedLimiter? limiter, params LanTransferShareItem[] items)
    {
        LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Files, null, limiter);
        server.Items = items;
        return server;
    }


    private static Task<LanTransferSession> ConnectAsync(LanTransferServer server)
    {
        return LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, server.Port), null, false), server.Code, CancellationToken.None);
    }


    private static LanTransferReceiver CreateReceiver(LanTransferSession session)
    {
        return new LanTransferReceiver(NullLogger.Instance, session, 2, [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)]);
    }


    /// <summary>
    /// 造一个游戏目录：若干资源文件加上版本记录。
    /// </summary>
    private LanTransferShareItem CreateGame(string name, int fileCount, int fileSize, string version = "1.0.0")
    {
        string folder = Path.GetFullPath(Path.Join(_root, name));
        Directory.CreateDirectory(Path.Join(folder, "Data"));
        for (int i = 0; i < fileCount; i++)
        {
            WriteFile(folder, $"Data/{i}.pak", RandomNumberGenerator.GetBytes(fileSize), DateTime.UtcNow.AddDays(-9));
        }
        WriteFile(folder, "config.ini", System.Text.Encoding.UTF8.GetBytes($"game_version={version}"), DateTime.UtcNow.AddDays(-9));
        return new LanTransferShareItem(LanTransferItemKind.Game, name, folder) { GameBiz = name, GameVersion = version };
    }


    private static void WriteFile(string folder, string relativePath, byte[] content, DateTime modified)
    {
        string path = Path.GetFullPath(Path.Join(folder, relativePath));
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, modified);
    }


    private async Task<List<LanTransferTarget>> GetTargetsAsync(LanTransferSession session)
    {
        List<LanTransferItemInfo> items = await session.GetItemsAsync(CancellationToken.None);
        return items.Select(x => new LanTransferTarget(x, Path.GetFullPath(Path.Join(_root, "received", x.Name)))).ToList();
    }


    private static void AssertSameContent(string source, string target)
    {
        string[] files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
        Assert.Equal(files.Length, Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length);
        Assert.All(files, x => Assert.Equal(File.ReadAllBytes(x), File.ReadAllBytes(Path.Join(target, Path.GetRelativePath(source, x)))));
    }


    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(stopwatch.Elapsed < Timeout, "Timed out.");
            await Task.Delay(10);
        }
    }


    [Fact]
    public async Task GameBeingUpdated_StopsAtOnceAndOtherGamesContinue()
    {
        LanTransferShareItem updating = CreateGame("updating", 6, 4_000_000), other = CreateGame("other", 3, 500_000);
        var limiter = new LanTransferSpeedLimiter { BytesPerSecond = 8 << 20 };
        using LanTransferServer server = StartServer(limiter, updating, other);
        LanTransferSession session = await ConnectAsync(server);
        List<LanTransferTarget> targets = await GetTargetsAsync(session);
        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        Task receiving = receiver.ReceiveAsync(plan);
        LanTransferPeerStatus peer = server.Peers.Single();
        await WaitUntilAsync(() => targets[0].FinishedFiles.Any());
        Assert.True(peer.NeedsItem(updating.Id));
        Assert.True(peer.NeedsItem(other.Id));

        updating.SetBusy(true);
        // 正在读取的文件很快就放开，更新时可以改写
        await WaitUntilAsync(() => Directory.GetFiles(updating.Path, "*", SearchOption.AllDirectories).All(CanOpenExclusively));
        limiter.BytesPerSecond = 0;
        await receiving.WaitAsync(Timeout);

        Assert.True(targets[0].IsBusy);
        Assert.False(targets[0].IsCompleted);
        Assert.True(targets[0].IsIncomplete);
        // 版本记录没有写，不会被当成装好的游戏
        Assert.False(File.Exists(Path.Join(targets[0].Path, "config.ini")));
        Assert.True(targets[1].IsCompleted);
        AssertSameContent(other.Path, targets[1].Path);
        Assert.False(peer.IsCompleted);
        // 跳过的不算在总数里，否则进度到不了 100%；只差没有传的版本记录，几十字节
        Assert.InRange(receiver.Progress.TotalBytes - receiver.Progress.FinishedBytes, 0, 100);
    }


    private static bool CanOpenExclusively(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }


    [Fact]
    public async Task AfterTheUpdate_OldListIsRejectedAndTheNextTransferGetsTheNewVersion()
    {
        LanTransferShareItem game = CreateGame("game", 5, 300_000);
        using LanTransferServer server = StartServer(null, game);
        LanTransferSession session = await ConnectAsync(server);
        List<LanTransferTarget> targets = await GetTargetsAsync(session);
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            LanTransferPlan plan = await receiver.PrepareAsync(targets);
            // 取得列表之后很快更新完：只改了一个文件、加了一个文件，其余的仍然对得上
            game.SetBusy(true);
            WriteFile(game.Path, "Data/0.pak", RandomNumberGenerator.GetBytes(400_000), DateTime.UtcNow.AddDays(-1));
            WriteFile(game.Path, "Data/new.pak", RandomNumberGenerator.GetBytes(100_000), DateTime.UtcNow.AddDays(-1));
            WriteFile(game.Path, "config.ini", "game_version=2.0.0"u8.ToArray(), DateTime.UtcNow.AddDays(-1));
            game.SetBusy(false);
            await receiver.ReceiveAsync(plan).WaitAsync(Timeout);
        }
        // 按旧列表收的话会缺少新增的文件，却带着新的版本号
        Assert.True(targets[0].IsBusy);
        Assert.Empty(targets[0].FinishedFiles);

        targets = await GetTargetsAsync(session);
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            await receiver.ReceiveAsync(await receiver.PrepareAsync(targets)).WaitAsync(Timeout);
        }
        Assert.True(targets[0].IsCompleted);
        AssertSameContent(game.Path, targets[0].Path);
    }


    [Fact]
    public async Task BusyGame_IsNotListedAndDoesNotStopTheOthers()
    {
        LanTransferShareItem busy = CreateGame("busy", 2, 1000), other = CreateGame("other", 2, 1000);
        using LanTransferServer server = StartServer(null, busy, other);
        LanTransferSession session = await ConnectAsync(server);
        List<LanTransferTarget> targets = await GetTargetsAsync(session);
        // 对方打开列表之后才开始更新
        busy.SetBusy(true);
        Assert.Equal(other.Id, Assert.Single(await session.GetItemsAsync(CancellationToken.None)).Id);

        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        await receiver.ReceiveAsync(plan).WaitAsync(Timeout);
        Assert.True(targets[0].IsBusy);
        Assert.False(targets[0].IsCompleted);
        Assert.False(Directory.Exists(targets[0].Path));
        Assert.True(targets[1].IsCompleted);
        Assert.True(server.Peers.Single().IsCompleted);
    }


    [Fact]
    public async Task BusyDuringComparison_ChangesNothing()
    {
        LanTransferShareItem game = CreateGame("game", 3, 30_000_000);
        using LanTransferServer server = StartServer(null, game);
        LanTransferSession session = await ConnectAsync(server);
        List<LanTransferTarget> targets = await GetTargetsAsync(session);
        Directory.CreateDirectory(Path.Join(targets[0].Path, "Data"));
        byte[] local = new byte[30_000_000];
        for (int i = 0; i < 3; i++)
        {
            WriteFile(targets[0].Path, $"Data/{i}.pak", local, DateTime.UtcNow.AddDays(-20));
        }
        using LanTransferReceiver receiver = CreateReceiver(session);
        Task<LanTransferPlan> preparing = receiver.PrepareAsync(targets);
        await WaitUntilAsync(() => receiver.Progress.Stage is LanTransferStage.Comparing);
        // 比对时还没有开始传输，更新前同样要问
        Assert.True(server.Peers.Single().NeedsItem(game.Id));
        game.SetBusy(true);
        LanTransferPlan plan = await preparing.WaitAsync(Timeout);
        await receiver.ReceiveAsync(plan).WaitAsync(Timeout);
        Assert.True(targets[0].IsBusy);
        Assert.Empty(plan.Files);
        Assert.False(targets[0].IsIncomplete);
        Assert.All(Directory.GetFiles(Path.Join(targets[0].Path, "Data"), "*.pak"), x => Assert.Equal(local, File.ReadAllBytes(x)));
    }


    [Fact]
    public async Task HalfUpdatedGame_IsCompleteAfterReceiving()
    {
        LanTransferShareItem game = CreateGame("game", 3, 100_000);
        // 发送端留着早已作废的标记，不应该发给对方
        File.WriteAllText(Path.Join(game.Path, GameInstallMarker.FileName), "0.9.0");
        Assert.False(GameInstallMarker.IsIncomplete(game.Path));
        using LanTransferServer server = StartServer(null, game);
        LanTransferSession session = await ConnectAsync(server);
        List<LanTransferTarget> targets = await GetTargetsAsync(session);
        // 本机更新到一半停下，版本号正好和对方相同
        Directory.CreateDirectory(Path.Join(targets[0].Path, "Data"));
        WriteFile(targets[0].Path, "config.ini", "game_version=1.0.0"u8.ToArray(), DateTime.UtcNow.AddDays(-20));
        WriteFile(targets[0].Path, "Data/0.pak", [1, 2, 3], DateTime.UtcNow.AddDays(-20));
        GameInstallMarker.Set(targets[0].Path);
        Assert.True(GameInstallMarker.IsIncomplete(targets[0].Path));

        using LanTransferReceiver receiver = CreateReceiver(session);
        await receiver.ReceiveAsync(await receiver.PrepareAsync(targets)).WaitAsync(Timeout);
        Assert.True(targets[0].IsCompleted);
        Assert.False(File.Exists(Path.Join(targets[0].Path, GameInstallMarker.FileName)));
        File.Delete(Path.Join(game.Path, GameInstallMarker.FileName));
        AssertSameContent(game.Path, targets[0].Path);
    }


    [Fact]
    public void PeerStatus_NeedsTheCurrentAndLaterItems()
    {
        var peer = new LanTransferPeerStatus("id", "PC", "127.0.0.1");
        Assert.False(peer.NeedsItem("a"));
        peer.Prepare("a");
        peer.Prepare("b");
        Assert.True(peer.NeedsItem("a"));

        // 比对之后只接收其中几项
        peer.Begin(100, ["b", "c", "d"]);
        Assert.False(peer.NeedsItem("a"));
        Assert.True(peer.NeedsItem("b"));
        Assert.True(peer.NeedsItem("d"));
        // 开始收后面的，说明前面的已收完；几条连接的先后可能颠倒
        peer.Advance("c");
        peer.Advance("b");
        Assert.False(peer.NeedsItem("b"));
        Assert.True(peer.NeedsItem("c"));
        Assert.True(peer.NeedsItem("d"));
        peer.End();
        Assert.False(peer.NeedsItem("d"));
        // 收完后又来接收
        peer.Prepare("b");
        Assert.True(peer.NeedsItem("b"));
    }


    [Fact]
    public void Revision_ChangesOnlyWhenSendingStops()
    {
        var item = new LanTransferShareItem(LanTransferItemKind.Game, "game", _root);
        CancellationToken token = item.BusyToken;
        item.SetBusy(false);
        Assert.Equal(0, item.Revision);
        item.SetBusy(true);
        item.SetBusy(true);
        Assert.Equal(1, item.Revision);
        Assert.True(item.IsBusy);
        Assert.True(SpinWait.SpinUntil(() => token.IsCancellationRequested, Timeout));
        Assert.False(item.BusyToken.IsCancellationRequested);
        item.SetBusy(false);
        Assert.False(item.IsBusy);
        Assert.Equal(1, item.Revision);
    }

}

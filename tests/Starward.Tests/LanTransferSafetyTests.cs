using Microsoft.Extensions.Logging.Abstractions;
using Starward.Features.LanTransfer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 局域网传输的版本兼容，以及接收游戏时的占用和中断标记。
/// </summary>
/// <remarks>和 <see cref="LanTransferNetworkTests"/> 使用相同的端口，同时运行时会连到对方的发送端。</remarks>
[Collection("LanTransferGames")]
public sealed class LanTransferSafetyTests : IDisposable
{

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _root = Path.Join(Path.GetTempPath(), $"lan_transfer_safety_{Guid.NewGuid():N}");


    public LanTransferSafetyTests()
    {
        Directory.CreateDirectory(_root);
    }


    public void Dispose() => Directory.Delete(_root, true);


    private static LanTransferServer StartServer() => LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Games, null);


    private static LanTransferRoute GetRoute(LanTransferServer server) => new(new IPEndPoint(IPAddress.Loopback, server.Port), null, false);


    private static LanTransferReceiver CreateReceiver(LanTransferSession session, int parallelism = 4)
    {
        return new LanTransferReceiver(NullLogger.Instance, session, parallelism, [TimeSpan.FromMilliseconds(50)]);
    }


    private string CreateGame(string name, string version, params int[] fileSizes)
    {
        string folder = Path.Join(_root, name);
        Directory.CreateDirectory(folder);
        string config = Path.Join(folder, "config.ini");
        File.WriteAllText(config, $"[General]\r\ngame_version={version}\r\n");
        // 两个版本的大小相同，修改时间也相同时会被当成同一个文件
        File.SetLastWriteTimeUtc(config, version is "2.0.0" ? DateTime.UtcNow : DateTime.UtcNow.AddDays(-30));
        for (int i = 0; i < fileSizes.Length; i++)
        {
            File.WriteAllBytes(Path.Join(folder, $"{i}.blk"), RandomNumberGenerator.GetBytes(fileSizes[i]));
        }
        return folder;
    }


    private static LanTransferShareItem CreateItem(string folder) => new(LanTransferItemKind.Game, Path.GetFileName(folder), folder) { GameBiz = "hk4e_cn", GameVersion = "2.0.0" };


    private static bool IsUpdated(string folder) => File.ReadAllText(Path.Join(folder, "config.ini")).Contains("game_version=2.0.0");



    #region 版本兼容


    [Theory]
    [InlineData(1, 1, 1, 1, 1)]
    // 一端更新后仍支持旧版本
    [InlineData(3, 1, 1, 1, 1)]
    [InlineData(1, 1, 3, 1, 1)]
    [InlineData(5, 2, 3, 1, 3)]
    // 一端不再支持另一端的版本
    [InlineData(3, 2, 1, 1, null)]
    [InlineData(1, 1, 3, 2, null)]
    // 早期没有填写版本的数据
    [InlineData(1, 1, 0, 0, null)]
    public void Negotiate_SelectsTheHighestCommonVersion(int version, int minVersion, int peerVersion, int peerMinVersion, int? expected)
    {
        Assert.Equal(expected, LanTransferProtocol.Negotiate(version, minVersion, peerVersion, peerMinVersion));
        Assert.Equal(expected, LanTransferProtocol.Negotiate(peerVersion, peerMinVersion, version, minVersion));
    }


    [Fact]
    public async Task Server_AcceptsNewerReceiversThatStillSupportItsVersion()
    {
        using LanTransferServer server = StartServer();
        LanTransferRequest CreateHello(int version, int minVersion) => new()
        {
            Operation = LanTransferProtocol.OperationHello,
            Protocol = version,
            MinProtocol = minVersion,
            ClientId = Guid.NewGuid().ToString("N"),
            Nonce = new byte[LanTransferProtocol.NonceLength],
        };
        using (LanTransferConnection connection = await LanTransferConnection.ConnectAsync(GetRoute(server), CancellationToken.None))
        {
            Assert.Equal(LanTransferProtocol.Version, (await connection.ExchangeAsync(CreateHello(LanTransferProtocol.Version + 5, LanTransferProtocol.MinVersion), Timeout)).Protocol);
        }
        using (LanTransferConnection connection = await LanTransferConnection.ConnectAsync(GetRoute(server), CancellationToken.None))
        {
            LanTransferRequest hello = CreateHello(LanTransferProtocol.Version + 5, LanTransferProtocol.Version + 1);
            Assert.Equal(LanTransferErrorKind.ProtocolMismatch, (await Assert.ThrowsAsync<LanTransferException>(() => connection.ExchangeAsync(hello, Timeout))).Kind);
        }
    }


    [Fact]
    public async Task UnknownOperation_IsRejectedWithoutClosingTheConnection()
    {
        using LanTransferServer server = StartServer();
        LanTransferSession session = await LanTransferSession.ConnectAsync(GetRoute(server), server.Code, CancellationToken.None);
        Assert.Equal(LanTransferProtocol.Version, session.Protocol);
        using LanTransferConnection connection = await session.OpenAsync(CancellationToken.None);
        await Assert.ThrowsAsync<LanTransferException>(() => connection.ExchangeAsync(new LanTransferRequest { Operation = "future" }, Timeout));
        Assert.Empty((await connection.ExchangeAsync(new LanTransferRequest { Operation = LanTransferProtocol.OperationItems }, Timeout)).Items!);
    }


    [Fact]
    public void UnknownItemKind_IsNotAccepted()
    {
        Assert.True(LanTransferChannel.Games.Accepts(LanTransferItemKind.Game));
        Assert.False(LanTransferChannel.Games.Accepts(LanTransferItemKind.Folder));
        Assert.True(LanTransferChannel.Files.Accepts(LanTransferItemKind.Folder));
        Assert.False(LanTransferChannel.Files.Accepts(LanTransferItemKind.Game));
        Assert.False(LanTransferChannel.Files.Accepts((LanTransferItemKind)99));
        Assert.False(LanTransferChannel.Games.Accepts((LanTransferItemKind)99));
    }


    #endregion



    #region 占用和中断标记


    [Fact]
    public void Marker_ReportsReceivingAndIncomplete()
    {
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(null));
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(Path.Join(_root, "missing")));
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(_root));

        // 没有替换过文件，不留下标记
        using (LanTransferMarker.Acquire(_root))
        {
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(_root));
            Assert.Equal(LanTransferErrorKind.TargetBusy, Assert.Throws<LanTransferException>(() => LanTransferMarker.Acquire(_root)).Kind);
            // 正在接收时不能去掉
            LanTransferMarker.Clear(_root);
            LanTransferMarker.ClearIncomplete(_root);
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(_root));
        }
        Assert.Empty(Directory.GetFiles(_root));

        using (LanTransferMarker marker = LanTransferMarker.Acquire(_root))
        {
            Parallel.For(0, 8, _ => marker.SetIncomplete());
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(_root));
        }
        Assert.Equal(LanTransferFolderState.Incomplete, LanTransferMarker.GetState(_root));

        // 再次接收但又没有收完，标记还在
        using (LanTransferMarker marker = LanTransferMarker.Acquire(_root))
        {
            Assert.True(marker.IsIncomplete);
        }
        Assert.Equal(LanTransferFolderState.Incomplete, LanTransferMarker.GetState(_root));

        using (LanTransferMarker marker = LanTransferMarker.Acquire(_root))
        {
            marker.SetCompleted();
            Assert.False(marker.IsIncomplete);
        }
        Assert.Empty(Directory.GetFiles(_root));
    }


    [Fact]
    public void ClearIncomplete_DeletesPartialFiles()
    {
        string partial = Path.Join(_root, "sub", "a.blk.00000000.mwpart");
        Directory.CreateDirectory(Path.GetDirectoryName(partial)!);
        File.WriteAllText(partial, "a");
        // 没有标记时不去翻整个游戏目录
        LanTransferMarker.ClearIncomplete(_root);
        Assert.True(File.Exists(partial));

        using (LanTransferMarker marker = LanTransferMarker.Acquire(_root))
        {
            marker.SetIncomplete();
        }
        LanTransferMarker.ClearIncomplete(_root);
        Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
    }


    [Fact]
    public async Task InterruptedTransfer_KeepsFinishedGamesAndMarksTheOther()
    {
        string source1 = CreateGame("source1", "2.0.0", 1_000_000, 2_000_000), source2 = CreateGame("source2", "2.0.0", 1_000, 60_000_000);
        string target1 = CreateGame("target1", "1.0.0", 500, 500), target2 = CreateGame("target2", "1.0.0", 500, 500);
        using LanTransferServer server = StartServer();
        server.Items = [CreateItem(source1), CreateItem(source2)];
        LanTransferSession session = await LanTransferSession.ConnectAsync(GetRoute(server), server.Code, CancellationToken.None);
        List<LanTransferItemInfo> items = await session.GetItemsAsync(CancellationToken.None);
        LanTransferTarget[] CreateTargets() => [new(items[0], target1), new(items[1], target2)];

        List<LanTransferTarget> completed = [];
        var progress = new SynchronousProgress<LanTransferTarget>(completed.Add);
        LanTransferTarget[] targets = CreateTargets();
        using var cts = new CancellationTokenSource();
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            LanTransferPlan plan = await receiver.PrepareAsync(targets);
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(target1));
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(target2));
            // 第二个游戏里的小文件已经替换，大文件还没有收完
            Task receiving = receiver.ReceiveAsync(plan, progress, cts.Token);
            while (!targets[1].IsIncomplete && !receiving.IsCompleted)
            {
                await Task.Yield();
            }
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
        }
        Assert.Equal([targets[0]], completed);
        Assert.True(IsUpdated(target1));
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(target1));
        Assert.False(targets[0].IsIncomplete);
        Assert.False(IsUpdated(target2));
        Assert.Equal(LanTransferFolderState.Incomplete, LanTransferMarker.GetState(target2));
        Assert.True(targets[1].IsIncomplete);

        // 发送没有收完的游戏时，标记和临时文件不会一起发出去
        Assert.DoesNotContain(LanTransferScanner.Scan(LanTransferItemKind.Game, target2).Files, x => x.Path.EndsWith(".mwpart"));

        completed.Clear();
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            await receiver.ReceiveAsync(await receiver.PrepareAsync(CreateTargets()), progress);
        }
        Assert.Equal(2, completed.Count);
        Assert.True(IsUpdated(target2));
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(target2));
        Assert.Equal(["0.blk", "1.blk", "config.ini"], Directory.GetFiles(target2).Select(x => Path.GetFileName(x)).Order());
    }


    [Fact]
    public async Task CanceledBeforeReplacingAnyFile_LeavesNoMarker()
    {
        string source = CreateGame("source", "2.0.0", 60_000_000), target = CreateGame("target", "1.0.0", 500);
        using LanTransferServer server = StartServer();
        server.Items = [CreateItem(source)];
        LanTransferSession session = await LanTransferSession.ConnectAsync(GetRoute(server), server.Code, CancellationToken.None);
        LanTransferItemInfo item = Assert.Single(await session.GetItemsAsync(CancellationToken.None));

        // 对照之后没有开始接收，例如在确认时取消
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            await receiver.PrepareAsync([new LanTransferTarget(item, target)]);
            using LanTransferReceiver other = CreateReceiver(session);
            Assert.Equal(LanTransferErrorKind.TargetBusy, (await Assert.ThrowsAsync<LanTransferException>(() => other.PrepareAsync([new LanTransferTarget(item, target)]))).Kind);
            Assert.Equal(LanTransferFolderState.Receiving, LanTransferMarker.GetState(target));
        }
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(target));

        using var cts = new CancellationTokenSource();
        using (LanTransferReceiver receiver = CreateReceiver(session))
        {
            Task receiving = receiver.ReceiveAsync(await receiver.PrepareAsync([new LanTransferTarget(item, target)]), null, cts.Token);
            while (receiver.Progress.NetworkBytes < 5_000_000 && !receiving.IsCompleted)
            {
                await Task.Yield();
            }
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
        }
        Assert.Equal(LanTransferFolderState.None, LanTransferMarker.GetState(target));
        // 收到一半的留着，下次继续
        Assert.Single(Directory.GetFiles(target, "*.mwpart"));
        Assert.Equal(500, new FileInfo(Path.Join(target, "0.blk")).Length);
    }


    #endregion



    /// <summary><see cref="Progress{T}"/> 会换线程报告，测试里需要立即记录。</summary>
    private sealed class SynchronousProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

}

using Microsoft.Extensions.Logging.Abstractions;
using Starward.Features.LanTransfer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>局域网传输：两端都在本机，经由回环地址真实收发。</summary>
public sealed class LanTransferTests : IDisposable
{

    private readonly string _root = Path.Join(Path.GetTempPath(), $"moonward-transfer-{Guid.NewGuid():N}");

    private readonly string _source;

    private readonly string _target;


    public LanTransferTests()
    {
        _source = Path.Join(_root, "source");
        _target = Path.Join(_root, "target");
        Directory.CreateDirectory(_source);
    }


    public void Dispose() => Directory.Delete(_root, true);


    private static LanTransferServer StartServer() => LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Files, null);


    private static Task<LanTransferSession> ConnectAsync(LanTransferServer server, string? code = null)
    {
        return LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, server.Port), null, false), code ?? server.Code, CancellationToken.None);
    }


    private static LanTransferReceiver CreateReceiver(LanTransferSession session, int parallelism = 4)
    {
        return new LanTransferReceiver(NullLogger.Instance, session, parallelism, [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)]);
    }


    private static string WriteFile(string folder, string relativePath, byte[] content, DateTime? modified = null)
    {
        string path = Path.Join(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        if (modified is not null)
        {
            File.SetLastWriteTimeUtc(path, modified.Value);
        }
        return path;
    }


    private static void AssertSameFile(string expected, string actual)
    {
        Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));
        Assert.Equal(File.GetLastWriteTimeUtc(expected), File.GetLastWriteTimeUtc(actual));
    }


    private static string[] GetRelativeFiles(string folder)
    {
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(folder, x).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
    }


    private async Task<LanTransferTarget> CreateTargetAsync(LanTransferSession session, int index = 0, string? path = null)
    {
        List<LanTransferItemInfo> items = await session.GetItemsAsync(CancellationToken.None);
        return new LanTransferTarget(items[index], path ?? _target);
    }


    private static async Task<(LanTransferPlan Plan, LanTransferReceiver Receiver)> TransferAsync(LanTransferSession session, params LanTransferTarget[] targets)
    {
        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        await receiver.ReceiveAsync(plan);
        return (plan, receiver);
    }



    #region 收发


    [Fact]
    public async Task FolderAndFile_AreCopiedWithContentAndTime()
    {
        WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(5_000_000), new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        WriteFile(_source, "子文件夹/深一层/中文 名字.txt", "内容"u8.ToArray());
        WriteFile(_source, "empty.dat", []);
        for (int i = 0; i < 200; i++)
        {
            WriteFile(_source, $"many/{i}.bin", RandomNumberGenerator.GetBytes(i * 37));
        }
        Directory.CreateDirectory(Path.Join(_source, "空文件夹", "里层"));
        string single = WriteFile(_root, "single.bin", RandomNumberGenerator.GetBytes(3_000_000));

        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source), new LanTransferShareItem(LanTransferItemKind.File, "single.bin", single)];
        LanTransferSession session = await ConnectAsync(server);
        string singleTarget = Path.Join(_root, "received", "single.bin");
        (LanTransferPlan plan, LanTransferReceiver receiver) = await TransferAsync(session, await CreateTargetAsync(session), await CreateTargetAsync(session, 1, singleTarget));

        Assert.All(plan.Targets, x => Assert.True(x.IsCompleted));
        Assert.Equal(GetRelativeFiles(_source), GetRelativeFiles(_target));
        foreach (string file in GetRelativeFiles(_source))
        {
            AssertSameFile(Path.Join(_source, file), Path.Join(_target, file));
        }
        AssertSameFile(single, singleTarget);
        Assert.True(Directory.Exists(Path.Join(_target, "空文件夹", "里层")));
        Assert.Equal(receiver.Progress.TotalBytes, receiver.Progress.FinishedBytes);
        Assert.Equal(receiver.Progress.TotalFiles, receiver.Progress.FinishedFiles);

        LanTransferPeerStatus peer = Assert.Single(server.Peers);
        Assert.True(peer.IsCompleted);
        Assert.Equal(peer.TotalBytes, peer.SentBytes);
    }


    [Fact]
    public async Task SecondTransfer_OnlySendsChangedFiles()
    {
        for (int i = 0; i < 20; i++)
        {
            WriteFile(_source, $"{i}.bin", RandomNumberGenerator.GetBytes(10_000));
        }
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        await TransferAsync(session, await CreateTargetAsync(session));

        WriteFile(_source, "3.bin", RandomNumberGenerator.GetBytes(12_000));
        WriteFile(_source, "new.bin", RandomNumberGenerator.GetBytes(500));
        // 大小没变、内容变了
        WriteFile(_source, "7.bin", RandomNumberGenerator.GetBytes(10_000), DateTime.UtcNow.AddMinutes(1));
        WriteFile(_target, "local-only.txt", "本机自己的文件"u8.ToArray());
        (LanTransferPlan plan, LanTransferReceiver receiver) = await TransferAsync(session, await CreateTargetAsync(session));

        Assert.Equal(["3.bin", "7.bin", "new.bin"], plan.Files.Select(x => x.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(18, plan.Targets[0].UnchangedFiles.Count);
        Assert.Equal(22_500, receiver.Progress.NetworkBytes);
        AssertSameFile(Path.Join(_source, "7.bin"), Path.Join(_target, "7.bin"));
        Assert.True(File.Exists(Path.Join(_target, "local-only.txt")));
    }


    [Fact]
    public async Task SameContentWithDifferentTime_IsNotTransferred()
    {
        byte[] content = RandomNumberGenerator.GetBytes(2_500_000);
        string source = WriteFile(_source, "a.bin", content, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        string target = WriteFile(_target, "a.bin", content, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        (LanTransferPlan plan, LanTransferReceiver receiver) = await TransferAsync(session, await CreateTargetAsync(session));

        Assert.Empty(plan.Files);
        Assert.Equal(0, receiver.Progress.NetworkBytes);
        AssertSameFile(source, target);
    }


    [Fact]
    public async Task CanceledTransfer_ResumesFromPartialFile()
    {
        string source = WriteFile(_source, "big.bin", RandomNumberGenerator.GetBytes(60_000_000));
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync([await CreateTargetAsync(session)]);
        using var cts = new CancellationTokenSource();
        Task receiving = receiver.ReceiveAsync(plan, null, cts.Token);
        while (receiver.Progress.NetworkBytes < 5_000_000)
        {
            await Task.Yield();
        }
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
        Assert.False(File.Exists(Path.Join(_target, "big.bin")));
        long partial = new FileInfo(Assert.Single(Directory.GetFiles(_target, "*.mwpart"))).Length;
        Assert.InRange(partial, 5_000_000, 59_999_999);

        (_, LanTransferReceiver second) = await TransferAsync(session, await CreateTargetAsync(session));
        Assert.Equal(60_000_000 - partial, second.Progress.NetworkBytes);
        Assert.Equal(60_000_000, second.Progress.FinishedBytes);
        AssertSameFile(source, Path.Join(_target, "big.bin"));
        Assert.Empty(Directory.GetFiles(_target, "*.mwpart"));
    }


    [Fact]
    public async Task CorruptedPartialFile_IsDiscarded()
    {
        string source = WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(3_000_000));
        var info = new FileInfo(source);
        Directory.CreateDirectory(_target);
        File.WriteAllBytes(LanTransferPath.GetPartialPath(Path.Join(_target, "a.bin"), info.Length, info.LastWriteTimeUtc.Ticks), RandomNumberGenerator.GetBytes(1_000_000));
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        (LanTransferPlan plan, LanTransferReceiver receiver) = await TransferAsync(session, await CreateTargetAsync(session));

        Assert.True(plan.Targets[0].IsCompleted);
        Assert.Equal(3_000_000, receiver.Progress.FinishedBytes);
        AssertSameFile(source, Path.Join(_target, "a.bin"));
    }


    [Fact]
    public async Task FileChangedAfterListing_IsReceivedInNewVersion()
    {
        WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(1_000));
        WriteFile(_source, "deleted.bin", RandomNumberGenerator.GetBytes(1_000));
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync([await CreateTargetAsync(session)]);
        string source = WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(2_345));
        File.Delete(Path.Join(_source, "deleted.bin"));
        await receiver.ReceiveAsync(plan);

        AssertSameFile(source, Path.Join(_target, "a.bin"));
        Assert.False(plan.Targets[0].IsCompleted);
        Assert.Equal("deleted.bin", Assert.Single(plan.Targets[0].UnfinishedFiles).RelativePath);
        Assert.False(Assert.Single(server.Peers).IsCompleted);
    }


    [Fact]
    public async Task HardLinkedTarget_KeepsTheOtherLinkUnchanged()
    {
        byte[] old = RandomNumberGenerator.GetBytes(1_000);
        WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(2_000));
        string target = WriteFile(_target, "a.bin", old);
        string other = Path.Join(_root, "other.bin");
        File.CreateHardLink(other, target);
        File.SetAttributes(target, FileAttributes.ReadOnly);
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        await TransferAsync(session, await CreateTargetAsync(session));

        AssertSameFile(Path.Join(_source, "a.bin"), target);
        Assert.Equal(old, File.ReadAllBytes(other));
        File.SetAttributes(other, FileAttributes.Normal);
    }


    [Fact]
    public async Task SkipOverwrites_KeepsLocalFiles()
    {
        WriteFile(_source, "a.bin", RandomNumberGenerator.GetBytes(1_000));
        WriteFile(_source, "b.bin", RandomNumberGenerator.GetBytes(1_000));
        byte[] local = RandomNumberGenerator.GetBytes(50);
        WriteFile(_target, "a.bin", local);
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync([await CreateTargetAsync(session)]);
        Assert.Equal("a.bin", Assert.Single(plan.Overwrites).RelativePath);
        plan.SkipOverwrites();
        await receiver.ReceiveAsync(plan);

        Assert.Equal(local, File.ReadAllBytes(Path.Join(_target, "a.bin")));
        Assert.True(File.Exists(Path.Join(_target, "b.bin")));
        Assert.True(plan.Targets[0].IsCompleted);
        Assert.Equal(1, plan.Targets[0].SkippedCount);
    }


    [Fact]
    public async Task MultipleReceivers_GetTheSameContent()
    {
        for (int i = 0; i < 30; i++)
        {
            WriteFile(_source, $"{i}.bin", RandomNumberGenerator.GetBytes(300_000));
        }
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        string[] targets = Enumerable.Range(0, 5).Select(x => Path.Join(_root, $"target{x}")).ToArray();
        await Task.WhenAll(targets.Select(async path =>
        {
            LanTransferSession session = await ConnectAsync(server);
            await TransferAsync(session, await CreateTargetAsync(session, 0, path));
        }));

        Assert.Equal(5, server.Peers.Count);
        Assert.All(server.Peers, x => Assert.True(x.IsCompleted));
        foreach (string target in targets)
        {
            Assert.All(GetRelativeFiles(_source), x => AssertSameFile(Path.Join(_source, x), Path.Join(target, x)));
        }
    }


    [Fact]
    public async Task ServerStopped_ReportsDisconnected()
    {
        WriteFile(_source, "big.bin", RandomNumberGenerator.GetBytes(60_000_000));
        // 占住固定端口，让被测的用系统分配的端口：停止后固定端口可能马上被同时运行的其他测试拿去，重连时会连到那边
        using LanTransferServer occupied = StartServer();
        LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync([await CreateTargetAsync(session)]);
        Task receiving = receiver.ReceiveAsync(plan);
        while (receiver.Progress.NetworkBytes < 5_000_000)
        {
            await Task.Yield();
        }
        server.Dispose();
        var ex = await Assert.ThrowsAsync<LanTransferException>(() => receiving);
        Assert.Equal(LanTransferErrorKind.Disconnected, ex.Kind);
    }


    [Fact]
    public async Task BrokenConnection_IsResumedAutomatically()
    {
        string source = WriteFile(_source, "big.bin", RandomNumberGenerator.GetBytes(30_000_000));
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        // 每条连接最多转发 8 MB 就断开
        using var proxy = new BreakingProxy(server.Port, 8_000_000);
        LanTransferSession session = await LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, proxy.Port), null, false), server.Code, CancellationToken.None);
        (LanTransferPlan plan, LanTransferReceiver receiver) = await TransferAsync(session, await CreateTargetAsync(session));

        Assert.True(plan.Targets[0].IsCompleted);
        Assert.True(proxy.BrokenCount >= 3);
        Assert.Equal(30_000_000, receiver.Progress.FinishedBytes);
        AssertSameFile(source, Path.Join(_target, "big.bin"));
    }


    #endregion



    #region 游戏


    [Fact]
    public async Task Game_SkipsAccountDataAndWritesConfigLast()
    {
        WriteFile(_source, "config.ini", "game_version=2.0.0"u8.ToArray());
        WriteFile(_source, "Game.exe", RandomNumberGenerator.GetBytes(1_000));
        WriteFile(_source, "Data/StreamingAssets/a.blk", RandomNumberGenerator.GetBytes(1_000));
        WriteFile(_source, "Data/StreamingAssets/b.blk_tmp", RandomNumberGenerator.GetBytes(1_000));
        WriteFile(_source, "Data/webCaches/2.1/Cache/data_2", "authkey"u8.ToArray());
        WriteFile(_source, "Data/SDKCaches/account", "token"u8.ToArray());
        WriteFile(_source, "Data/Persistent/LocalStorage/USD_100000001.bin", "uid"u8.ToArray());
        WriteFile(_source, "ScreenShot/1.png", "png"u8.ToArray());
        WriteFile(_source, "APMCrashReporter/APMLog.dll", "dll"u8.ToArray());
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Game, "游戏", _source) { GameBiz = "hk4e_cn", GameVersion = "2.0.0" }];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferTarget target = await CreateTargetAsync(session);
        Assert.Equal("hk4e_cn", target.Item.GameBiz);

        // 有文件没传成功时，不写版本记录
        LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync([target]);
        string moved = Path.Join(_root, "moved.exe");
        File.Move(Path.Join(_source, "Game.exe"), moved);
        await receiver.ReceiveAsync(plan);
        Assert.False(File.Exists(Path.Join(_target, "config.ini")));
        Assert.False(plan.Targets[0].IsCompleted);
        receiver.Dispose();

        File.Move(moved, Path.Join(_source, "Game.exe"));
        (plan, _) = await TransferAsync(session, await CreateTargetAsync(session));
        Assert.True(plan.Targets[0].IsCompleted);
        Assert.Equal(["APMCrashReporter/APMLog.dll", "Data/StreamingAssets/a.blk", "Game.exe", "config.ini"], GetRelativeFiles(_target));
    }


    #endregion



    #region 安全


    [Fact]
    public async Task WrongCode_IsRejectedAndLocked()
    {
        using LanTransferServer server = StartServer();
        LanTransferSession session = await ConnectAsync(server);
        string wrong = server.Code == "000000" ? "000001" : "000000";
        for (int i = 1; i < LanTransferProtocol.MaxFailedAttemptsPerAddress; i++)
        {
            Assert.Equal(LanTransferErrorKind.InvalidCode, (await Assert.ThrowsAsync<LanTransferException>(() => ConnectAsync(server, wrong))).Kind);
        }
        Assert.Equal(LanTransferErrorKind.Locked, (await Assert.ThrowsAsync<LanTransferException>(() => ConnectAsync(server, wrong))).Kind);
        // 锁定后正确的验证码也不行
        Assert.Equal(LanTransferErrorKind.Locked, (await Assert.ThrowsAsync<LanTransferException>(() => ConnectAsync(server))).Kind);
        Assert.Single(server.Peers);
        // 已经通过验证的设备不受影响
        Assert.Empty(await session.GetItemsAsync(CancellationToken.None));
    }


    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\secret.txt")]
    [InlineData("secret.txt")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("a.bin/../../secret.txt")]
    public async Task Server_OnlyServesListedFiles(string path)
    {
        WriteFile(_source, "a.bin", [1, 2, 3]);
        WriteFile(_root, "secret.txt", [4, 5, 6]);
        using LanTransferServer server = StartServer();
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "source", _source)];
        LanTransferSession session = await ConnectAsync(server);
        LanTransferTarget target = await CreateTargetAsync(session);
        await CreateReceiver(session).PrepareAsync([target]);
        using LanTransferConnection connection = await session.OpenAsync(CancellationToken.None);
        foreach (string operation in new[] { LanTransferProtocol.OperationGet, LanTransferProtocol.OperationHash })
        {
            var ex = await Assert.ThrowsAsync<LanTransferException>(() => connection.ExchangeAsync(new LanTransferRequest { Operation = operation, ItemId = target.Item.Id, Path = path, Size = 3 }, TimeSpan.FromSeconds(5)));
            Assert.Equal(LanTransferErrorKind.NotFound, ex.Kind);
        }
    }


    [Fact]
    public async Task RestartedServer_RequiresANewConnection()
    {
        LanTransferServer first = StartServer();
        LanTransferSession session = await ConnectAsync(first);
        first.Dispose();
        using LanTransferServer second = StartServer();
        // 默认端口已被占用时两次的端口不同，连不上也算符合预期
        var ex = await Assert.ThrowsAsync<LanTransferException>(() => session.GetItemsAsync(CancellationToken.None));
        Assert.True(ex.Kind is LanTransferErrorKind.Restarted or LanTransferErrorKind.ConnectFailed);
    }


    [Fact]
    public void Scanner_DoesNotFollowLinks()
    {
        string outside = Path.Join(_root, "outside");
        WriteFile(outside, "secret.txt", [1]);
        WriteFile(_source, "a.bin", [1]);
        using (var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.Join(_source, "link"), outside]) { CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        LanTransferFileList list = LanTransferScanner.Scan(LanTransferItemKind.Folder, _source);
        Assert.Equal("a.bin", Assert.Single(list.Files).Path);
    }


    [Theory]
    [InlineData("a.txt", true)]
    [InlineData("文件夹/子 文件夹/a.b.c", true)]
    [InlineData(".hidden/..a", true)]
    [InlineData("console.txt", true)]
    [InlineData("", false)]
    [InlineData("..", false)]
    [InlineData("../a", false)]
    [InlineData("a/../../b", false)]
    [InlineData("a/./b", false)]
    [InlineData("a//b", false)]
    [InlineData("/a", false)]
    [InlineData("a/", false)]
    [InlineData("a\\b", false)]
    [InlineData("..\\b", false)]
    [InlineData("C:/a", false)]
    [InlineData("C:a", false)]
    [InlineData("a.txt:stream", false)]
    [InlineData("a.", false)]
    [InlineData("a ", false)]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    [InlineData("folder/COM1.log", false)]
    [InlineData("a\u0001b", false)]
    [InlineData("a*", false)]
    public void Path_IsResolvedOnlyInsideRoot(string relativePath, bool expected)
    {
        string root = Path.Join(_root, "resolve");
        Assert.Equal(expected, LanTransferPath.TryResolve(root, relativePath, out string fullPath));
        if (expected)
        {
            Assert.Equal(Path.Join(root, relativePath.Replace('/', '\\')), fullPath);
        }
    }


    [Fact]
    public void Path_ResolvesInDriveRoot()
    {
        Assert.True(LanTransferPath.TryResolve("D:\\", "a/b.txt", out string fullPath));
        Assert.Equal("D:\\a\\b.txt", fullPath);
    }


    #endregion



    /// <summary>
    /// 模拟不稳定的网络：每条连接转发一定数量的数据后就断开。
    /// </summary>
    private sealed class BreakingProxy : IDisposable
    {

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        private readonly int _targetPort;

        private readonly int _limit;

        private int _brokenCount;


        public BreakingProxy(int targetPort, int limit)
        {
            _targetPort = targetPort;
            _limit = limit;
            _listener.Start();
            _ = AcceptAsync();
        }


        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public int BrokenCount => _brokenCount;


        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => ForwardAsync(client));
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        }


        private async Task ForwardAsync(TcpClient client)
        {
            using (client)
            using (var server = new TcpClient())
            {
                try
                {
                    await server.ConnectAsync(IPAddress.Loopback, _targetPort);
                    Task upload = client.GetStream().CopyToAsync(server.GetStream());
                    byte[] buffer = new byte[64 << 10];
                    int total = 0;
                    while (total < _limit)
                    {
                        int read = await server.GetStream().ReadAsync(buffer);
                        if (read == 0)
                        {
                            return;
                        }
                        await client.GetStream().WriteAsync(buffer.AsMemory(0, read));
                        total += read;
                    }
                    Interlocked.Increment(ref _brokenCount);
                }
                catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
            }
        }


        public void Dispose() => _listener.Dispose();

    }

}

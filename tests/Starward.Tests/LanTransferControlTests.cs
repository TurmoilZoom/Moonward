using Microsoft.Extensions.Logging.Abstractions;
using Starward.Features.LanTransfer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 局域网传输同时发给几台设备时的校验值缓存、机械硬盘排队、限速、单独断开和免验证码连接。
/// </summary>
public sealed class LanTransferControlTests : IDisposable
{

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = Path.Join(Path.GetTempPath(), $"lan_transfer_control_{Guid.NewGuid():N}");

    private readonly List<TcpListener> _relays = [];


    public LanTransferControlTests()
    {
        Directory.CreateDirectory(_root);
    }


    public void Dispose()
    {
        _relays.ForEach(x => x.Dispose());
        Directory.Delete(_root, true);
    }


    private static LanTransferServer StartServer(LanTransferSpeedLimiter? limiter, params LanTransferShareItem[] items)
    {
        LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Files, null, limiter);
        server.Items = items;
        return server;
    }


    private static Task<LanTransferSession> ConnectAsync(LanTransferServer server, string? code = null)
    {
        return LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, server.Port), null, false), code ?? server.Code, CancellationToken.None);
    }


    private static LanTransferReceiver CreateReceiver(LanTransferSession session, int parallelism = 4)
    {
        return new LanTransferReceiver(NullLogger.Instance, session, parallelism, [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)]);
    }


    private string WriteFile(string relativePath, byte[] content, DateTime? modified = null)
    {
        string path = Path.GetFullPath(Path.Join(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        if (modified is not null)
        {
            File.SetLastWriteTimeUtc(path, modified.Value);
        }
        return path;
    }


    private static LanTransferShareItem CreateFolderItem(string folder, string? diskId = null) => new(LanTransferItemKind.Folder, Path.GetFileName(folder), folder) { DiskId = diskId };


    /// <summary>
    /// 把第一项内容收到 <paramref name="target"/>。
    /// </summary>
    private static async Task<LanTransferPlan> ReceiveAsync(LanTransferSession session, string target, int parallelism = 4, CancellationToken cancellationToken = default)
    {
        List<LanTransferItemInfo> items = await session.GetItemsAsync(cancellationToken);
        using LanTransferReceiver receiver = CreateReceiver(session, parallelism);
        LanTransferPlan plan = await receiver.PrepareAsync([new LanTransferTarget(items[0], target)], cancellationToken);
        await receiver.ReceiveAsync(plan, cancellationToken: cancellationToken);
        return plan;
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



    #region 校验值缓存


    [Fact]
    public async Task HashCache_ReadsTheFileOnceUntilItChanges()
    {
        var cache = new LanTransferHashCache();
        byte[] content = RandomNumberGenerator.GetBytes(3_000_000);
        DateTime modified = DateTime.UtcNow.AddDays(-1);
        string path = WriteFile("a.bin", content, modified);
        Assert.Null(cache.Get(path, content.Length, modified.Ticks));
        Assert.Equal(SHA256.HashData(content), await cache.GetOrComputeAsync(path, content.Length, modified.Ticks, null, default));

        // 内容变了、大小和修改时间不变：得到旧的结果，说明没有再读文件
        byte[] changed = RandomNumberGenerator.GetBytes(content.Length);
        WriteFile("a.bin", changed, modified);
        Assert.Equal(SHA256.HashData(content), await cache.GetOrComputeAsync(path, content.Length, modified.Ticks, null, default));
        Assert.Equal(SHA256.HashData(content), cache.Get(path, content.Length, modified.Ticks));

        // 正常改动后修改时间会变
        Assert.Null(cache.Get(path, content.Length, modified.Ticks + 1));
        Assert.Equal(SHA256.HashData(changed), await cache.GetOrComputeAsync(path, content.Length, modified.Ticks + 1, null, default));
    }


    [Fact]
    public async Task HashCache_SharesOneComputationAndDoesNotKeepFailures()
    {
        var cache = new LanTransferHashCache();
        byte[] content = RandomNumberGenerator.GetBytes(40_000_000);
        string path = WriteFile("a.bin", content);
        Task<byte[]>[] tasks = Enumerable.Range(0, 8).Select(_ => cache.GetOrComputeAsync(path, content.Length, 1, null, default)).ToArray();
        Assert.All(tasks, x => Assert.Same(tasks[0], x));
        Assert.Equal(SHA256.HashData(content), await tasks[0]);

        string missing = Path.Join(_root, "missing.bin");
        await Assert.ThrowsAsync<FileNotFoundException>(() => cache.GetOrComputeAsync(missing, 3, 1, null, default));
        File.WriteAllBytes(missing, [1, 2, 3]);
        Assert.Equal(SHA256.HashData([1, 2, 3]), await cache.GetOrComputeAsync(missing, 3, 1, null, default));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetOrComputeAsync(path, content.Length, 2, null, cts.Token));
        Assert.Equal(SHA256.HashData(content), await cache.GetOrComputeAsync(path, content.Length, 2, null, default));
    }


    [Fact]
    public async Task SecondDevice_ComparesWithTheCachedHash()
    {
        byte[] content = RandomNumberGenerator.GetBytes(2_000_000);
        DateTime modified = DateTime.UtcNow.AddDays(-1);
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", content, modified))!;
        WriteFile("target1/a.bin", content, DateTime.UtcNow.AddDays(-9));
        WriteFile("target2/a.bin", content, DateTime.UtcNow.AddDays(-9));
        using LanTransferServer server = StartServer(null, CreateFolderItem(source));
        Assert.Empty((await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target1"))).Files);

        // 发送端再读一遍的话，会发现内容不同而重新传输
        WriteFile("source/a.bin", RandomNumberGenerator.GetBytes(content.Length), modified);
        Assert.Empty((await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target2"))).Files);
    }


    [Theory]
    [InlineData(false)]
    // 缓存的校验值对不上时从头重传，重传时重新计算
    [InlineData(true)]
    public async Task ResumedFile_UsesTheHashFromAnEarlierTransfer(bool outdated)
    {
        byte[] content = RandomNumberGenerator.GetBytes(6_000_000);
        DateTime modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string file = WriteFile("source/a.bin", content, modified);
        using LanTransferServer server = StartServer(null, CreateFolderItem(Path.GetDirectoryName(file)!));
        await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target1"));
        Assert.Equal(SHA256.HashData(content), LanTransferHashCache.Shared.Get(file, content.Length, modified.Ticks));

        if (outdated)
        {
            content = RandomNumberGenerator.GetBytes(content.Length);
            WriteFile("source/a.bin", content, modified);
        }
        string target = Path.Join(_root, "target2", "a.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(LanTransferPath.GetPartialPath(target, content.Length, modified.Ticks), content[..2_500_000]);
        LanTransferPlan plan = await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target2"));
        Assert.True(plan.Targets.Single().IsCompleted);
        Assert.Equal(content, File.ReadAllBytes(target));
        Assert.Equal(SHA256.HashData(content), LanTransferHashCache.Shared.Get(file, content.Length, modified.Ticks));
        long expected = outdated ? 3_500_000 + content.Length : 3_500_000;
        Assert.Equal(expected, server.Peers.Single(x => x.SentBytes != content.Length).SentBytes);
    }


    #endregion



    #region 读取与机械硬盘排队


    /// <summary>
    /// 记录有几处同时在读，可以让读取停住，模拟很慢的磁盘。
    /// </summary>
    private sealed class SlowFile(string path, Func<Task> delay) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, true)
    {
        public static int MaxReading;

        private static int _reading;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int reading = Interlocked.Increment(ref _reading);
            InterlockedMax(ref MaxReading, reading);
            try
            {
                await delay().WaitAsync(cancellationToken);
                return await base.ReadAsync(buffer, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _reading);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) { }
        }
    }


    [Theory]
    [InlineData(null)]
    [InlineData("disk")]
    public async Task Reader_ReturnsTheRequestedPart(string? diskId)
    {
        byte[] content = RandomNumberGenerator.GetBytes((17 << 20) + 5);
        string path = WriteFile("a.bin", content);
        foreach ((int offset, int length) in new[] { (0, 0), (0, 1), (0, 1 << 20), (3, (1 << 20) + 1), (0, 8 << 20), (7, (8 << 20) + 1), (0, content.Length), (content.Length, 0), (content.Length - 9, 9) })
        {
            using FileStream file = LanTransferFileReader.Open(path);
            file.Position = offset;
            using var received = new MemoryStream();
            await using (var reader = new LanTransferFileReader(file, length, diskId, default))
            {
                while (await reader.ReadAsync() is { Length: > 0 } block)
                {
                    received.Write(block.Span);
                }
                Assert.Equal(0, (await reader.ReadAsync()).Length);
            }
            Assert.True(content.AsSpan(offset, length).SequenceEqual(received.ToArray()));
            // 续传时接着从这里写入
            Assert.Equal(offset + length, file.Position);
        }

        using FileStream truncated = LanTransferFileReader.Open(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await Assert.ThrowsAsync<EndOfStreamException>(() => LanTransferFileReader.AppendToHashAsync(truncated, hash, content.Length + 1, diskId, default));
    }


    [Fact]
    public async Task SameRotationalDisk_IsReadByOneAtATime()
    {
        string path = WriteFile("a.bin", RandomNumberGenerator.GetBytes(20 << 20));
        async Task ReadAllAsync(string? diskId)
        {
            using var file = new SlowFile(path, () => Task.Delay(20));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await LanTransferFileReader.AppendToHashAsync(file, hash, 20 << 20, diskId, default);
        }
        string disk = Guid.NewGuid().ToString();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ReadAllAsync(disk)));
        Assert.Equal(1, SlowFile.MaxReading);
        // 固态硬盘和不同的机械硬盘不排队
        await Task.WhenAll(ReadAllAsync(null), ReadAllAsync(null), ReadAllAsync(Guid.NewGuid().ToString()), ReadAllAsync(Guid.NewGuid().ToString()));
        Assert.True(SlowFile.MaxReading > 1);
    }


    /// <summary>
    /// 占住一块机械硬盘，直到释放。
    /// </summary>
    private async Task<IAsyncDisposable> HoldDiskAsync(string diskId)
    {
        var started = new TaskCompletionSource();
        var file = new SlowFile(WriteFile($"{Guid.NewGuid():N}.bin", [1]), () => { started.TrySetResult(); return Task.Delay(System.Threading.Timeout.Infinite); });
        var reader = new LanTransferFileReader(file, 1, diskId, default);
        Task reading = reader.ReadAsync().AsTask();
        await started.Task;
        return new Holder(async () =>
        {
            await reader.DisposeAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
            await file.DisposeAsync();
        });
    }


    private sealed class Holder(Func<Task> release) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await release();
    }


    [Fact]
    public async Task BusyDisk_KeepsTheOtherDeviceWaiting()
    {
        string disk = Guid.NewGuid().ToString();
        byte[] content = RandomNumberGenerator.GetBytes(3_000_000);
        DateTime modified = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", content, modified))!;
        using LanTransferServer server = StartServer(null, CreateFolderItem(source, disk));
        server.PendingInterval = TimeSpan.FromMilliseconds(100);
        LanTransferSession session = await ConnectAsync(server);
        Assert.True(session.IsRotational);
        LanTransferItemInfo item = Assert.Single(await session.GetItemsAsync(default));
        using LanTransferConnection connection = await session.OpenAsync(default);
        LanTransferRequest CreateRequest(string operation, long offset) => new() { Operation = operation, ItemId = item.Id, Path = "a.bin", Size = content.Length, ModifiedTime = modified.Ticks, Offset = offset };
        await connection.ExchangeAsync(new LanTransferRequest { Operation = LanTransferProtocol.OperationFiles, ItemId = item.Id }, Timeout);
        await connection.ReadFileListAsync(Timeout);

        // 续传和比对都要先读完，等待的时间比时限长，但一直有提示
        TimeSpan timeout = TimeSpan.FromMilliseconds(600);
        IAsyncDisposable holder = await HoldDiskAsync(disk);
        Assert.Equal(1_000_000, (await connection.ExchangeAsync(CreateRequest(LanTransferProtocol.OperationGet, 2_000_000), timeout)).Length);
        Task<LanTransferResponse> ready = connection.ReadResponseAsync(timeout);
        await Task.Delay(1500);
        Assert.False(ready.IsCompleted);
        await holder.DisposeAsync();
        await ready;
        byte[] rest = new byte[1_000_000 + LanTransferProtocol.HashLength];
        using (var stall = new LanTransferStallTimer(default))
        {
            await connection.ReadExactlyAsync(rest, stall, Timeout);
        }
        Assert.Equal([.. content[2_000_000..], .. SHA256.HashData(content)], rest);

        // 换一个修改时间，上面算好的校验值就用不上了
        modified = modified.AddDays(1);
        File.SetLastWriteTimeUtc(Path.Join(source, "a.bin"), modified);
        holder = await HoldDiskAsync(disk);
        Task<LanTransferResponse> hash = connection.ExchangeAsync(CreateRequest(LanTransferProtocol.OperationHash, 0), timeout);
        await Task.Delay(1500);
        Assert.False(hash.IsCompleted);
        await holder.DisposeAsync();
        Assert.Equal(SHA256.HashData(content), (await hash).Hash);
    }


    [Fact]
    public async Task DevicesQueuedOnOneDisk_AllGetTheSameContent()
    {
        for (int i = 0; i < 30; i++)
        {
            WriteFile($"source/{i}.bin", RandomNumberGenerator.GetBytes(i % 10 == 0 ? 10_000_000 + i : i * 1000));
        }
        string source = Path.Join(_root, "source");
        using LanTransferServer server = StartServer(null, CreateFolderItem(source, Guid.NewGuid().ToString()));
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async i => Assert.True((await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, $"target{i}"), 1)).Targets.Single().IsCompleted)));
        for (int i = 0; i < 4; i++)
        {
            Assert.All(Directory.GetFiles(source), x => Assert.Equal(File.ReadAllBytes(x), File.ReadAllBytes(Path.Join(_root, $"target{i}", Path.GetFileName(x)))));
        }
    }


    #endregion



    #region 限速


    [Theory]
    [InlineData(1, 2, 2)]
    [InlineData(20, 1, 20)]
    [InlineData(100, 8, 100)]
    public async Task SpeedLimiter_LimitsTheTotalOfAllConnections(int limit, int connections, int megabytes)
    {
        var limiter = new LanTransferSpeedLimiter { BytesPerSecond = (long)limit << 20 };
        long remaining = (long)megabytes << 20;
        var stopwatch = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, connections).Select(_ => Task.Run(async () =>
        {
            while (Interlocked.Read(ref remaining) > 0)
            {
                Interlocked.Add(ref remaining, -await limiter.WaitAsync(LanTransferProtocol.BufferSize, default));
            }
        })));
        double speed = megabytes / stopwatch.Elapsed.TotalSeconds;
        Assert.InRange(speed, limit * 0.8, limit * 1.2);
    }


    [Fact]
    public async Task SpeedLimiter_DoesNotSplitWithoutLimit()
    {
        var limiter = new LanTransferSpeedLimiter();
        Assert.Equal(LanTransferProtocol.BufferSize, await limiter.WaitAsync(LanTransferProtocol.BufferSize, default));
        limiter.BytesPerSecond = 1 << 20;
        Assert.InRange(await limiter.WaitAsync(LanTransferProtocol.BufferSize, default), 1, LanTransferProtocol.BufferSize / 4);
        Assert.Equal(100, await limiter.WaitAsync(100, default));
    }


    [Fact]
    public async Task SpeedLimit_CanBeChangedDuringTheTransfer()
    {
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", RandomNumberGenerator.GetBytes(60_000_000)))!;
        var limiter = new LanTransferSpeedLimiter { BytesPerSecond = 5 << 20 };
        using LanTransferServer server = StartServer(limiter, CreateFolderItem(source));
        Task[] receiving = [ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target1")), ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target2"))];
        await WaitUntilAsync(() => server.Peers.Count(x => x.SentBytes > 0) == 2);
        long before = server.Peers.Sum(x => x.SentBytes);
        await Task.Delay(2000);
        long sent = server.Peers.Sum(x => x.SentBytes) - before;
        Assert.InRange(sent / 2 / (double)(1 << 20), 3, 6);
        // 按这个速度全部传完要二十多秒
        limiter.BytesPerSecond = 0;
        await Task.WhenAll(receiving).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(File.ReadAllBytes(Path.Join(source, "a.bin")), File.ReadAllBytes(Path.Join(_root, "target2", "a.bin")));
    }


    #endregion



    #region 单独断开


    [Fact]
    public async Task DisconnectedDevice_NeedsTheNewCodeAndOthersContinue()
    {
        byte[] content = RandomNumberGenerator.GetBytes(20_000_000);
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", content))!;
        var limiter = new LanTransferSpeedLimiter { BytesPerSecond = 10 << 20 };
        using LanTransferServer server = StartServer(limiter, CreateFolderItem(source));
        string oldCode = server.Code;
        LanTransferSession kept = await ConnectAsync(server);
        Task<LanTransferPlan> keptTask = ReceiveAsync(kept, Path.Join(_root, "target1"));
        await WaitUntilAsync(() => server.Peers.SingleOrDefault()?.SentBytes > 0);
        LanTransferPeerStatus keptPeer = server.Peers.Single();
        LanTransferSession removed = await ConnectAsync(server);
        Task<LanTransferPlan> removedTask = ReceiveAsync(removed, Path.Join(_root, "target2"));
        await WaitUntilAsync(() => server.Peers.Count == 2 && server.Peers.All(x => x.SentBytes > 2_000_000));

        LanTransferPeerStatus removedPeer = server.Peers.Single(x => x != keptPeer);
        server.Disconnect(removedPeer);
        // 不会一直重连
        LanTransferException exception = await Assert.ThrowsAsync<LanTransferException>(() => removedTask.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(LanTransferErrorKind.Removed, exception.Kind);
        Assert.Equal(keptPeer, Assert.Single(server.Peers));
        await WaitUntilAsync(() => !removedPeer.IsConnected);
        long sent = removedPeer.SentBytes;

        Assert.NotEqual(oldCode, server.Code);
        Assert.Equal(LanTransferErrorKind.Removed, (await Assert.ThrowsAsync<LanTransferException>(() => removed.GetItemsAsync(default))).Kind);
        Assert.Equal(LanTransferErrorKind.InvalidCode, (await Assert.ThrowsAsync<LanTransferException>(() => ConnectAsync(server, oldCode))).Kind);

        // 另一台设备不受影响，断线重连也不用新的验证码
        Assert.NotEmpty(await kept.GetItemsAsync(default));
        Assert.False(keptTask.IsCompleted);
        limiter.BytesPerSecond = 0;
        Assert.True((await keptTask).Targets.Single().IsCompleted);
        Assert.Equal(content, File.ReadAllBytes(Path.Join(_root, "target1", "a.bin")));
        Assert.True(keptPeer.IsCompleted);
        Assert.Equal(sent, removedPeer.SentBytes);

        // 用新的验证码连接后接着传
        LanTransferPlan plan = await ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target2"));
        Assert.True(plan.Targets.Single().IsCompleted);
        Assert.Equal(content, File.ReadAllBytes(Path.Join(_root, "target2", "a.bin")));
        Assert.InRange(server.Peers.Single(x => x != keptPeer).SentBytes, 1, content.Length - 1_000_000);
    }


    [Fact]
    public async Task DisconnectingAWaitingDevice_DoesNotStopTheSharedHash()
    {
        string disk = Guid.NewGuid().ToString();
        byte[] content = RandomNumberGenerator.GetBytes(2_000_000);
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", content, DateTime.UtcNow.AddDays(-1)))!;
        WriteFile("target1/a.bin", content, DateTime.UtcNow.AddDays(-9));
        WriteFile("target2/a.bin", content, DateTime.UtcNow.AddDays(-9));
        using LanTransferServer server = StartServer(null, CreateFolderItem(source, disk));
        IAsyncDisposable holder = await HoldDiskAsync(disk);
        // 第一台发起计算，第二台等它的结果
        Task<LanTransferPlan> first = ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target1"), 1);
        await WaitUntilAsync(() => server.Peers.Single().IsConnected);
        await Task.Delay(300);
        LanTransferPeerStatus firstPeer = server.Peers.Single();
        Task<LanTransferPlan> second = ReceiveAsync(await ConnectAsync(server), Path.Join(_root, "target2"), 1);
        await Task.Delay(300);

        server.Disconnect(firstPeer);
        Assert.Equal(LanTransferErrorKind.Removed, (await Assert.ThrowsAsync<LanTransferException>(() => first.WaitAsync(TimeSpan.FromSeconds(3)))).Kind);
        Assert.False(second.IsCompleted);
        await holder.DisposeAsync();
        Assert.Empty((await second).Files);
    }


    #endregion



    #region 免验证码


    /// <summary>
    /// 不带验证码连接。
    /// </summary>
    /// <param name="server">发送端。</param>
    /// <param name="localAddress">从本机的哪个地址连接，用来模拟不同的设备。</param>
    /// <param name="code">用户输入的验证码。</param>
    private Task<LanTransferSession> ConnectFromAsync(LanTransferServer server, string localAddress = "127.0.0.1", string? code = null)
    {
        int port = localAddress == "127.0.0.1" ? server.Port : StartRelay(server.Port, IPAddress.Parse(localAddress));
        return LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, port), null, false), code, CancellationToken.None);
    }


    /// <summary>
    /// 把连接从指定的本机地址转发给发送端。
    /// </summary>
    /// <returns>转发监听的端口。</returns>
    private int StartRelay(int serverPort, IPAddress localAddress)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _relays.Add(listener);
        _ = Task.Run(async () =>
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                var target = new TcpClient(new IPEndPoint(localAddress, 0));
                await target.ConnectAsync(IPAddress.Loopback, serverPort);
                // 任何一边断开，另一边也断开
                _ = Task.WhenAny(client.GetStream().CopyToAsync(target.GetStream()), target.GetStream().CopyToAsync(client.GetStream())).ContinueWith(_ =>
                {
                    client.Dispose();
                    target.Dispose();
                });
            }
        });
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }


    private async Task<LanTransferErrorKind> GetConnectErrorAsync(LanTransferServer server, string localAddress = "127.0.0.1", string? code = null)
    {
        return (await Assert.ThrowsAsync<LanTransferException>(() => ConnectFromAsync(server, localAddress, code))).Kind;
    }


    [Fact]
    public async Task OpenServer_NeedsNoCode()
    {
        byte[] content = RandomNumberGenerator.GetBytes(100_000);
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", content))!;
        using LanTransferServer server = StartServer(null, CreateFolderItem(source));
        // 不带验证码的尝试不算输错，之后仍可以输入
        for (int i = 0; i < LanTransferProtocol.MaxFailedAttemptsPerAddress + 1; i++)
        {
            Assert.Equal(LanTransferErrorKind.CodeRequired, await GetConnectErrorAsync(server));
        }
        await ConnectAsync(server);

        server.RequiresCode = false;
        LanTransferSession session = await ConnectFromAsync(server);
        Assert.True((await ReceiveAsync(session, Path.Join(_root, "target"))).Targets.Single().IsCompleted);
        Assert.Equal(content, File.ReadAllBytes(Path.Join(_root, "target", "a.bin")));
        // 用户留着之前输入的验证码也能连接
        await ConnectAsync(server, server.Code == "000000" ? "000001" : "000000");
    }


    [Fact]
    public async Task OpenServer_RemovedDeviceNeedsTheCode()
    {
        using LanTransferServer server = StartServer(null);
        server.RequiresCode = false;
        LanTransferSession removed = await ConnectFromAsync(server);
        LanTransferSession kept = await ConnectFromAsync(server, "127.0.0.2");
        string oldCode = server.Code;
        server.Disconnect(server.Peers.Single(x => x.Address == "127.0.0.1"));

        Assert.Equal(LanTransferErrorKind.Removed, (await Assert.ThrowsAsync<LanTransferException>(() => removed.GetItemsAsync(default))).Kind);
        Assert.Equal(LanTransferErrorKind.CodeRequired, await GetConnectErrorAsync(server));
        Assert.Equal(LanTransferErrorKind.InvalidCode, await GetConnectErrorAsync(server, code: oldCode));
        // 其他设备不受影响，新的设备也不用输入
        Assert.Empty(await kept.GetItemsAsync(default));
        await ConnectFromAsync(server, "127.0.0.3");

        // 输入过一次之后恢复原样
        await ConnectFromAsync(server, code: server.Code);
        await ConnectFromAsync(server);
    }


    [Fact]
    public async Task RequiringTheCodeWhileSharing_InvalidatesTheOneGivenOut()
    {
        using LanTransferServer server = StartServer(null);
        server.RequiresCode = false;
        string oldCode = server.Code;
        LanTransferSession kept = await ConnectFromAsync(server);
        server.RequiresCode = true;
        server.RenewCode();
        Assert.Equal(LanTransferErrorKind.CodeRequired, await GetConnectErrorAsync(server));
        Assert.Equal(LanTransferErrorKind.InvalidCode, await GetConnectErrorAsync(server, code: oldCode));
        await ConnectFromAsync(server, code: server.Code);
        Assert.Empty(await kept.GetItemsAsync(default));
    }


    [Fact]
    public async Task OpenServer_IsNotLockedByWrongCodes()
    {
        using LanTransferServer server = StartServer(null);
        string wrong = server.Code == "000000" ? "000001" : "000000";
        for (int i = 0; i < LanTransferProtocol.MaxFailedAttempts; i++)
        {
            await GetConnectErrorAsync(server, $"127.0.1.{(i / 4) + 1}", wrong);
        }
        Assert.True(server.IsLocked);
        Assert.Equal(LanTransferErrorKind.Locked, await GetConnectErrorAsync(server, code: server.Code));
        server.RequiresCode = false;
        await ConnectFromAsync(server);
    }


    [Fact]
    public async Task ReconnectedDevice_IsListedOnce()
    {
        string source = Path.GetDirectoryName(WriteFile("source/a.bin", RandomNumberGenerator.GetBytes(1000)))!;
        using LanTransferServer server = StartServer(null, CreateFolderItem(source));
        server.RequiresCode = false;
        LanTransferSession first = await ConnectFromAsync(server);
        LanTransferPeerStatus firstPeer = server.Peers.Single();
        await ConnectFromAsync(server, "127.0.0.2");
        Assert.Equal(["127.0.0.1", "127.0.0.2"], server.Peers.Select(x => x.Address));

        LanTransferSession second = await ConnectFromAsync(server);
        await WaitUntilAsync(() => !firstPeer.IsConnected);
        Assert.Equal(["127.0.0.2", "127.0.0.1"], server.Peers.Select(x => x.Address));
        Assert.DoesNotContain(firstPeer, server.Peers);
        // 旧的会话仍在使用时照常列出
        using (LanTransferConnection connection = await first.OpenAsync(default))
        {
            await WaitUntilAsync(() => server.Peers.Contains(firstPeer));
        }
        await WaitUntilAsync(() => !server.Peers.Contains(firstPeer));

        // 收完的留着给用户看结果
        await ReceiveAsync(second, Path.Join(_root, "target"));
        await ConnectFromAsync(server);
        Assert.Equal(["127.0.0.2", "127.0.0.1", "127.0.0.1"], server.Peers.Select(x => x.Address));
    }


    #endregion


}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Starward.Core.HoYoPlay;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 更新、修复中途停下后，游戏目录里是否留下没有完成的标记。走真正的任务流程，只有网络请求是假的。
/// </summary>
public sealed class GameInstallMarkerTests : IDisposable
{

    private const string OldVersion = "1.0.0", NewVersion = "2.0.0";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = Path.GetFullPath(Path.Join(Path.GetTempPath(), $"game_install_marker_{Guid.NewGuid():N}"));

    private readonly FakeServer _server = new();

    private readonly GameInstallService _service;


    public GameInstallMarkerTests()
    {
        Directory.CreateDirectory(_root);
        WriteConfig(OldVersion);
        var services = new ServiceCollection();
        services.AddSingleton(new GamePackageService(NullLogger<GamePackageService>.Instance, null!, null!));
        _service = new GameInstallService(NullLogger<GameInstallService>.Instance, services.BuildServiceProvider(), new GameInstallHelper(NullLogger<GameInstallHelper>.Instance, _server));
    }


    public void Dispose() => Directory.Delete(_root, true);


    private string MarkerPath => Path.Join(_root, GameInstallMarker.FileName);


    private void WriteConfig(string version) => File.WriteAllText(Path.Join(_root, "config.ini"), $"[General]\r\ngame_version={version}\r\n");


    /// <summary>
    /// 只下载整个文件的任务，每个文件对应假服务器上的一个地址。
    /// </summary>
    private GameInstallFile CreateFile(string name, byte[] newContent, byte[]? localContent)
    {
        string path = Path.Join(_root, name);
        if (localContent is not null)
        {
            File.WriteAllBytes(path, localContent);
        }
        _server.Files[$"/{name}"] = newContent;
        return new GameInstallFile
        {
            DownloadMode = GameInstallDownloadMode.SingleFile,
            FullPath = path,
            File = name,
            Url = $"https://localhost/{name}",
            MD5 = Convert.ToHexStringLower(MD5.HashData(newContent)),
            Size = newContent.Length,
        };
    }


    private GameInstallContext CreateTask(GameInstallOperation operation, GameInstallDownloadMode mode, params IEnumerable<GameInstallFile> files)
    {
        return new GameInstallContext
        {
            GameId = GameId.FromGameBiz("hyg_cn")!,
            InstallPath = _root,
            Operation = operation,
            DownloadMode = mode,
            LocalGameVersion = OldVersion,
            LatestGameVersion = NewVersion,
            TaskFiles = files.ToList(),
        };
    }


    private async Task RunAsync(GameInstallContext task)
    {
        await _service.PrepareGameInstallTaskAsync(task, task.CancellationToken).WaitAsync(Timeout);
        Assert.True(task.State is GameInstallState.Finish, $"{task.State}: {task.ErrorMessage}");
    }


    /// <summary>
    /// 运行到要下载某个文件时停止任务。
    /// </summary>
    private async Task RunAndStopAsync(GameInstallContext task, string stopAt)
    {
        _server.StallAt = $"/{stopAt}";
        Task running = _service.PrepareGameInstallTaskAsync(task, task.CancellationToken);
        await _server.Stalled.Task.WaitAsync(Timeout);
        // 其余文件可能还在替换
        await Task.Delay(300);
        task.Cancel(GameInstallState.Stop);
        await running.WaitAsync(Timeout);
        Assert.Equal(GameInstallState.Stop, task.State);
        _server.StallAt = null;
    }


    [Fact]
    public async Task StoppedAfterReplacingFiles_IsIncompleteUntilRepaired()
    {
        byte[] a = RandomNumberGenerator.GetBytes(5000), b = RandomNumberGenerator.GetBytes(6000);
        GameInstallFile[] files = [CreateFile("a.pak", a, [1]), CreateFile("b.pak", b, [2])];
        await RunAndStopAsync(CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, files), "b.pak");
        Assert.Equal(a, File.ReadAllBytes(files[0].FullPath));
        Assert.Equal([2], File.ReadAllBytes(files[1].FullPath));
        Assert.True(GameInstallMarker.IsIncomplete(_root));

        // 停止后任务已经不在了，这里是另一个新任务
        files = [CreateFile("a.pak", a, null), CreateFile("b.pak", b, null)];
        await RunAsync(CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, files));
        Assert.Equal(b, File.ReadAllBytes(files[1].FullPath));
        Assert.False(File.Exists(MarkerPath));
        Assert.False(GameInstallMarker.IsIncomplete(_root));
    }


    [Fact]
    public async Task StoppedBeforeReplacingFiles_LeavesNoMarker()
    {
        GameInstallFile file = CreateFile("a.pak", RandomNumberGenerator.GetBytes(5000), [1]);
        await RunAndStopAsync(CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, file), "a.pak");
        Assert.Equal([1], File.ReadAllBytes(file.FullPath));
        Assert.False(File.Exists(MarkerPath));
    }


    [Fact]
    public async Task IntactGame_NeverCreatesMarkerAndClearsTheOldOne()
    {
        byte[] content = RandomNumberGenerator.GetBytes(5000);
        GameInstallMarker.Set(_root);
        // 文件本来就完整，修复只是检查了一遍，之前没有完成的也就算完成了
        await RunAsync(CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, CreateFile("a.pak", content, content)));
        Assert.False(File.Exists(MarkerPath));
        Assert.Equal(0, _server.RequestCount);
    }


    [Fact]
    public async Task UpdateInChunkMode_MarksWhileRunningAndClearsWhenFinished()
    {
        byte[] a = RandomNumberGenerator.GetBytes(5000), b = RandomNumberGenerator.GetBytes(6000);
        GameInstallFile[] files = [CreateChunkFile("a.pak", a), CreateChunkFile("b.pak", b)];
        GameInstallContext task = CreateTask(GameInstallOperation.Update, GameInstallDownloadMode.Chunk, files);
        await RunAndStopAsync(task, "b.pak");
        Assert.Equal(a, File.ReadAllBytes(files[0].FullPath));
        Assert.True(GameInstallMarker.IsIncomplete(_root));

        task = CreateTask(GameInstallOperation.Update, GameInstallDownloadMode.Chunk, CreateChunkFile("a.pak", a), CreateChunkFile("b.pak", b));
        await RunAsync(task);
        Assert.Equal(b, File.ReadAllBytes(files[1].FullPath));
        Assert.Contains($"game_version={NewVersion}", File.ReadAllText(Path.Join(_root, "config.ini")));
        Assert.False(File.Exists(MarkerPath));
    }


    /// <summary>
    /// 整个文件只有一块，和官方一样用 zstd 压缩。
    /// </summary>
    private GameInstallFile CreateChunkFile(string name, byte[] content)
    {
        using var stream = new MemoryStream();
        using (var zstd = new ZstdSharp.CompressionStream(stream, leaveOpen: true))
        {
            zstd.Write(content);
        }
        byte[] compressed = stream.ToArray();
        GameInstallFile file = CreateFile(name, compressed, File.Exists(Path.Join(_root, name)) ? null : [1]);
        return new GameInstallFile
        {
            DownloadMode = GameInstallDownloadMode.Chunk,
            FullPath = file.FullPath,
            File = name,
            Size = content.Length,
            MD5 = Convert.ToHexStringLower(MD5.HashData(content)),
            Chunks =
            [
                new GameInstallFileChunk
                {
                    Id = name,
                    Url = file.Url,
                    Offset = 0,
                    CompressedSize = compressed.Length,
                    CompressedMD5 = file.MD5,
                    UncompressedSize = content.Length,
                    UncompressedMD5 = Convert.ToHexStringLower(MD5.HashData(content)),
                },
            ],
        };
    }


    [Fact]
    public async Task PatchedFile_MarksOnlyWhenReplaced()
    {
        byte[] content = RandomNumberGenerator.GetBytes(4000);
        Directory.CreateDirectory(Path.Join(_root, "ldiff"));
        File.WriteAllBytes(Path.Join(_root, "ldiff", "patch"), content);
        var helper = new GameInstallHelper(NullLogger<GameInstallHelper>.Instance, _server);
        GameInstallFile file = CreateFile("a.pak", content, [1]);
        file.Patch = new GameInstallFilePatch
        {
            Id = "patch",
            Url = "",
            PatchFileSize = content.Length,
            PatchFileMD5 = "",
            PatchOffset = 0,
            PatchLength = content.Length,
            OriginalFileName = "",
            OriginalFileSize = 0,
            OriginalFileMD5 = "",
            OriginalFileFullPath = "",
        };
        GameInstallContext task = CreateTask(GameInstallOperation.Update, GameInstallDownloadMode.Patch, file);

        // 合并结果对不上时保留原文件，不算改动过
        string md5 = file.MD5;
        file.MD5 = new string('0', 32);
        Assert.False(await helper.PatchDiffFileAsync(task, file));
        Assert.False(File.Exists(MarkerPath));

        file.MD5 = md5;
        Assert.True(await helper.PatchDiffFileAsync(task, file));
        Assert.Equal(content, File.ReadAllBytes(file.FullPath));
        Assert.True(GameInstallMarker.IsIncomplete(_root));
    }


    [Fact]
    public async Task MarkerCannotBeWritten_FileIsNotReplaced()
    {
        // 同名的文件夹占着位置，写不进去
        Directory.CreateDirectory(MarkerPath);
        var helper = new GameInstallHelper(NullLogger<GameInstallHelper>.Instance, _server);
        GameInstallFile file = CreateFile("a.pak", RandomNumberGenerator.GetBytes(4000), [1]);
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => helper.DownloadToFileAsync(CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, file), file));
        Assert.Equal([1], File.ReadAllBytes(file.FullPath));
    }


    [Fact]
    public async Task ContinuedTask_WritesTheMarkerAgain()
    {
        byte[] a = RandomNumberGenerator.GetBytes(5000), b = RandomNumberGenerator.GetBytes(6000), c = RandomNumberGenerator.GetBytes(7000);
        GameInstallContext task = CreateTask(GameInstallOperation.Repair, GameInstallDownloadMode.SingleFile, CreateFile("a.pak", a, [1]), CreateFile("b.pak", b, [2]), CreateFile("c.pak", c, [3]));
        await RunAndStopAsync(task, "c.pak");
        Assert.True(GameInstallMarker.IsIncomplete(_root));
        // 停下期间从局域网接收了完整的游戏，再继续原来的任务
        GameInstallMarker.Clear(_root);
        File.WriteAllBytes(Path.Join(_root, "a.pak"), [9]);
        task.TaskFiles!.ForEach(x => x.IsFinished = false);
        _server.Reset();
        await RunAndStopAsync(task, "c.pak");
        Assert.True(GameInstallMarker.IsIncomplete(_root));
    }


    [Fact]
    public void FinishedByAnotherLauncher_MarkerIsIgnored()
    {
        Assert.False(GameInstallMarker.IsIncomplete(null));
        Assert.False(GameInstallMarker.IsIncomplete(Path.Join(_root, "missing")));
        GameInstallMarker.Set(_root);
        Assert.True(GameInstallMarker.IsIncomplete(_root));
        WriteConfig(NewVersion);
        Assert.False(GameInstallMarker.IsIncomplete(_root));
        // 之后又更新到一半
        GameInstallMarker.Set(_root);
        Assert.True(GameInstallMarker.IsIncomplete(_root));
        GameInstallMarker.Clear(_root);
        Assert.False(GameInstallMarker.IsIncomplete(_root));
    }


    [Fact]
    public void FirstInstall_IsIncompleteWithoutVersion()
    {
        File.Delete(Path.Join(_root, "config.ini"));
        GameInstallMarker.Set(_root);
        Assert.True(GameInstallMarker.IsIncomplete(_root));
        WriteConfig(NewVersion);
        Assert.False(GameInstallMarker.IsIncomplete(_root));
    }


    [Fact]
    public async Task QueryingState_DoesNotBlockClearing()
    {
        GameInstallMarker.Set(_root);
        using var stop = new CancellationTokenSource();
        Task[] readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                GameInstallMarker.IsIncomplete(_root);
            }
        })).ToArray();
        // 界面在另一个进程里定时查询，删不掉的话游戏会一直不能发送
        for (int i = 0; i < 200; i++)
        {
            GameInstallMarker.Set(_root);
            GameInstallMarker.Clear(_root);
            Assert.True(SpinWait.SpinUntil(() => !File.Exists(MarkerPath), 1000));
        }
        stop.Cancel();
        await Task.WhenAll(readers);
    }



    /// <summary>
    /// 不联网的下载服务器，可以在某个文件上停住。
    /// </summary>
    private sealed class FakeServer : HttpMessageHandler, IHttpClientFactory
    {

        private int _requestCount;

        public Dictionary<string, byte[]> Files { get; } = [];

        public string? StallAt { get; set; }

        public TaskCompletionSource Stalled { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int RequestCount => Volatile.Read(ref _requestCount);

        public void Reset() => Stalled = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requestCount);
            string path = request.RequestUri!.AbsolutePath;
            if (path == StallAt)
            {
                Stalled.TrySetResult();
                await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Files[path]) };
        }

    }

}

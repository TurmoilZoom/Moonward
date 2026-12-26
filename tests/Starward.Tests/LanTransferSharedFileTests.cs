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

/// <summary>局域网传输：同一游戏的几个区服通过硬链接共用文件时只传一份，以及据此计算占用空间。</summary>
public sealed class LanTransferSharedFileTests : IDisposable
{

    private static readonly DateTime Time = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Path.Join(Path.GetTempPath(), $"moonward-shared-{Guid.NewGuid():N}");


    public LanTransferSharedFileTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);


    private string GetPath(params string[] names) => Path.Join([_root, .. names]);


    private static byte[] Random(int length) => RandomNumberGenerator.GetBytes(length);


    private static string WriteFile(string folder, string relativePath, byte[] content, DateTime? modified = null)
    {
        string path = Path.GetFullPath(Path.Join(folder, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        File.SetLastWriteTimeUtc(path, modified ?? Time);
        return path;
    }


    private static void Link(string source, string folder, string relativePath)
    {
        string path = Path.GetFullPath(Path.Join(folder, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Delete(path);
        File.CreateHardLink(path, source);
    }


    private static string GetId(string path)
    {
        Assert.True(LanTransferHardLink.TryGetFileInfo(path, out string? id, out _, out _));
        return id;
    }


    private static void AssertSameContent(string source, string target)
    {
        string[] Files(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(folder, x)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(Files(source), Files(target));
        foreach (string file in Files(source))
        {
            Assert.Equal(File.ReadAllBytes(Path.Join(source, file)), File.ReadAllBytes(Path.Join(target, file)));
            Assert.Equal(File.GetLastWriteTimeUtc(Path.Join(source, file)), File.GetLastWriteTimeUtc(Path.Join(target, file)));
        }
    }


    /// <summary>
    /// 发送端的两个区服：共用 20 个资源文件，各自有不同的程序和版本记录。
    /// </summary>
    /// <returns>共用的字节数，和两个区服各自独有的字节数。</returns>
    private (int Shared, int Own) CreateServers(bool link = true)
    {
        int shared = 0;
        for (int i = 0; i < 20; i++)
        {
            byte[] content = Random(50_000 + i * 1_000);
            shared += content.Length;
            string path = WriteFile(GetPath("source", "cn"), $"Game_Data/StreamingAssets/{i}.blk", content);
            if (link)
            {
                Link(path, GetPath("source", "global"), $"Game_Data/StreamingAssets/{i}.blk");
            }
            else
            {
                WriteFile(GetPath("source", "global"), $"Game_Data/StreamingAssets/{i}.blk", content, Time.AddMinutes(1));
            }
        }
        foreach (string name in new[] { "cn", "global" })
        {
            WriteFile(GetPath("source", name), "Game.exe", Random(30_000));
            WriteFile(GetPath("source", name), "config.ini", System.Text.Encoding.UTF8.GetBytes($"[General]\r\ngame_version=2.0.0\r\ncps={name}\r\n".PadRight(100)));
        }
        return (shared, 30_100);
    }


    private LanTransferServer StartServer(params string[] names)
    {
        LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Files, null);
        server.Items = names.Select(x => new LanTransferShareItem(LanTransferItemKind.Game, x, GetPath("source", x)) { GameBiz = $"nap_{x}", GameVersion = "2.0.0" }).ToList();
        return server;
    }


    private static Task<LanTransferSession> ConnectAsync(LanTransferServer server)
    {
        return LanTransferSession.ConnectAsync(new LanTransferRoute(new IPEndPoint(IPAddress.Loopback, server.Port), null, false), server.Code, CancellationToken.None);
    }


    private static LanTransferReceiver CreateReceiver(LanTransferSession session)
    {
        return new LanTransferReceiver(NullLogger.Instance, session, 4, [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50)]);
    }


    private async Task<LanTransferTarget[]> CreateTargetsAsync(LanTransferSession session, bool canLink = true, params string[] linkFolders)
    {
        List<LanTransferItemInfo> items = await session.GetItemsAsync(CancellationToken.None);
        return items.Select(x => new LanTransferTarget(x, GetPath("target", x.Name)) { CanLink = canLink, LinkFolders = linkFolders }).ToArray();
    }


    private static async Task<LanTransferReceiver> ReceiveAsync(LanTransferSession session, params LanTransferTarget[] targets)
    {
        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        await receiver.ReceiveAsync(plan);
        Assert.All(targets, x => Assert.True(x.IsCompleted));
        Assert.Equal(receiver.Progress.TotalBytes, receiver.Progress.FinishedBytes);
        Assert.Equal(receiver.Progress.TotalFiles, receiver.Progress.FinishedFiles);
        return receiver;
    }



    #region 只传一份


    [Fact]
    public async Task SharedFiles_AreSentOnceAndStayShared()
    {
        (int shared, int own) = CreateServers();
        using LanTransferServer server = StartServer("cn", "global");
        LanTransferTarget[] targets = await CreateTargetsAsync(await ConnectAsync(server));
        LanTransferReceiver receiver = await ReceiveAsync(await ConnectAsync(server), targets);

        Assert.Equal(shared + own * 2, receiver.Progress.NetworkBytes);
        Assert.Equal(shared + own * 2, receiver.Progress.TotalBytes);
        Assert.Empty(targets[0].LinkedFiles);
        Assert.Equal(20, targets[1].LinkedFiles.Count());
        AssertSameContent(GetPath("source", "cn"), GetPath("target", "cn"));
        AssertSameContent(GetPath("source", "global"), GetPath("target", "global"));
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(GetId(GetPath("target", "cn", "Game_Data/StreamingAssets", $"{i}.blk")), GetId(GetPath("target", "global", "Game_Data/StreamingAssets", $"{i}.blk")));
        }
        Assert.NotEqual(GetId(GetPath("target", "cn", "Game.exe")), GetId(GetPath("target", "global", "Game.exe")));
        LanTransferPeerStatus peer = server.Peers.Single(x => x.IsCompleted);
        Assert.Equal(shared + own * 2, peer.TotalBytes);
        Assert.Equal(peer.TotalBytes, peer.SentBytes);

        // 再收一次没有变化
        receiver = await ReceiveAsync(await ConnectAsync(server), await CreateTargetsAsync(await ConnectAsync(server)));
        Assert.Equal(0, receiver.Progress.TotalFiles);
    }


    [Fact]
    public async Task Update_KeepsFilesSharedWithoutTouchingOtherCopies()
    {
        CreateServers();
        // 接收端的两个区服原来也共用旧文件，还有一份在别处
        byte[] old = Random(40_000);
        string first = WriteFile(GetPath("target", "cn"), "Game_Data/StreamingAssets/0.blk", old);
        Link(first, GetPath("target", "global"), "Game_Data/StreamingAssets/0.blk");
        Link(first, GetPath("backup"), "0.blk");
        using LanTransferServer server = StartServer("cn", "global");
        LanTransferSession session = await ConnectAsync(server);
        await ReceiveAsync(session, await CreateTargetsAsync(session));

        AssertSameContent(GetPath("source", "global"), GetPath("target", "global"));
        Assert.Equal(GetId(first), GetId(GetPath("target", "global", "Game_Data/StreamingAssets/0.blk")));
        Assert.Equal(old, File.ReadAllBytes(GetPath("backup", "0.blk")));
    }


    [Fact]
    public async Task UnchangedFile_IsUsedForTheOtherServer()
    {
        (_, int own) = CreateServers();
        using LanTransferServer server = StartServer("cn", "global");
        LanTransferSession session = await ConnectAsync(server);
        // 排在后面的区服已经收完，前面的还没有
        await ReceiveAsync(session, (await CreateTargetsAsync(session))[1]);
        LanTransferTarget[] targets = await CreateTargetsAsync(session);
        LanTransferReceiver receiver = await ReceiveAsync(session, targets);

        Assert.Equal(own, receiver.Progress.NetworkBytes);
        Assert.Equal(20, targets[0].LinkedFiles.Count());
        AssertSameContent(GetPath("source", "cn"), GetPath("target", "cn"));
    }


    [Fact]
    public async Task NotAllowedToLink_SendsBothCopies()
    {
        (int shared, int own) = CreateServers();
        using LanTransferServer server = StartServer("cn", "global");
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = await ReceiveAsync(session, await CreateTargetsAsync(session, false));

        Assert.Equal((shared + own) * 2, receiver.Progress.NetworkBytes);
        Assert.NotEqual(GetId(GetPath("target", "cn", "Game_Data/StreamingAssets/0.blk")), GetId(GetPath("target", "global", "Game_Data/StreamingAssets/0.blk")));
    }


    [Fact]
    public async Task FilesSharedInsideOneGame_AreSentOnce()
    {
        string path = WriteFile(GetPath("source", "cn"), "Game_Data/a.blk", Random(20_000));
        Link(path, GetPath("source", "cn"), "Game_Data/b.blk");
        using LanTransferServer server = StartServer("cn");
        LanTransferSession session = await ConnectAsync(server);
        LanTransferReceiver receiver = await ReceiveAsync(session, await CreateTargetsAsync(session));

        Assert.Equal(20_000, receiver.Progress.NetworkBytes);
        AssertSameContent(GetPath("source", "cn"), GetPath("target", "cn"));
    }


    [Fact]
    public async Task Folder_IsCopiedWithoutLinks()
    {
        string path = WriteFile(GetPath("source", "folder"), "a.bin", Random(20_000));
        Link(path, GetPath("source", "folder"), "b.bin");
        using LanTransferServer server = LanTransferServer.Start(NullLogger.Instance, "1.0.0", LanTransferChannel.Files, null);
        server.Items = [new LanTransferShareItem(LanTransferItemKind.Folder, "folder", GetPath("source", "folder"))];
        LanTransferSession session = await ConnectAsync(server);
        await ReceiveAsync(session, await CreateTargetsAsync(session));

        Assert.NotEqual(GetId(GetPath("target", "folder", "a.bin")), GetId(GetPath("target", "folder", "b.bin")));
    }


    #endregion



    #region 本机其他区服


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstalledServer_IsUsedWhenOnlyTheOtherIsReceived(bool linkedOnSender)
    {
        (_, int own) = CreateServers(linkedOnSender);
        // 本机的国服是另外下载的，内容相同、修改时间不同；其中一个文件大小相同但内容不同
        string installed = GetPath("installed");
        for (int i = 0; i < 20; i++)
        {
            byte[] content = File.ReadAllBytes(GetPath("source", "global", "Game_Data/StreamingAssets", $"{i}.blk"));
            content[^1] ^= (byte)(i == 0 ? 1 : 0);
            WriteFile(installed, $"Game_Data/StreamingAssets/{i}.blk", content, Time.AddDays(-3));
        }
        byte[] different = File.ReadAllBytes(Path.Join(installed, "Game_Data/StreamingAssets/0.blk"));
        using LanTransferServer server = StartServer("global");
        LanTransferSession session = await ConnectAsync(server);
        LanTransferTarget[] targets = await CreateTargetsAsync(session, true, installed);
        LanTransferReceiver receiver = await ReceiveAsync(session, targets);

        Assert.Equal(own + 50_000, receiver.Progress.NetworkBytes);
        Assert.Equal(19, targets[0].LinkedFiles.Count());
        AssertSameContent(GetPath("source", "global"), GetPath("target", "global"));
        Assert.Equal(GetId(Path.Join(installed, "Game_Data/StreamingAssets/1.blk")), GetId(GetPath("target", "global", "Game_Data/StreamingAssets/1.blk")));
        Assert.Equal(different, File.ReadAllBytes(Path.Join(installed, "Game_Data/StreamingAssets/0.blk")));

        receiver = await ReceiveAsync(session, await CreateTargetsAsync(session, true, installed));
        Assert.Equal(0, receiver.Progress.TotalFiles);
    }


    [Fact]
    public async Task ChangedSource_IsReceivedFromNetworkInstead()
    {
        (int shared, int own) = CreateServers();
        string installed = GetPath("installed");
        for (int i = 0; i < 20; i++)
        {
            WriteFile(installed, $"Game_Data/StreamingAssets/{i}.blk", File.ReadAllBytes(GetPath("source", "global", "Game_Data/StreamingAssets", $"{i}.blk")));
        }
        using LanTransferServer server = StartServer("global");
        LanTransferSession session = await ConnectAsync(server);
        LanTransferTarget[] targets = await CreateTargetsAsync(session, true, installed);
        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        Assert.Equal(20, plan.Files.Count(x => x.LinkSource is not null));

        // 比对之后本机的区服被卸载了一部分，另有一个文件被更新
        File.Delete(Path.Join(installed, "Game_Data/StreamingAssets/0.blk"));
        byte[] updated = Random(51_000);
        WriteFile(installed, "Game_Data/StreamingAssets/1.blk", updated, Time.AddDays(1));
        await receiver.ReceiveAsync(plan);

        Assert.True(targets[0].IsCompleted);
        Assert.Equal(18, targets[0].LinkedFiles.Count());
        Assert.Equal(own + 50_000 + 51_000, receiver.Progress.NetworkBytes);
        Assert.Equal(receiver.Progress.TotalBytes, receiver.Progress.FinishedBytes);
        AssertSameContent(GetPath("source", "global"), GetPath("target", "global"));
        Assert.Equal(updated, File.ReadAllBytes(Path.Join(installed, "Game_Data/StreamingAssets/1.blk")));
    }


    [Fact]
    public async Task FirstServerInterruptedByUpdate_OtherServerIsStillComplete()
    {
        (int shared, int own) = CreateServers();
        using LanTransferServer server = StartServer("cn", "global");
        LanTransferSession session = await ConnectAsync(server);
        LanTransferTarget[] targets = await CreateTargetsAsync(session);
        using LanTransferReceiver receiver = CreateReceiver(session);
        LanTransferPlan plan = await receiver.PrepareAsync(targets);
        server.Items[0].SetBusy(true);
        await receiver.ReceiveAsync(plan);

        Assert.True(targets[0].IsBusy);
        Assert.True(targets[1].IsCompleted);
        Assert.Empty(targets[1].LinkedFiles);
        Assert.Equal(shared + own, receiver.Progress.NetworkBytes);
        AssertSameContent(GetPath("source", "global"), GetPath("target", "global"));
    }


    [Theory]
    [InlineData("YuanShen_Data/StreamingAssets/a.blk", new[] { "YuanShen_Data/StreamingAssets/a.blk", "GenshinImpact_Data/StreamingAssets/a.blk" })]
    [InlineData("GenshinImpact_Data/a", new[] { "YuanShen_Data/a", "GenshinImpact_Data/a" })]
    [InlineData("ZenlessZoneZero_Data/a", new[] { "ZenlessZoneZero_Data/a" })]
    [InlineData("pkg_version", new[] { "pkg_version" })]
    [InlineData("YuanShen_Data/Persistent/AssetBundles/a.blk", new string[0])]
    [InlineData("YuanShen_Data/webCaches/a", new string[0])]
    [InlineData("../a", new string[0])]
    public void PathInOtherServer_FollowsTheDataFolderName(string relativePath, string[] expected)
    {
        Assert.Equal(expected, LanTransferHardLink.GetPathsInOtherServer(@"D:\Games\other", relativePath).Select(x => Path.GetRelativePath(@"D:\Games\other", x).Replace('\\', '/')));
    }


    #endregion



    #region 占用空间


    private LanTransferPlanFile CreateFile(string folder, string name, int newSize, int? oldSize, string? linkSource = null)
    {
        string path = Path.GetFullPath(Path.Join(folder, name));
        if (oldSize is not null && !File.Exists(path))
        {
            WriteFile(folder, name, new byte[oldSize.Value]);
        }
        var target = new LanTransferTarget(new LanTransferItemInfo { Kind = LanTransferItemKind.Game }, folder);
        return new LanTransferPlanFile(target, new LanTransferFile { Path = name, Size = newSize, ModifiedTime = Time.Ticks }, path) { ExistingSize = oldSize, LinkSource = linkSource };
    }


    private long GetRequired(int parallelism, params LanTransferPlanFile[][] batches)
    {
        return LanTransferSpace.GetRequiredBytes(batches, parallelism, true).Single().Value;
    }


    [Fact]
    public void Space_OldFileUsedByAnotherServerIsNotReleased()
    {
        string cn = GetPath("cn"), global = GetPath("global");
        LanTransferPlanFile first = CreateFile(cn, "a", 1000, 900), second = CreateFile(cn, "b", 800, 700);
        // 独立的旧文件：收完一个释放一个，收第一个时占得最多
        Assert.Equal(1000, GetRequired(1, [first, second]));

        // 和另一个区服共用：换掉也不会释放
        Link(first.FullPath, global, "a");
        Link(second.FullPath, global, "b");
        Assert.Equal(1800, GetRequired(1, [first, second]));

        // 两个区服一起更新，对方也共用：只需要一份的空间，换掉第二处时才释放
        LanTransferPlanFile[] others = [CreateFile(global, "a", 1000, 900, first.FullPath), CreateFile(global, "b", 800, 700, second.FullPath), CreateFile(global, "c", 2500, null)];
        Assert.Equal(1800 - 900 - 700 + 2500, GetRequired(1, [first, second], [others[2], others[1], others[0]]));
        Assert.Equal(1800, GetRequired(1, [first, second], others[..2]));

        // 对方没有共用：第二份也要占空间，换掉第二处时才开始释放
        others = [CreateFile(global, "a", 1000, 900), CreateFile(global, "b", 800, 700)];
        Assert.Equal(1800 + 1000, GetRequired(1, [first, second], others));
    }


    [Fact]
    public void Space_CountsFilesReceivedAtTheSameTime()
    {
        string folder = GetPath("cn");
        LanTransferPlanFile[] files = Enumerable.Range(0, 5).Select(i => CreateFile(folder, $"{i}", 1000, 1000)).ToArray();
        Assert.Equal(1000, GetRequired(1, files));
        Assert.Equal(3000, GetRequired(3, files));
        Assert.Equal(5000, GetRequired(8, files));
        // 不看旧文件时按全部都要占空间计算
        Assert.Equal(5000, LanTransferSpace.GetRequiredBytes([files], 1, false).Single().Value);
    }


    [Fact]
    public void Space_ExcludesTheReceivedPart()
    {
        LanTransferPlanFile file = CreateFile(GetPath("cn"), "a", 1000, null);
        File.WriteAllBytes(LanTransferPath.GetPartialPath(Directory.CreateDirectory(GetPath("cn")).FullName + "\\a", 1000, Time.Ticks), new byte[400]);
        Assert.Equal(600, GetRequired(1, [file]));
        Assert.Equal(600, LanTransferSpace.GetRemainingBytes(file));
    }


    [Fact]
    public void Space_ReportsHowMuchIsMissing()
    {
        LanTransferPlanFile file = CreateFile(GetPath("cn"), "a", 1000, 500);
        LanTransferSpace.Check([[file]], 4);
        file.Size = long.MaxValue / 2;
        LanTransferException ex = Assert.Throws<LanTransferException>(() => LanTransferSpace.Check([[file]], 4));
        Assert.Equal(LanTransferErrorKind.DiskFull, ex.Kind);
        Assert.Equal(file.Size, ex.RequiredBytes);
        Assert.True(ex.AvailableBytes > 0);
    }


    #endregion



    #region 文件列表


    [Fact]
    public void Scanner_SkipsLogsAndPersonalFiles()
    {
        string folder = GetPath("game");
        string[] kept = ["APMCrashReporter/crashreport.exe", "BeyondAssets/BeyondAssistEditor/Astrolabe/crashreport.exe", "Game_Data/Persistent/Blocks/a.blk", "Game_Data/Persistent/data_revision",
                         "Game_Data/Plugins/Astrolabe.dll", "Game_Data/StreamingAssets/LoginBangumi/a.usm", "LauncherPlugins/app.exe", "NLog.LICENSE.txt", "UnityCrashHandler64.exe"];
        string[] skipped = ["Crash.zip", "LauncherPlugins/log/hyp_questr.log", "Game_Data/Persistent/DownloadError.log", "Game_Data/Persistent/DownloadError.log.bak", "Game_Data/output_log.LOG", "crash_2026.dmp",
                            "Game_Data/Persistent/LogDir/NAP_1.log", "Game_Data/Persistent/astrolabe/GameLogPlugin.db", "Game_Data/Persistent/Sophon/sophon/Preferences",
                            "Game_Data/Persistent/PhData/100000001/1.cache", "Game_Data/Persistent/PhotoTempAlbum/1.png"];
        foreach (string path in kept.Concat(skipped))
        {
            WriteFile(folder, path, [1]);
        }
        Assert.Equal(kept, LanTransferScanner.Scan(LanTransferItemKind.Game, folder).Files.Select(x => x.Path).Order(StringComparer.Ordinal));
        // 用户自己选的文件夹原样发送
        Assert.Equal(kept.Length + skipped.Length, LanTransferScanner.Scan(LanTransferItemKind.Folder, folder).Files.Count);
    }


    [Fact]
    public void Scanner_GivesTheSameIdToLinkedFiles()
    {
        string first = GetPath("一", new string('长', 100), new string('名', 100));
        for (int i = 0; i < 600; i++)
        {
            WriteFile(first, $"文件 {i}.blk", [1]);
        }
        Link(Path.Join(first, "文件 7.blk"), GetPath("二"), "a.blk");
        Dictionary<string, string?> ids = LanTransferScanner.Scan(LanTransferItemKind.Game, GetPath("一")).Files.ToDictionary(x => Path.GetFileName(x.Path), x => x.LinkId);
        Assert.Equal(600, ids.Values.Distinct().Count());
        Assert.DoesNotContain(null, ids.Values);
        Assert.Equal(ids["文件 7.blk"], LanTransferScanner.Scan(LanTransferItemKind.Game, GetPath("二")).Files.Single().LinkId);
        Assert.All(LanTransferScanner.Scan(LanTransferItemKind.Folder, GetPath("二")).Files, x => Assert.Null(x.LinkId));
    }


    #endregion


}

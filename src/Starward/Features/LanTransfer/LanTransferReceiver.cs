using Microsoft.Extensions.Logging;
using Starward.RPC.GameInstall;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 接收端：先对照出需要传输的文件，再用几条连接并行接收。
/// 每个文件先写到临时文件，校验通过后才替换正式文件；中断后再次接收会接着临时文件继续。
/// </summary>
internal sealed class LanTransferReceiver : IDisposable
{

    /// <summary>游戏的版本记录，等其他文件都传完才写，否则传到一半的游戏会被当成完整的。</summary>
    private const string GameConfigFileName = "config.ini";

    /// <summary>FAT / exFAT 的修改时间只精确到 2 秒。</summary>
    private static readonly long ModifiedTimeTolerance = TimeSpan.FromSeconds(2).Ticks;

    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan ReceiveStallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>对方要先扫描文件夹，机械硬盘上文件多时比较慢。</summary>
    private static readonly TimeSpan FileListTimeout = TimeSpan.FromMinutes(5);

    /// <summary>断线后每次重连前的等待时间，都用完就放弃。</summary>
    private static readonly TimeSpan[] DefaultReconnectDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15)];

    /// <summary>对方的文件变化或校验不符时，同一个文件最多重来几次。</summary>
    private const int MaxFileRetries = 2;

    /// <summary>最多为多少个失败的文件写日志：对方中途取消共享一个游戏时，会有几万个文件一起失败。</summary>
    private const int MaxLoggedFailures = 50;


    private readonly ILogger _logger;

    private readonly LanTransferSession _session;

    private readonly int _parallelism;

    private readonly TimeSpan[] _reconnectDelays;

    private readonly List<LanTransferTarget> _targets = [];

    private int _failedFileCount, _failedLinkCount;


    /// <param name="logger">日志。</param>
    /// <param name="session">与发送端的会话。</param>
    /// <param name="parallelism">同时传输的文件数。</param>
    /// <param name="reconnectDelays">断线后每次重连前的等待时间，默认约 45 秒后放弃。</param>
    public LanTransferReceiver(ILogger logger, LanTransferSession session, int parallelism, TimeSpan[]? reconnectDelays = null)
    {
        _logger = logger;
        _session = session;
        _parallelism = Math.Max(1, parallelism);
        _reconnectDelays = reconnectDelays ?? DefaultReconnectDelays;
    }


    public LanTransferProgress Progress { get; } = new();



    #region 对照


    /// <summary>
    /// 取文件列表并与本机对照，得出需要传输的文件。不改动文件内容。
    /// 对方正在改动的内容标记为 <see cref="LanTransferTarget.IsBusy"/>，不影响其他内容。
    /// </summary>
    /// <param name="targets">要接收的内容。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>传输计划。</returns>
    /// <exception cref="LanTransferException">连接失败、内容已不再共享，或对方给出的路径无效。</exception>
    public async Task<LanTransferPlan> PrepareAsync(IReadOnlyList<LanTransferTarget> targets, CancellationToken cancellationToken = default)
    {
        Progress.Start(LanTransferStage.Listing, 0, 0);
        _targets.AddRange(targets);
        foreach (LanTransferTarget target in targets.Where(x => x.Item.Kind is LanTransferItemKind.Game && Directory.Exists(x.Path)))
        {
            try
            {
                target.Marker = LanTransferMarker.Acquire(target.Path);
            }
            // 内容完全一致时不需要写入，真要写入时会再报告
            catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.AccessDenied) { }
        }
        List<LanTransferPlanFile> comparing = [];
        foreach (LanTransferTarget target in targets)
        {
            if (await GetFileListAsync(target, cancellationToken).ConfigureAwait(false) is not LanTransferFileList list)
            {
                continue;
            }
            await Task.Run(() => CompareWithLocal(target, list, comparing, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        if (comparing.Count > 0)
        {
            await CompareContentAsync(comparing, cancellationToken).ConfigureAwait(false);
        }
        FindSharedFiles(targets);
        await CompareWithOtherServersAsync(targets, cancellationToken).ConfigureAwait(false);
        foreach (LanTransferTarget target in targets.Where(x => x.IsBusy))
        {
            // 列表已经过时，一个文件都不接收
            target.Files.Clear();
            target.Folders.Clear();
        }
        return new LanTransferPlan(targets);
    }


    /// <returns>对方的文件列表，对方正在改动时为 <see langword="null"/>。</returns>
    private async Task<LanTransferFileList?> GetFileListAsync(LanTransferTarget target, CancellationToken cancellationToken)
    {
        LanTransferFileList? list = null;
        await RunWithConnectionsAsync([target], 1, async (connection, _) =>
        {
            try
            {
                LanTransferResponse response = await connection.ExchangeAsync(new LanTransferRequest { Operation = LanTransferProtocol.OperationFiles, ItemId = target.Item.Id }, FileListTimeout).ConfigureAwait(false);
                target.Revision = response.Revision;
                list = await connection.ReadFileListAsync(FileListTimeout).ConfigureAwait(false);
            }
            catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.ItemBusy)
            {
                target.IsBusy = true;
            }
        }, cancellationToken).ConfigureAwait(false);
        return list;
    }


    /// <summary>
    /// 处理一个文件。得知对方正在改动这项内容后，跳过它其余的文件。
    /// </summary>
    private async Task SkipIfBusyAsync(LanTransferPlanFile file, Func<Task> action)
    {
        if (!file.Target.IsBusy)
        {
            try
            {
                await action().ConfigureAwait(false);
                return;
            }
            catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.ItemBusy)
            {
                file.Target.IsBusy = true;
            }
        }
        Progress.AddTotalBytes(-file.Size);
    }


    /// <summary>
    /// 按大小和修改时间对照。大小相同、只有修改时间不同的放进 <paramref name="comparing"/>，还要比对内容。
    /// </summary>
    private static void CompareWithLocal(LanTransferTarget target, LanTransferFileList list, List<LanTransferPlanFile> comparing, CancellationToken cancellationToken)
    {
        target.InaccessibleCount = list.InaccessibleCount;
        // Windows 上只有大小写不同的两个路径是同一个文件，两条连接会同时写它
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (LanTransferFile file in list.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fullPath;
            if (target.Item.Kind is LanTransferItemKind.File)
            {
                // 单个文件的保存位置由本机决定，不看对方给的路径
                fullPath = target.Path;
            }
            else if (!LanTransferPath.TryResolve(target.Path, file.Path, out fullPath))
            {
                throw new LanTransferException(LanTransferErrorKind.Failed, $"Invalid path from the other device: {file.Path}");
            }
            if (!paths.Add(fullPath) || file.Size < 0 || file.ModifiedTime < DateTime.MinValue.Ticks || file.ModifiedTime > DateTime.MaxValue.Ticks)
            {
                throw new LanTransferException(LanTransferErrorKind.Failed, $"Invalid file from the other device: {file.Path}");
            }
            if (file.IsFolder)
            {
                target.Folders.Add(fullPath);
                continue;
            }
            var local = new FileInfo(fullPath);
            var planFile = new LanTransferPlanFile(target, file, fullPath) { ExistingSize = local.Exists ? local.Length : null };
            if (planFile.ExistingSize != file.Size)
            {
                target.Files.Add(planFile);
            }
            else if (Math.Abs(local.LastWriteTimeUtc.Ticks - file.ModifiedTime) <= ModifiedTimeTolerance)
            {
                target.AddUnchangedFile(planFile);
            }
            else
            {
                comparing.Add(planFile);
            }
        }
    }


    /// <summary>
    /// 比对内容：两边各自读一遍磁盘算校验值，不占网络。两台电脑分别下载过同一个游戏时，大部分文件都会走到这里。
    /// </summary>
    private async Task CompareContentAsync(List<LanTransferPlanFile> files, CancellationToken cancellationToken)
    {
        Progress.Start(LanTransferStage.Comparing, files.Sum(x => x.Size), files.Count);
        ConcurrentBag<LanTransferPlanFile> different = [];
        await RunWithConnectionsAsync(files, _parallelism, (connection, file) => SkipIfBusyAsync(file, async () =>
        {
            Progress.CurrentFile = file.RelativePath;
            if (await IsSameContentAsync(connection, file, file.FullPath, cancellationToken).ConfigureAwait(false))
            {
                file.Target.AddUnchangedFile(file);
            }
            else
            {
                different.Add(file);
            }
            Progress.AddFinishedBytes(file.Size);
            Progress.AddFinishedFile();
        }), cancellationToken).ConfigureAwait(false);
        foreach (LanTransferPlanFile file in different)
        {
            file.Target.Files.Add(file);
        }
    }


    /// <summary>
    /// 找出对方的几个区服共用的文件：本机已有一份时直接用，否则只传排在最前面的一份。
    /// </summary>
    private static void FindSharedFiles(IReadOnlyList<LanTransferTarget> targets)
    {
        Dictionary<(string Root, string LinkId), LanTransferPlanFile> sources = [];
        List<LanTransferTarget> games = targets.Where(x => x.CanLink && !x.IsBusy).ToList();
        foreach (LanTransferPlanFile file in games.SelectMany(x => x.UnchangedFiles).Concat(games.SelectMany(x => x.Files)))
        {
            if (file.LinkId is null || IsGameConfig(file))
            {
                continue;
            }
            // 硬链接只能在同一个磁盘上
            var key = (Path.GetPathRoot(file.FullPath)!.ToUpperInvariant(), file.LinkId);
            if (!sources.TryGetValue(key, out LanTransferPlanFile? source))
            {
                sources.Add(key, file);
            }
            else if (source.Size == file.Size && source.ModifiedTime == file.ModifiedTime)
            {
                file.LinkSource = source.FullPath;
            }
        }
    }


    /// <summary>
    /// 与本机已安装的其他区服比对，内容相同的不用传输。对方的几个区服没有共用文件，或者这次只接收其中一个时用得上。
    /// </summary>
    private async Task CompareWithOtherServersAsync(IReadOnlyList<LanTransferTarget> targets, CancellationToken cancellationToken)
    {
        List<(LanTransferPlanFile File, List<string> Paths)> comparing = await Task.Run(() => targets.Where(x => x.CanLink && !x.IsBusy && x.LinkFolders.Count > 0)
            .SelectMany(x => x.Files)
            .Where(x => x.LinkSource is null && !IsGameConfig(x))
            .Select(x => (x, x.Target.LinkFolders.SelectMany(folder => LanTransferHardLink.GetPathsInOtherServer(folder, x.RelativePath))
                                                 .Where(path => new FileInfo(path) is { Exists: true } info && info.Length == x.Size)
                                                 .ToList()))
            .Where(x => x.Item2.Count > 0)
            .ToList(), cancellationToken).ConfigureAwait(false);
        if (comparing.Count == 0)
        {
            return;
        }
        Progress.Start(LanTransferStage.Comparing, comparing.Sum(x => x.File.Size), comparing.Count);
        Dictionary<LanTransferPlanFile, List<string>> paths = comparing.ToDictionary(x => x.File, x => x.Paths);
        await RunWithConnectionsAsync(paths.Keys, _parallelism, (connection, file) => SkipIfBusyAsync(file, async () =>
        {
            Progress.CurrentFile = file.RelativePath;
            foreach (string path in paths[file])
            {
                // 建立硬链接后两边的修改时间也是同一个，没能和对方对齐时下次会当成有变化
                if (await IsSameContentAsync(connection, file, path, cancellationToken).ConfigureAwait(false) && IsSameVersion(path, file))
                {
                    file.LinkSource = path;
                    break;
                }
            }
            Progress.AddFinishedBytes(file.Size);
            Progress.AddFinishedFile();
        }), cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 本机一个文件的大小和修改时间是否与对方的一致。
    /// </summary>
    private static bool IsSameVersion(string path, LanTransferPlanFile file)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length == file.Size && Math.Abs(info.LastWriteTimeUtc.Ticks - file.ModifiedTime) <= ModifiedTimeTolerance;
    }


    /// <summary>
    /// 比对对方的文件和本机的 <paramref name="path"/>，内容一致时把本机文件的修改时间改成对方的，下次不用再比对。
    /// </summary>
    private async Task<bool> IsSameContentAsync(LanTransferConnection connection, LanTransferPlanFile file, string path, CancellationToken cancellationToken)
    {
        // 对方算的同时本机也算
        Task<byte[]?> localTask = Task.Run(() => TryHashLocalFileAsync(path, file.Size, cancellationToken), cancellationToken);
        byte[]? remote = null;
        try
        {
            LanTransferResponse response = await connection.ExchangeAsync(CreateFileRequest(LanTransferProtocol.OperationHash, file), ResponseTimeout).ConfigureAwait(false);
            remote = response.Hash;
        }
        // 对方的文件变化或读不到时按不同处理，传输时会再确认
        catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.Changed or LanTransferErrorKind.NotFound or LanTransferErrorKind.Failed) { }
        catch
        {
            // 重连后会重新比对这个文件，等本机这边先放开它
            await ((Task)localTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        byte[]? local = await localTask.ConfigureAwait(false);
        if (local is null || remote is null || !local.AsSpan().SequenceEqual(remote))
        {
            return false;
        }
        try
        {
            File.SetLastWriteTimeUtc(path, new DateTime(file.ModifiedTime, DateTimeKind.Utc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return true;
    }


    private static async Task<byte[]?> TryHashLocalFileAsync(string path, long size, CancellationToken cancellationToken)
    {
        try
        {
            return await LanTransferHashCache.Shared.GetOrComputeAsync(path, size, File.GetLastWriteTimeUtc(path).Ticks, null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }


    #endregion



    #region 传输


    /// <summary>
    /// 按计划接收。个别文件失败、对方改动了其中一项内容都不影响其余的，结果记在各项内容上
    /// （<see cref="LanTransferTarget.IsCompleted"/>、<see cref="LanTransferTarget.IsBusy"/>）。
    /// </summary>
    /// <param name="plan"><see cref="PrepareAsync"/> 的结果。</param>
    /// <param name="completed">一项内容收完时立即报告，不等其余内容。</param>
    /// <param name="cancellationToken">取消令牌，取消后已收到的部分保留，下次可以接着传。</param>
    /// <exception cref="LanTransferException">磁盘空间不足、没有写入权限，或多次重连失败。</exception>
    public async Task ReceiveAsync(LanTransferPlan plan, IProgress<LanTransferTarget>? completed = null, CancellationToken cancellationToken = default)
    {
        List<LanTransferTarget> targets = plan.Targets.Where(x => !x.IsBusy).ToList();
        if (targets.Count == 0)
        {
            return;
        }
        Progress.Start(LanTransferStage.Transferring, plan.Files.Where(x => x.LinkSource is null).Sum(x => x.Size), plan.Files.Count());

        // 文件和文件夹可能有很多项，放在一起传；游戏逐个传完，中断时前面的已经能用
        List<LanTransferTarget> others = targets.Where(x => x.Item.Kind is not LanTransferItemKind.Game).ToList();
        List<LanTransferTarget> games = targets.Except(others).ToList();
        long remainingBytes = await Task.Run(() =>
        {
            PrepareFolders(targets);
            LanTransferSpace.Check([others.SelectMany(x => x.Files).ToList(), .. games.Select(x => x.Files)], _parallelism);
            return plan.Files.Sum(LanTransferSpace.GetRemainingBytes);
        }, cancellationToken).ConfigureAwait(false);
        await NotifyAsync(new LanTransferRequest
        {
            Operation = LanTransferProtocol.OperationBegin,
            TotalBytes = remainingBytes,
            ItemIds = others.Concat(games).Select(x => x.Item.Id).ToList(),
        }, cancellationToken).ConfigureAwait(false);
        await ReceiveTargetsAsync(others, completed, cancellationToken).ConfigureAwait(false);
        foreach (LanTransferTarget game in games)
        {
            await ReceiveTargetsAsync([game], completed, cancellationToken).ConfigureAwait(false);
        }
        if (targets.All(x => x.IsCompleted))
        {
            await NotifyAsync(new LanTransferRequest { Operation = LanTransferProtocol.OperationEnd }, cancellationToken).ConfigureAwait(false);
        }
    }


    private async Task ReceiveTargetsAsync(List<LanTransferTarget> targets, IProgress<LanTransferTarget>? completed, CancellationToken cancellationToken)
    {
        // 其他区服多半已经收完，先建立硬链接，换掉的旧文件能腾出空间
        List<LanTransferPlanFile> links = targets.SelectMany(x => x.Files).Where(x => x.LinkSource is not null).ToList();
        links = await LinkFilesAsync(links, cancellationToken).ConfigureAwait(false);
        List<LanTransferPlanFile> files = targets.SelectMany(x => x.Files).Where(x => x.LinkSource is null && !IsGameConfig(x)).ToList();
        await ReceiveFilesAsync(files, cancellationToken).ConfigureAwait(false);
        if (links.Count > 0)
        {
            // 同一个游戏里互相共用的，刚刚才收到
            links = await LinkFilesAsync(links, cancellationToken).ConfigureAwait(false);
            foreach (LanTransferPlanFile file in links)
            {
                file.LinkSource = null;
                Progress.AddTotalBytes(file.Size);
            }
            LanTransferSpace.Check([links], _parallelism);
            await ReceiveFilesAsync(links, cancellationToken).ConfigureAwait(false);
        }

        // 版本记录最后写，中断时不会被当成已经装好
        List<LanTransferPlanFile> configs = targets.Where(x => x.UnfinishedFiles.All(IsGameConfig)).SelectMany(x => x.UnfinishedFiles).ToList();
        await RunWithConnectionsAsync(configs, 1, (connection, file) => SkipIfBusyAsync(file, () => ReceiveFileAsync(connection, file, cancellationToken)), cancellationToken, OnFileFailed).ConfigureAwait(false);

        foreach (LanTransferTarget target in targets.Where(x => x.IsCompleted))
        {
            target.Marker?.SetCompleted();
            if (target.Item.Kind is LanTransferItemKind.Game)
            {
                // 本机之前更新到一半也没关系，现在全部文件都和对方一致
                GameInstallMarker.Clear(target.Path);
            }
            DeletePartialFiles(target);
            completed?.Report(target);
        }
    }


    private Task ReceiveFilesAsync(List<LanTransferPlanFile> files, CancellationToken cancellationToken)
    {
        // 大文件排在前面，免得最后只剩一条连接在传大文件
        return RunWithConnectionsAsync(files.OrderByDescending(x => x.Size).ToList(), _parallelism, (connection, file) => SkipIfBusyAsync(file, () => ReceiveFileAsync(connection, file, cancellationToken)), cancellationToken, OnFileFailed);
    }


    /// <summary>
    /// 为内容和其他区服相同的文件建立硬链接。
    /// </summary>
    /// <param name="files"><see cref="LanTransferPlanFile.LinkSource"/> 不为 <see langword="null"/> 的文件。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>没有成功的，例如对方的那一份没有收完。</returns>
    private Task<List<LanTransferPlanFile>> LinkFilesAsync(List<LanTransferPlanFile> files, CancellationToken cancellationToken) => Task.Run(() =>
    {
        List<LanTransferPlanFile> failed = [];
        foreach (LanTransferPlanFile file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Progress.CurrentFile = file.RelativePath;
            if (TryLinkFile(file))
            {
                file.IsFinished = true;
                Progress.AddFinishedFile();
            }
            else
            {
                failed.Add(file);
            }
        }
        return failed;
    }, cancellationToken);


    private bool TryLinkFile(LanTransferPlanFile file)
    {
        // 来源还没有收到，稍后再试或者从网络上接收
        if (file.Target.IsBusy || !IsSameVersion(file.LinkSource!, file))
        {
            return false;
        }
        string temp = Path.Join(Path.GetDirectoryName(file.FullPath), $"{Guid.NewGuid():N}{LanTransferPath.PartialExtension}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file.FullPath)!);
            File.CreateHardLink(temp, file.LinkSource!);
            // 来源可能刚好被换成了别的内容，以链接到的为准
            if (IsSameVersion(temp, file))
            {
                file.Target.Marker?.SetIncomplete();
                ReplaceFile(temp, file.FullPath);
                return true;
            }
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 没有权限时会每个文件都失败；临时文件收完后会一起清理
            if (Interlocked.Increment(ref _failedLinkCount) <= MaxLoggedFailures)
            {
                _logger.LogInformation("Hard link {path} to {source} failed: {message}", file.FullPath, file.LinkSource, ex.Message);
            }
        }
        return false;
    }


    /// <summary>
    /// 不再占用游戏目录，没有收完的留下标记。
    /// </summary>
    public void Dispose()
    {
        foreach (LanTransferTarget target in _targets)
        {
            target.Marker?.Dispose();
        }
    }


    private void OnFileFailed(LanTransferPlanFile file, Exception exception)
    {
        file.Error = exception.Message;
        if (Interlocked.Increment(ref _failedFileCount) <= MaxLoggedFailures)
        {
            _logger.LogWarning(exception, "LAN transfer failed to receive {path}", file.FullPath);
        }
    }


    private static bool IsGameConfig(LanTransferPlanFile file)
    {
        return file.Target.Item.Kind is LanTransferItemKind.Game && string.Equals(file.RelativePath, GameConfigFileName, StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// 创建文件夹，并确认能写入。
    /// </summary>
    /// <exception cref="LanTransferException">没有写入权限，或正在往同一个游戏目录接收。</exception>
    private static void PrepareFolders(List<LanTransferTarget> targets)
    {
        foreach (LanTransferTarget target in targets)
        {
            string folder = target.Item.Kind is LanTransferItemKind.File ? Path.GetDirectoryName(target.Path)! : target.Path;
            try
            {
                Directory.CreateDirectory(folder);
                if (target.Files.Count > 0)
                {
                    // 有没有权限只有真的写一次才知道，不然几万个文件会逐个失败
                    string probe = Path.Join(folder, $"{Guid.NewGuid():N}{LanTransferPath.PartialExtension}");
                    using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                    if (target.Item.Kind is LanTransferItemKind.Game)
                    {
                        target.Marker ??= LanTransferMarker.Acquire(folder);
                    }
                }
                foreach (string path in target.Folders)
                {
                    Directory.CreateDirectory(path);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new LanTransferException(LanTransferErrorKind.AccessDenied, ex.Message, ex) { LocalPath = folder };
            }
            catch (IOException ex)
            {
                throw new LanTransferException(LanTransferErrorKind.Failed, ex.Message, ex) { LocalPath = folder };
            }
        }
    }


    /// <summary>
    /// 告诉对方进度，只影响对方界面的显示，失败不影响传输。
    /// </summary>
    private async Task NotifyAsync(LanTransferRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using LanTransferConnection connection = await _session.OpenAsync(cancellationToken).ConfigureAwait(false);
            await connection.ExchangeAsync(request, ResponseTimeout).ConfigureAwait(false);
        }
        catch (LanTransferException ex)
        {
            _logger.LogInformation("LAN transfer notify {operation} failed: {message}", request.Operation, ex.Message);
        }
    }


    /// <summary>
    /// 接收一个文件，对方的文件变化或校验不符时重来。
    /// </summary>
    private async Task ReceiveFileAsync(LanTransferConnection connection, LanTransferPlanFile file, CancellationToken cancellationToken)
    {
        Progress.CurrentFile = file.RelativePath;
        for (int retry = 0; ; retry++)
        {
            try
            {
                await ReceiveFileCoreAsync(connection, file, cancellationToken).ConfigureAwait(false);
                file.IsFinished = true;
                file.Error = null;
                Progress.AddFinishedFile();
                return;
            }
            catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.Changed && retry < MaxFileRetries && ex.ActualSize >= 0 && ex.ActualModifiedTime >= DateTime.MinValue.Ticks && ex.ActualModifiedTime <= DateTime.MaxValue.Ticks)
            {
                Progress.AddTotalBytes(ex.ActualSize - file.Size);
                file.Size = ex.ActualSize;
                file.ModifiedTime = ex.ActualModifiedTime;
            }
            catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.HashMismatch && retry < MaxFileRetries)
            {
                _logger.LogWarning("LAN transfer hash mismatch, retry: {path}", file.FullPath);
            }
        }
    }


    private async Task ReceiveFileCoreAsync(LanTransferConnection connection, LanTransferPlanFile file, CancellationToken cancellationToken)
    {
        string partial = LanTransferPath.GetPartialPath(file.FullPath, file.Size, file.ModifiedTime);
        Directory.CreateDirectory(Path.GetDirectoryName(file.FullPath)!);
        var partialInfo = new FileInfo(partial);
        long offset = partialInfo.Exists && partialInfo.Length <= file.Size ? partialInfo.Length : 0;

        LanTransferRequest request = CreateFileRequest(LanTransferProtocol.OperationGet, file);
        request.Offset = offset;
        LanTransferResponse response = await connection.ExchangeAsync(request, ResponseTimeout).ConfigureAwait(false);
        if (response.Length != file.Size - offset)
        {
            throw new LanTransferException(LanTransferErrorKind.Failed, "Unexpected content length.");
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(LanTransferProtocol.BufferSize);
        // 这次尝试计入进度的字节，失败时要退回
        long counted = 0;
        bool verified = false;
        try
        {
            using (var stream = new FileStream(partial, new FileStreamOptions
            {
                Mode = offset == 0 ? FileMode.Create : FileMode.Open,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = 0,
                // 先占好空间，减少碎片；空间不够时马上报错。文件长度仍随写入增长，可以当作续传的进度
                PreallocationSize = offset == 0 ? file.Size : 0,
            }))
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await LanTransferFileReader.AppendToHashAsync(stream, hash, offset, null, cancellationToken).ConfigureAwait(false);
                counted += offset;
                Progress.AddFinishedBytes(offset);

                if (offset > 0)
                {
                    // 对方也要先读一遍前面的部分
                    await connection.ReadResponseAsync(ResponseTimeout).ConfigureAwait(false);
                }
                using var stall = new LanTransferStallTimer(cancellationToken);
                long remaining = file.Size - offset;
                while (remaining > 0)
                {
                    int length = (int)Math.Min(LanTransferProtocol.BufferSize, remaining);
                    await connection.ReadExactlyAsync(buffer.AsMemory(0, length), stall, ReceiveStallTimeout).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, length);
                    await stream.WriteAsync(buffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
                    remaining -= length;
                    counted += length;
                    Progress.AddFinishedBytes(length);
                    Progress.AddNetworkBytes(length);
                }
                await connection.ReadExactlyAsync(buffer.AsMemory(0, LanTransferProtocol.HashLength), stall, ReceiveStallTimeout).ConfigureAwait(false);
                verified = hash.GetHashAndReset().AsSpan().SequenceEqual(buffer.AsSpan(0, LanTransferProtocol.HashLength));
            }
            if (!verified)
            {
                // 上次留下的部分不对，或者数据损坏，从头再来
                File.Delete(partial);
                throw new LanTransferException(LanTransferErrorKind.HashMismatch);
            }
            File.SetLastWriteTimeUtc(partial, new DateTime(file.ModifiedTime, DateTimeKind.Utc));
            file.Target.Marker?.SetIncomplete();
            ReplaceFile(partial, file.FullPath);
        }
        catch
        {
            Progress.AddFinishedBytes(-counted);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }


    /// <summary>
    /// 用收完的文件替换正式文件。改名不会动到旧文件的内容，旧文件与其他区服硬链接时，对方那份不受影响。
    /// </summary>
    private static void ReplaceFile(string partial, string target)
    {
        var info = new FileInfo(target);
        if (info.Exists && info.IsReadOnly)
        {
            info.IsReadOnly = false;
        }
        File.Move(partial, target, true);
    }


    /// <summary>
    /// 全部传完后，删掉以前中断留下、已经对不上的临时文件。
    /// </summary>
    private void DeletePartialFiles(LanTransferTarget target)
    {
        try
        {
            bool isFile = target.Item.Kind is LanTransferItemKind.File;
            string folder = isFile ? Path.GetDirectoryName(target.Path)! : target.Path;
            string pattern = isFile ? $"{Path.GetFileName(target.Path)}.????????{LanTransferPath.PartialExtension}" : $"*{LanTransferPath.PartialExtension}";
            LanTransferPath.DeletePartialFiles(folder, pattern, !isFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation("Delete partial files in {path} failed: {message}", target.Path, ex.Message);
        }
    }


    #endregion



    #region 连接


    /// <summary>
    /// 用几条连接并行处理一组工作。断线时重新连接并重做当前这一个。
    /// </summary>
    /// <typeparam name="T">工作项。</typeparam>
    /// <param name="items">全部工作项。</param>
    /// <param name="parallelism">连接数。</param>
    /// <param name="action">处理一个工作项。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="onFailed">一个工作项失败时调用，然后继续处理其余的；不提供时任何失败都会中止全部工作。</param>
    /// <exception cref="LanTransferException">多次重连失败，或遇到继续下去也没有意义的错误。</exception>
    private async Task RunWithConnectionsAsync<T>(IReadOnlyCollection<T> items, int parallelism, Func<LanTransferConnection, T, Task> action, CancellationToken cancellationToken, Action<T, Exception>? onFailed = null) where T : class
    {
        if (items.Count == 0)
        {
            return;
        }
        var queue = new ConcurrentQueue<T>(items);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Exception? fatal = null;
        Task[] workers = Enumerable.Range(0, Math.Min(parallelism, items.Count)).Select(_ => Task.Run(async () =>
        {
            try
            {
                await RunWorkerAsync(queue, action, onFailed, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 一条连接彻底失败时其余的也停下，只报告第一个原因
                Interlocked.CompareExchange(ref fatal, IsDiskFull(ex) ? new LanTransferException(LanTransferErrorKind.DiskFull, ex.Message, ex) : ex, null);
                cts.Cancel();
            }
        }, CancellationToken.None)).ToArray();
        await Task.WhenAll(workers).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (fatal is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(fatal);
        }
    }


    private async Task RunWorkerAsync<T>(ConcurrentQueue<T> queue, Func<LanTransferConnection, T, Task> action, Action<T, Exception>? onFailed, CancellationToken cancellationToken) where T : class
    {
        LanTransferConnection? connection = null;
        try
        {
            int failures = 0;
            long lastNetworkBytes = 0;
            T? pending = null;
            while (pending is not null || queue.TryDequeue(out pending))
            {
                cancellationToken.ThrowIfCancellationRequested();
                T item = pending;
                try
                {
                    connection ??= await _session.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await action(connection, item).ConfigureAwait(false);
                    pending = null;
                    failures = 0;
                }
                catch (LanTransferException ex) when (ex.Kind is LanTransferErrorKind.Disconnected or LanTransferErrorKind.ConnectFailed)
                {
                    connection?.Dispose();
                    connection = null;
                    // 断线之前有进展就重新计数：不稳定的网络上传一个大文件可能断很多次
                    long networkBytes = Progress.NetworkBytes;
                    if (networkBytes != lastNetworkBytes)
                    {
                        lastNetworkBytes = networkBytes;
                        failures = 0;
                    }
                    if (failures >= _reconnectDelays.Length)
                    {
                        throw new LanTransferException(LanTransferErrorKind.Disconnected, ex.Message, ex);
                    }
                    _logger.LogInformation("LAN transfer connection lost ({message}), reconnect in {delay}.", ex.Message, _reconnectDelays[failures]);
                    await Task.Delay(_reconnectDelays[failures++], cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (onFailed is not null && !IsFatal(ex))
                {
                    onFailed(item, ex);
                    pending = null;
                    // 对方回复了错误时连接还能用；其余情况可能停在内容中间，只能重新连接
                    if (ex is not LanTransferException { Kind: LanTransferErrorKind.NotFound or LanTransferErrorKind.Changed or LanTransferErrorKind.HashMismatch })
                    {
                        connection?.Dispose();
                        connection = null;
                    }
                }
            }
        }
        finally
        {
            connection?.Dispose();
        }
    }


    /// <summary>
    /// 是否是继续下去也没有意义的错误，其余的只影响当前文件。
    /// </summary>
    private static bool IsFatal(Exception ex)
    {
        return ex is LanTransferException { Kind: LanTransferErrorKind.InvalidCode or LanTransferErrorKind.Restarted or LanTransferErrorKind.Locked or LanTransferErrorKind.Removed or LanTransferErrorKind.ProtocolMismatch }
            || ex is not (IOException or UnauthorizedAccessException or LanTransferException)
            || IsDiskFull(ex);
    }


    private static bool IsDiskFull(Exception ex)
    {
        const int ERROR_HANDLE_DISK_FULL = unchecked((int)0x80070027);
        const int ERROR_DISK_FULL = unchecked((int)0x80070070);
        return ex is IOException { HResult: ERROR_HANDLE_DISK_FULL or ERROR_DISK_FULL };
    }


    private static LanTransferRequest CreateFileRequest(string operation, LanTransferPlanFile file) => new()
    {
        Operation = operation,
        ItemId = file.Target.Item.Id,
        Revision = file.Target.Revision,
        Path = file.RelativePath,
        Size = file.Size,
        ModifiedTime = file.ModifiedTime,
    };


    #endregion


}

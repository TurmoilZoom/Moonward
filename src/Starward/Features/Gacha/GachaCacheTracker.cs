using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.Gacha;
using Starward.Core.Gacha.Genshin;
using Starward.Features.GameLauncher;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha;

/// <summary>按进程共享启动快照，退出后仅保留按区服、安装目录和记录类型隔离的指纹。</summary>
internal sealed class GachaCacheTracker
{
    private static readonly Lock _lock = new();
    private static readonly Dictionary<(int Pid, GameBiz Biz), GachaCacheTracker> _games = new();

    private readonly GameBiz _biz;
    private readonly string _path;
    private readonly DateTimeOffset? _startedAt;
    private readonly Task<GachaCacheSnapshot> _normal;
    private readonly Task<GachaCacheSnapshot>? _beyond;


    private GachaCacheTracker(GameBiz biz, Process process, string path)
    {
        _biz = biz;
        _path = path;
        try
        {
            _startedAt = process.StartTime;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // 无法读取启动时间时，仅接受首次扫描后的变化。
        }
        _normal = Task.Run(() => Capture(false));
        if (biz.Game == GameBiz.hk4e)
        {
            _beyond = Task.Run(() => Capture(true));
        }
    }


    /// <summary>利用启动器的进程通知，在后台建立基线。</summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="process">正在跟踪的游戏进程。</param>
    public static void Start(GameBiz biz, Process process)
    {
        if (biz.Game is GameBiz.hk4e or GameBiz.hkrpg or GameBiz.nap)
        {
            Get(biz, process, tracked: true);
        }
    }


    /// <summary>取得页面和快捷键共用的快照。抽卡页也可能先于首页发现外部启动的游戏。</summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="process">游戏进程，游戏关闭时为 null。</param>
    /// <param name="beyond">是否查询千星奇域颂愿。</param>
    /// <param name="tracked">是否已由启动器监视退出。</param>
    /// <returns>运行中的快照或表示游戏已关闭的 null。</returns>
    public static RunningGachaGame? Get(GameBiz biz, Process? process, bool beyond = false, bool tracked = false)
    {
        if (process is null)
        {
            return null;
        }
        int pid = process.Id;
        lock (_lock)
        {
            if (!_games.TryGetValue((pid, biz), out var tracker))
            {
                string? path = Path.GetDirectoryName(GameLauncherService.TryGetProcessImagePath(process));
                if (string.IsNullOrWhiteSpace(path))
                {
                    // 进程路径暂不可用时下次重试，绝不以另一份安装目录的缓存代替。
                    return new RunningGachaGame(Task.FromResult(new GachaCacheSnapshot(null, [], null)));
                }
                tracker = new GachaCacheTracker(biz, process, path);
                _games.Add((pid, biz), tracker);
                if (!tracked)
                {
                    _ = Task.Run(() => tracker.ObserveExitAsync(pid));
                }
            }
            return new RunningGachaGame(beyond ? tracker._beyond ?? throw new InvalidOperationException() : tracker._normal, tracker._path);
        }
    }


    /// <summary>只为抽卡页首先发现的外部游戏等待退出，页面会释放自身的进程对象。</summary>
    /// <param name="pid">外部游戏进程 ID。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task ObserveExitAsync(int pid, CancellationToken cancellationToken = default)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            // 未确认进程结束时不能用当前缓存覆盖退出快照。
            lock (_lock)
            {
                if (_games.GetValueOrDefault((pid, _biz)) == this)
                {
                    _games.Remove((pid, _biz));
                }
            }
            return;
        }
        Stop(_biz, pid, this);
    }


    /// <summary>移除运行状态，后台扫描退出时的缓存，避免阻塞进程检测。</summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="pid">已结束的游戏进程 ID。</param>
    /// <param name="expected">独立观察者，避免多次处理同一进程。</param>
    public static void Stop(GameBiz biz, int pid, GachaCacheTracker? expected = null)
    {
        lock (_lock)
        {
            if (_games.TryGetValue((pid, biz), out var tracker) && (expected is null || expected == tracker))
            {
                _games.Remove((pid, biz));
                _ = Task.Run(() =>
                {
                    tracker.Save(false);
                    if (tracker._beyond is not null)
                    {
                        tracker.Save(true);
                    }
                });
            }
        }
    }


    /// <summary>安装目录仅参与计算快照文件名。</summary>
    /// <param name="beyond">是否为颂愿。</param>
    /// <returns>Moonward 本地缓存文件路径。</returns>
    private string SnapshotFile(bool beyond)
    {
        string key = GachaCacheSnapshot.Fingerprint($"{_biz.Value}|{_path.ToUpperInvariant()}|{beyond}");
        return Path.Combine(AppConfig.CacheFolder, "cache", "gacha", key + ".txt");
    }


    /// <summary>游戏运行时严格使用进程目录，关闭时才从设置查找安装目录。</summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="game">当前游戏进程对应的快照。</param>
    /// <param name="beyond">是否为颂愿。</param>
    /// <returns>对应记录页在游戏缓存中的候选链接。</returns>
    public static IReadOnlyList<string> Read(GameBiz biz, RunningGachaGame? game, bool beyond)
    {
        string? path = game.HasValue ? game.Value.InstallPath : GameLauncherService.GetGameInstallPath(biz);
        return Directory.Exists(path) ? ReadCache(biz, path, beyond) : [];
    }


    /// <summary>启停和更新使用同一组缓存候选，启停时不请求接口。</summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="path">游戏安装目录。</param>
    /// <param name="beyond">是否为颂愿。</param>
    /// <returns>对应记录页的候选链接。</returns>
    private static IReadOnlyList<string> ReadCache(GameBiz biz, string path, bool beyond) => beyond
        ? GenshinBeyondGachaClient.GetGachaUrlCandidatesFromWebCache(biz, path)
        : GachaLogClient.GetGachaUrlCandidatesFromWebCache(biz, path);


    /// <summary>合并上次退出和启动时的缓存，读取失败时推迟到首次更新再建立基线。</summary>
    /// <param name="beyond">是否为颂愿。</param>
    /// <returns>当前进程的初始快照。</returns>
    private GachaCacheSnapshot Capture(bool beyond)
    {
        // 保留诊断所需的数量，避免将链接、指纹或账号写入日志。
        void ReportScan(int candidates, int added, bool selected)
        {
            AppConfig.GetLogger<GachaCacheTracker>().LogInformation(
                "Gacha cache scan for {Biz} (beyond: {Beyond}): candidates={Candidates}, new={Added}, selected={Selected}",
                _biz, beyond, candidates, added, selected);
        }

        string[] previous = [];
        try
        {
            string file = SnapshotFile(beyond);
            if (File.Exists(file))
            {
                previous = File.ReadAllLines(file);
            }
            return new GachaCacheSnapshot(_startedAt, previous, ReadCache(_biz, _path, beyond), ReportScan);
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<GachaCacheTracker>().LogWarning("Cannot initialize gacha snapshot for {Biz}: {Error}", _biz, ex.GetType().Name);
            return new GachaCacheSnapshot(_startedAt, previous, null, ReportScan);
        }
    }


    /// <summary>退出扫描失败时保留旧快照。</summary>
    /// <param name="beyond">是否为颂愿。</param>
    private void Save(bool beyond)
    {
        try
        {
            GachaCacheSnapshot.Save(SnapshotFile(beyond), ReadCache(_biz, _path, beyond));
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<GachaCacheTracker>().LogWarning("Cannot save gacha snapshot for {Biz}: {Error}", _biz, ex.GetType().Name);
        }
    }
}

using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Windows.AppLifecycle;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Database;
using Starward.Features.GameLauncher;
using Starward.Features.HoYoPlay;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.PlayTime;

internal class PlayTimeRecordService
{

    private readonly ILogger<PlayTimeRecordService> _logger;

    private readonly HoYoPlayService _hoYoPlayService;

    private readonly PlayTimeStatsService _playTimeStatsService;



    public PlayTimeRecordService(ILogger<PlayTimeRecordService> logger, HoYoPlayService hoYoPlayService, PlayTimeStatsService playTimeStatsService)
    {
        _logger = logger;
        _hoYoPlayService = hoYoPlayService;
        _playTimeStatsService = playTimeStatsService;
    }



    public async Task LogPlayTimeAsync(GameBiz biz, int pid)
    {
        PlayTimeHardwareRecorder? hardwareRecorder = null;
        try
        {
            biz = biz.IsBilibili() ? $"{biz.Game}_cn" : biz;
            var instance = AppInstance.FindOrRegisterForKey($"playtime_{pid}");
            if (!instance.IsCurrent)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, pid, instance.ProcessId);
                return;
            }
            _logger.LogInformation("Start to log playtime ({biz}, {pid})", biz, pid);
            var process = Process.GetProcessById(pid);
            LogStartState(biz, process);
            if (AppConfig.EnablePlayTimeHardware)
            {
                hardwareRecorder = new PlayTimeHardwareRecorder(_logger, _playTimeStatsService, biz, pid, new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds());
            }
            var sw = Stopwatch.StartNew();
            long last = 0;
            while (true)
            {
                await Task.Delay(Random.Shared.Next(800, 1200));
                if (process.HasExited)
                {
                    var now = DateTimeOffset.Now;
                    Log(biz, pid, PlayTimeState.Stop, now.ToUnixTimeMilliseconds(), $"{process.ProcessName} [{now}]");
                    SavePlayTimeStats(biz, pid, new DateTimeOffset(process.StartTime), now);
                    break;
                }
                else
                {
                    if (sw.ElapsedMilliseconds - last > 30000)
                    {
                        Log(biz, pid, PlayTimeState.Play);
                        last = sw.ElapsedMilliseconds;
                    }
                }
            }
            DatabaseService.SetValue(PlayTimeStatsService.TotalPlayTimeKey(biz), _playTimeStatsService.GetPlayTimeTotal(biz));
            _logger.LogInformation("End log playtime ({biz}, {pid})", biz, pid);
        }
        catch (Exception ex)
        {
            Log(biz, pid, PlayTimeState.Error, 0, ex.Message);
            _logger.LogError(ex, "Log play time: GameBiz {biz}, Pid {pid}", biz, pid);
        }
        if (hardwareRecorder is not null)
        {
            await hardwareRecorder.StopAsync();
        }
    }



    private void LogStartState(GameBiz biz, Process process)
    {
        var startTime = new DateTimeOffset(process.StartTime);
        Log(biz, process.Id, PlayTimeState.Start, startTime.ToUnixTimeMilliseconds(), $"{process.ProcessName} [{startTime}]");
        using var dapper = DatabaseService.CreateConnection();
        var last = dapper.QueryFirstOrDefault<PlayTimeItemStruct>("SELECT * FROM PlayTimeItem WHERE GameBiz = @biz AND Pid = @Id ORDER BY TimeStamp DESC LIMIT 1;", new { biz = biz.ToString(), process.Id });
        DateTimeOffset time = startTime;
        if (last.TimeStamp > startTime.ToUnixTimeMilliseconds())
        {
            time = DateTimeOffset.FromUnixTimeMilliseconds(last.TimeStamp);
        }

        var now = DateTimeOffset.Now;
        if (now - time >= TimeSpan.FromSeconds(10))
        {
            // 补全从开始游戏到开始记录游戏时间之间的记录
            List<PlayTimeItem> list = new List<PlayTimeItem>();
            while (true)
            {
                time = time.AddMilliseconds(Random.Shared.Next(30_000, 32_000));
                if (time < now)
                {
                    list.Add(new PlayTimeItem
                    {
                        TimeStamp = time.ToUnixTimeMilliseconds(),
                        GameBiz = biz,
                        Pid = process.Id,
                        State = PlayTimeState.Play,
                    });
                }
                else
                {
                    break;
                }
            }
            // 末尾补一条当前时刻的：第一条正式心跳在约 30 秒后才写，不补的话两者间隔可能超过 60 秒，
            // 统计时会被当成睡眠空档切断，少算这段时间
            list.Add(new PlayTimeItem
            {
                TimeStamp = now.ToUnixTimeMilliseconds(),
                GameBiz = biz,
                Pid = process.Id,
                State = PlayTimeState.Play,
            });
            using var t = dapper.BeginTransaction();
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeItem (TimeStamp, GameBiz, Pid, State, CursorPos, Message) VALUES (@TimeStamp, @GameBiz, @Pid, @State, @CursorPos, @Message);", list, t);
            t.Commit();
        }
    }



    private void Log(GameBiz biz, int pid, PlayTimeState state, long ts = 0, string? message = null)
    {
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            var item = new PlayTimeItem
            {
                TimeStamp = ts == 0 ? DateTimeOffset.Now.ToUnixTimeMilliseconds() : ts,
                GameBiz = biz,
                Pid = pid,
                State = state,
                Message = message,
            };
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeItem (TimeStamp, GameBiz, Pid, State, CursorPos, Message) VALUES (@TimeStamp, @GameBiz, @Pid, @State, @CursorPos, @Message);", item);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Log play time: GameBiz {biz}, Pid {pid}, State {state}, Message {message}", biz, pid, state, message);
        }
    }



    /// <summary>
    /// 游戏正常退出后，把这次进程的心跳记录按间隔切成会话写入 PlayTimeStats，并删除这些心跳。
    /// 电脑睡眠/休眠期间没有心跳，这段空档不计入游戏时长，与未正常退出时由心跳归档的结果一致。
    /// </summary>
    /// <param name="biz">游戏区服（已归一化）。</param>
    /// <param name="pid">游戏进程 ID。</param>
    /// <param name="startTime">游戏进程启动时间。</param>
    /// <param name="endTime">检测到游戏退出的时间，与 Stop 心跳的时间戳一致。</param>
    private void SavePlayTimeStats(GameBiz biz, int pid, DateTimeOffset startTime, DateTimeOffset endTime)
    {
        try
        {
            long start = startTime.ToUnixTimeMilliseconds();
            long end = endTime.ToUnixTimeMilliseconds();
            using var dapper = DatabaseService.CreateConnection();
            List<PlayTimeItemStruct> items = dapper.Query<PlayTimeItemStruct>(
                "SELECT * FROM PlayTimeItem WHERE GameBiz = @biz AND Pid = @pid AND TimeStamp >= @start AND TimeStamp <= @end ORDER BY TimeStamp;",
                new { biz = biz.ToString(), pid, start, end }).ToList();
            List<PlayTimeStats> stats = PlayTimeStatsService.GetPlayTimeStats(items).Where(x => x.EndTime > x.StartTime).ToList();
            if (items.Count == 0)
            {
                // 心跳一条都没写进去时只能按进程起止时间记，总比整次游戏丢掉好
                stats = [new PlayTimeStats { GameBiz = biz, Pid = pid, StartTime = start, EndTime = end }];
            }
            using var t = dapper.BeginTransaction();
            dapper.Execute("INSERT OR REPLACE INTO PlayTimeStats (GameBiz, Pid, StartTime, EndTime, Interruption, Type) VALUES (@GameBiz, @Pid, @StartTime, @EndTime, @Interruption, @Type);", stats, t);
            dapper.Execute("DELETE FROM PlayTimeItem WHERE GameBiz = @biz AND Pid = @pid AND TimeStamp >= @start AND TimeStamp <= @end;", new { biz = biz.ToString(), pid, start, end }, t);
            t.Commit();
            _logger.LogInformation("Save play time stats: GameBiz {biz}, Pid {pid}, StartTime {startTime}, EndTime {endTime}, Sessions {count}, PlayTime {playTime}",
                biz, pid, startTime, endTime, stats.Count, TimeSpan.FromMilliseconds(stats.Sum(x => x.EndTime - x.StartTime)));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save play time stats: GameBiz {biz}, Pid {pid}, StartTime {startTime}, EndTime {endTime}", biz, pid, startTime, endTime);
        }
    }




    #region Start process to log playtime



    /// <summary>
    /// 启动进程记录游戏时间，返回游戏进程
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="launcherProcess">
    /// 拉起游戏的自定义启动程序进程。不为 <see langword="null"/> 时先在它（或它转交给的同一程序已运行实例，见 <paramref name="launcherImagePath"/>）
    /// 存活期间持续查找游戏进程，都退出后仍未找到再按 <paramref name="waitTimeout"/> 查找。
    /// </param>
    /// <param name="waitTimeout">
    /// 没有启动程序进程可等（或它已退出）时，找不到游戏进程最多再等多久；为 <see langword="null"/> 时约 12 秒，不足 12 秒按 12 秒算。
    /// </param>
    /// <param name="launcherImagePath">
    /// 启动程序的 exe 完整路径。<paramref name="launcherProcess"/> 退出后，只要还有同一路径的进程在运行就继续等；
    /// 为 <see langword="null"/> 时只等 <paramref name="launcherProcess"/> 本身。
    /// </param>
    /// <returns></returns>
    public async Task<Process?> StartProcessToLogAsync(GameId gameId, Process? launcherProcess = null, TimeSpan? waitTimeout = null, string? launcherImagePath = null)
    {
        try
        {
            var biz = gameId.GameBiz;
            // 每 2 秒查一次，第 giveUpIndex 次（从 0 起）仍没有游戏进程就放弃；默认 5 即约 12 秒
            int giveUpIndex = Math.Max(5, (int)((waitTimeout ?? TimeSpan.Zero).TotalMilliseconds / 2000) - 1);
            string name = await GetGameExeNameWithoutExtensionAsync(gameId);
            if (launcherProcess is not null)
            {
                // 工具何时拉起游戏不确定（如胡桃工具箱要用户在工具里手动点启动），固定时长常常不够，工具还在就一直等
                _logger.LogInformation("Wait for game process ({biz}) while launcher process ({launcherPid}) is running, path: {path}", biz, launcherProcess.Id, launcherImagePath);
                bool following = false;
                while (true)
                {
                    if (!IsProcessRunning(launcherProcess))
                    {
                        // 单实例工具（如常驻托盘的胡桃）已在运行时，新实例把请求转交给已有实例后马上退出，游戏由已有实例拉起，
                        // 改为跟随同一路径的实例；每轮重新查找，转交多次或工具重启都能跟上
                        if (FindRunningInstance(launcherImagePath) is not int instancePid)
                        {
                            break;
                        }
                        if (!following)
                        {
                            following = true;
                            _logger.LogInformation("Launcher process ({launcherPid}) exited, wait for game process ({biz}) while running instance ({instancePid}) of the same program is running",
                                launcherProcess.Id, biz, instancePid);
                        }
                    }
                    await Task.Delay(2000).ConfigureAwait(false);
                    if (TryStartProcessToLog(biz, Process.GetProcessesByName(name)) is Process process)
                    {
                        return process;
                    }
                }
                _logger.LogInformation("Launcher process ({launcherPid}) exited before game process ({biz}) was found", launcherProcess.Id, biz);
            }
            for (int i = 0; i < giveUpIndex + 10; i++)
            {
                await Task.Delay(2000);
                var processes = Process.GetProcessesByName(name);
                if (processes.Length == 0)
                {
                    if (i < giveUpIndex)
                    {
                        continue;
                    }
                    // 未找到游戏进程
                    _logger.LogWarning("Game process ({biz}, {name}) not found, play time will not be recorded", biz, name);
                    return null;
                }
                if (TryStartProcessToLog(biz, processes) is Process process)
                {
                    return process;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start process to log play time");
        }
        return null;
    }


    /// <summary>
    /// 从按进程名找到的候选进程中取当前会话的游戏进程，尚未被记录时启动子进程记录游戏时间。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="processes">按游戏进程名找到的候选进程。</param>
    /// <returns>当前会话的游戏进程（已被其他进程记录的也返回）；没有则返回 <see langword="null"/>。</returns>
    private Process? TryStartProcessToLog(GameBiz biz, Process[] processes)
    {
        int sessionId = Process.GetCurrentProcess().SessionId;
        foreach (var process in processes)
        {
            if (process.SessionId != sessionId)
            {
                // 游戏进程不在当前会话
                _logger.LogWarning("Game process ({biz}, {gamePid}) is not in the current session", biz, process.Id);
                continue;
            }
            var instance = App.FindInstanceForKey($"playtime_{process.Id}");
            if (instance != null)
            {
                // 已经有进程在记录该游戏（如首页与快捷方式先后启动、各自在等），不重复记录；
                // 但游戏确实已启动，照常返回，否则等待中的一方会一直等到启动程序退出
                _logger.LogInformation("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, process.Id, instance.ProcessId);
                return process;
            }
            _logger.LogInformation("Start to log playtime ({biz}, {pid})", biz, process.Id);
            Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.MoonwardExecutePath,
                Arguments = $"playtime --biz {biz} --pid {process.Id} {AppConfig.GetDataFolderArgument()}",
                CreateNoWindow = true,
            });
            return process;
        }
        return null;
    }


    /// <summary>
    /// 在当前会话中查找指定 exe 路径正在运行的进程。
    /// </summary>
    /// <param name="imagePath">exe 完整路径；为 <see langword="null"/> 时不查找。</param>
    /// <returns>任意一个匹配进程的 PID；没有时返回 <see langword="null"/>。</returns>
    private static int? FindRunningInstance(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return null;
        }
        try
        {
            int sessionId = Process.GetCurrentProcess().SessionId;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(imagePath)))
            {
                // 只按进程名会把同名的其他程序也算上，须比对完整路径
                if (process.SessionId == sessionId
                    && string.Equals(GameLauncherService.TryGetProcessImagePath(process), imagePath, StringComparison.OrdinalIgnoreCase))
                {
                    return process.Id;
                }
            }
        }
        catch { }
        return null;
    }


    /// <summary>
    /// 进程是否仍在运行。
    /// </summary>
    /// <param name="process">要检查的进程。</param>
    /// <returns>仍在运行返回 <see langword="true"/>；已退出或无法查询（如句柄无权限）返回 <see langword="false"/>，调用方随即改按固定时长查找。</returns>
    private static bool IsProcessRunning(Process process)
    {
        try
        {
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// 启动进程记录游戏时间
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="pid"></param>
    /// <returns></returns>
    public async Task StartProcessToLogAsync(GameId gameId, int pid)
    {
        try
        {
            Process process = Process.GetProcessById(pid);
            var biz = gameId.GameBiz;
            string name = await GetGameExeNameWithoutExtensionAsync(gameId);
            if (process.ProcessName != name)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) is not the expected process ({name})", biz, pid, process.ProcessName);
                return;
            }
            var instance = App.FindInstanceForKey($"playtime_{pid}");
            if (instance != null)
            {
                _logger.LogWarning("Game process ({biz}, {gamePid}) has been recorded by process ({playtimePid})", biz, pid, instance.ProcessId);
                return;
            }

            Process? p = Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.MoonwardExecutePath,
                Arguments = $"playtime --biz {biz} --pid {process.Id} {AppConfig.GetDataFolderArgument()}",
                CreateNoWindow = true,
            });
            _logger.LogInformation("Start process to log play time: GameBiz {biz}, Pid {pid}, ProcessId {processId}", biz, pid, p?.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start process to log play time: GameBiz {biz}, Pid {pid}", gameId.GameBiz, pid);
        }
    }


    /// <summary>
    /// 当前是否有游戏时长记录进程在运行（以记录进程注册的 <c>playtime_{pid}</c> 实例键为准）。
    /// </summary>
    /// <returns>有则返回 <see langword="true"/>；查询失败时也返回 <see langword="true"/>，让调用方按「正在记录」保守处理。</returns>
    public static bool IsAnyRecorderRunning()
    {
        try
        {
            return AppInstance.GetInstances().Any(x => x.Key.StartsWith("playtime_", StringComparison.Ordinal));
        }
        catch
        {
            return true;
        }
    }


    /// <summary>
    /// 正在被记录时长的游戏进程（以记录进程注册的 <c>playtime_{pid}</c> 实例键为准）。
    /// </summary>
    /// <returns>游戏进程 ID，没有或查询失败时为空。</returns>
    public static HashSet<int> GetRecordingPids()
    {
        const string prefix = "playtime_";
        var pids = new HashSet<int>();
        try
        {
            foreach (AppInstance instance in AppInstance.GetInstances())
            {
                if (instance.Key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(instance.Key.AsSpan(prefix.Length), out int pid))
                {
                    pids.Add(pid);
                }
            }
        }
        catch { }
        return pids;
    }


    /// <summary>
    /// 给「记录进程中途没了、游戏还在运行」的会话重新拉起记录进程，例如在更新窗口点了重启，
    /// Update.exe 安装前把记录进程一并结束了。新的记录进程会在 <see cref="LogStartState"/> 里补齐中断期间的心跳。
    /// <para>
    /// 只接续心跳表里还留着记录的进程：正常结束的会话心跳已归档删除，不是本程序拉起的游戏也不会被接管。
    /// </para>
    /// </summary>
    public void ResumeInterruptedRecordings()
    {
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            List<PlayTimeItemStruct> sessions = dapper.Query<PlayTimeItemStruct>("SELECT GameBiz, Pid, MAX(TimeStamp) AS TimeStamp FROM PlayTimeItem GROUP BY GameBiz, Pid;").ToList();
            int sessionId = Process.GetCurrentProcess().SessionId;
            foreach (PlayTimeItemStruct session in sessions)
            {
                using Process? process = TryGetRunningProcess(session.Pid);
                if (process is null || process.SessionId != sessionId)
                {
                    continue;
                }
                // PID 会被复用：最后一条心跳之后才启动的进程不是当时记录的那个游戏
                if (new DateTimeOffset(process.StartTime).ToUnixTimeMilliseconds() > session.TimeStamp)
                {
                    continue;
                }
                string? exeName = GameLauncherService.GetGameExeName(session.GameBiz);
                if (!string.IsNullOrWhiteSpace(exeName) && !string.Equals(process.ProcessName, Path.GetFileNameWithoutExtension(exeName), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (App.FindInstanceForKey($"playtime_{session.Pid}") is not null)
                {
                    continue;
                }
                Process? p = Process.Start(new ProcessStartInfo
                {
                    FileName = AppConfig.MoonwardExecutePath,
                    Arguments = $"playtime --biz {session.GameBiz} --pid {session.Pid} {AppConfig.GetDataFolderArgument()}",
                    CreateNoWindow = true,
                });
                _logger.LogInformation("Resume interrupted play time recording: GameBiz {biz}, Pid {pid}, LastHeartbeat {last}, ProcessId {processId}",
                    session.GameBiz, session.Pid, DateTimeOffset.FromUnixTimeMilliseconds(session.TimeStamp).ToLocalTime(), p?.Id);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resume interrupted play time recording");
        }
    }


    /// <summary>
    /// 按 PID 取仍在运行的进程。
    /// </summary>
    /// <param name="pid">进程 ID。</param>
    /// <returns>进程在运行且可查询启动时间时返回该进程，否则返回 <see langword="null"/>。</returns>
    private static Process? TryGetRunningProcess(int pid)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(pid);
            // 先取一次启动时间：无权限查询的进程在这里就排除，记录进程拿不到启动时间也接续不了
            _ = process.StartTime;
            if (!process.HasExited)
            {
                return process;
            }
        }
        catch { }
        process?.Dispose();
        return null;
    }




    /// <summary>
    /// 游戏进程名，不带 .exe 扩展名
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public async Task<string> GetGameExeNameWithoutExtensionAsync(GameId gameId)
    {
        string? name = GameLauncherService.GetGameExeName(gameId.GameBiz);
        if (string.IsNullOrWhiteSpace(name))
        {
            var config = await _hoYoPlayService.GetGameConfigAsync(gameId);
            name = config?.ExeFileName;
        }
        return name?.Replace(".exe", "") ?? throw new ArgumentOutOfRangeException($"Unknown game ({gameId.Id}, {gameId.GameBiz}).");
    }



    #endregion



}

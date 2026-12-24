using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Features.PerformanceOverlay;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.PlayTime;

/// <summary>
/// 在时长记录进程里记录一次游戏期间的硬件数据，与性能监控面板是否开启无关。
/// 单独在后台运行，出错或卡住都不影响时长记录。
/// </summary>
internal sealed class PlayTimeHardwareRecorder
{

    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(2);

    /// <summary>两次采样隔得比这更久时这一段不计入，电脑睡眠期间就是这样排除的（毫秒）。</summary>
    private const int MaxSampleInterval = 10_000;

    /// <summary>隔多久存一次，记录进程意外结束时最多丢掉这么多（毫秒）。</summary>
    private const int SaveInterval = 30_000;

    /// <summary>采样出错后隔多久再试（毫秒）。</summary>
    private const int RetryDelay = 30_000;

    private readonly ILogger _logger;

    private readonly PlayTimeStatsService _playTimeStatsService;

    private readonly GameBiz _biz;

    private readonly int _pid;

    private readonly long _startTime;

    private readonly CancellationTokenSource _cancellation = new();

    private readonly Task _task;


    /// <summary>
    /// 开始记录。
    /// </summary>
    /// <param name="logger">日志。</param>
    /// <param name="playTimeStatsService">用来存取记录。</param>
    /// <param name="biz">游戏区服（已归一化）。</param>
    /// <param name="pid">游戏进程 ID。</param>
    /// <param name="startTime">游戏进程启动时间，Unix 毫秒时间戳。</param>
    public PlayTimeHardwareRecorder(ILogger logger, PlayTimeStatsService playTimeStatsService, GameBiz biz, int pid, long startTime)
    {
        _logger = logger;
        _playTimeStatsService = playTimeStatsService;
        _biz = biz;
        _pid = pid;
        _startTime = startTime;
        _task = Task.Run(RunAsync);
    }


    /// <summary>停止记录，等最后一次保存完成。不会抛出异常。</summary>
    public async Task StopAsync()
    {
        try
        {
            _cancellation.Cancel();
            // 显卡驱动可能卡住，不能让记录进程一直退不出去；没等到也只丢最后几十秒
            await _task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Stop recording hardware data: GameBiz {biz}, Pid {pid}", _biz, _pid);
        }
    }


    private async Task RunAsync()
    {
        try
        {
            // 记录进程中途没了又重新拉起时，接着之前存下的累计
            PlayTimeHardware hardware = _playTimeStatsService.GetHardware(_biz, _pid, _startTime) ?? new();
            _logger.LogInformation("Start to record hardware data ({biz}, {pid})", _biz, _pid);
            using var sampler = new PerformanceSampler(MaxSampleInterval);
            using var timer = new PeriodicTimer(SampleInterval);
            long nextSampleTime = 0, nextSaveTime = Environment.TickCount64 + SaveInterval;
            try
            {
                do
                {
                    if (Environment.TickCount64 >= nextSampleTime)
                    {
                        try
                        {
                            if (sampler.Sample() is PerformanceSnapshot snapshot)
                            {
                                hardware.Add(snapshot);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Sample hardware data: GameBiz {biz}, Pid {pid}", _biz, _pid);
                            nextSampleTime = Environment.TickCount64 + RetryDelay;
                        }
                    }
                    if (Environment.TickCount64 >= nextSaveTime)
                    {
                        nextSaveTime = Environment.TickCount64 + SaveInterval;
                        Save(hardware);
                    }
                }
                while (await timer.WaitForNextTickAsync(_cancellation.Token));
            }
            catch (OperationCanceledException) { }
            Save(hardware);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Record hardware data: GameBiz {biz}, Pid {pid}", _biz, _pid);
        }
    }


    /// <summary>保存目前的累计。失败时只记日志，下次会带着全部累计再存。</summary>
    private void Save(PlayTimeHardware hardware)
    {
        if (!hardware.HasData())
        {
            return;
        }
        try
        {
            _playTimeStatsService.SaveHardware(_biz, _pid, _startTime, hardware);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save hardware data: GameBiz {biz}, Pid {pid}", _biz, _pid);
        }
    }

}

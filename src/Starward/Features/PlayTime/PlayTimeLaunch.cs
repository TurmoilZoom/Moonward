using System;
using System.Collections.Generic;

namespace Starward.Features.PlayTime;

/// <summary>
/// 一次启动：同一游戏进程的相邻会话合在一起。只做纯计算，单元测试直接链接本文件。
/// </summary>
internal sealed class PlayTimeLaunch
{

    /// <summary>最后一条心跳隔得比这更久就不算正在记录，与切断会话的间隔相同（毫秒）。</summary>
    private const long MaxHeartbeatAge = 60_000;


    private PlayTimeLaunch(PlayTimeStats session)
    {
        Pid = session.Pid;
        Start = session.StartTime;
        Add(session);
    }


    /// <summary>游戏进程 ID。</summary>
    public int Pid { get; }

    /// <summary>首段开始时间，也就是游戏进程的启动时间，Unix 毫秒时间戳。</summary>
    public long Start { get; }

    /// <summary>末段结束时间，还在玩时是最近一次心跳，Unix 毫秒时间戳。</summary>
    public long End { get; private set; }

    /// <summary>各段时长之和，不含睡眠空档（毫秒）。</summary>
    public long Span { get; private set; }

    /// <summary>末段没有正常结束：还在玩，或者记录进程中途没了。</summary>
    public bool Interruption { get; private set; }

    /// <summary>这次启动玩到的日期（本地时间），跨过零点时不止一天。</summary>
    public HashSet<DateOnly> Days { get; } = [];


    /// <summary>
    /// 把同一游戏进程的相邻会话合并成一次启动。
    /// 电脑睡眠等心跳空档会把一次游戏切成多段（前面各段 Interruption 为 true 且 Pid 相同）；
    /// 正常结束（Interruption 为 false）之后的会话一定属于新的启动。
    /// </summary>
    /// <param name="sessions">按 StartTime 升序的会话。</param>
    /// <returns>按开始时间升序的每次启动。</returns>
    public static List<PlayTimeLaunch> Group(List<PlayTimeStats> sessions)
    {
        var launches = new List<PlayTimeLaunch>();
        foreach (PlayTimeStats session in sessions)
        {
            if (launches.Count > 0 && launches[^1] is { Interruption: true } last && last.Pid == session.Pid)
            {
                last.Add(session);
            }
            else
            {
                launches.Add(new PlayTimeLaunch(session));
            }
        }
        return launches;
    }


    /// <summary>
    /// 这次启动是否正在记录。
    /// </summary>
    /// <param name="recordingPids">有记录进程在记录的游戏进程 ID。</param>
    /// <param name="now">当前时间，Unix 毫秒时间戳。</param>
    public bool IsRecording(HashSet<int> recordingPids, long now)
    {
        // 进程 ID 会被复用，以前没有正常结束的启动可能碰巧相同，要再看心跳是不是刚写的
        return Interruption && now - End <= MaxHeartbeatAge && recordingPids.Contains(Pid);
    }


    private void Add(PlayTimeStats session)
    {
        End = session.EndTime;
        Span += session.EndTime - session.StartTime;
        Interruption = session.Interruption;
        DateOnly last = GetDay(session.EndTime);
        for (DateOnly day = GetDay(session.StartTime); day <= last; day = day.AddDays(1))
        {
            Days.Add(day);
        }
    }


    private static DateOnly GetDay(long timeStamp)
    {
        return DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(timeStamp).LocalDateTime);
    }

}

using Dapper;
using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Starward.Features.PlayTime;

// 每次游戏的硬件数据，与时长一样按归一化后的区服存取，由 PlayTimeHardwareRecorder 写入。
internal sealed partial class PlayTimeStatsService
{

    /// <summary>
    /// 取一个游戏全部的硬件数据。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <returns>以游戏进程的启动时间（Unix 毫秒时间戳）为键，与该次启动第一段会话的开始时间相同。</returns>
    public Dictionary<long, PlayTimeHardware> GetHardware(GameBiz biz)
    {
        var result = new Dictionary<long, PlayTimeHardware>();
        try
        {
            using var dapper = DatabaseService.CreateConnection();
            foreach ((long startTime, string value) in dapper.Query<(long, string)>("SELECT StartTime, Value FROM PlayTimeHardware WHERE GameBiz = @biz;", new { biz = NormalizeBiz(biz).ToString() }))
            {
                if (Deserialize(value) is PlayTimeHardware hardware)
                {
                    result[startTime] = hardware;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get hardware data: GameBiz {biz}", biz);
        }
        return result;
    }


    /// <summary>
    /// 取一次游戏的硬件数据。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="pid">游戏进程 ID。</param>
    /// <param name="startTime">游戏进程启动时间，Unix 毫秒时间戳。</param>
    /// <returns>还没有记录时为 null。</returns>
    public PlayTimeHardware? GetHardware(GameBiz biz, int pid, long startTime)
    {
        using var dapper = DatabaseService.CreateConnection();
        string? value = dapper.QueryFirstOrDefault<string>(
            "SELECT Value FROM PlayTimeHardware WHERE GameBiz = @biz AND StartTime = @startTime AND Pid = @pid;",
            new { biz = NormalizeBiz(biz).ToString(), startTime, pid });
        return value is null ? null : Deserialize(value);
    }


    /// <summary>
    /// 保存一次游戏的硬件数据，覆盖这次游戏之前存的。
    /// </summary>
    /// <param name="biz">游戏区服。</param>
    /// <param name="pid">游戏进程 ID。</param>
    /// <param name="startTime">游戏进程启动时间，Unix 毫秒时间戳。</param>
    /// <param name="hardware">从游戏启动到现在的累计。</param>
    public void SaveHardware(GameBiz biz, int pid, long startTime, PlayTimeHardware hardware)
    {
        using var dapper = DatabaseService.CreateConnection();
        dapper.Execute(
            "INSERT OR REPLACE INTO PlayTimeHardware (GameBiz, StartTime, Pid, Value) VALUES (@biz, @startTime, @pid, @value);",
            new { biz = NormalizeBiz(biz).ToString(), startTime, pid, value = JsonSerializer.Serialize(hardware, PlayTimeHardwareJsonContext.Default.PlayTimeHardware) });
    }


    /// <summary>解析一条记录，内容损坏时返回 null，不影响其他记录。</summary>
    private PlayTimeHardware? Deserialize(string value)
    {
        try
        {
            return JsonSerializer.Deserialize(value, PlayTimeHardwareJsonContext.Default.PlayTimeHardware);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Deserialize hardware data");
            return null;
        }
    }

}

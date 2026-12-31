using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.GameRecord;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Features.GameRecord.ActivityCalendar;

[JsonSerializable(typeof(ActivityReminderOptions))]
[JsonSerializable(typeof(List<ActivityReminderReceipt>))]
internal partial class ActivityReminderJsonContext : JsonSerializerContext;

/// <summary>按战绩角色读写提醒选项和本机已发送记录。</summary>
internal static class ActivityReminderStore
{
    private static readonly object Gate = new();

    /// <summary>角色设置键后缀。B 服角色和战绩页一样使用国服的 GameBiz。</summary>
    /// <param name="role">战绩角色。</param>
    /// <returns>游戏区服与角色 UID 的组合。</returns>
    public static string RoleKey(GameRecordRole role) => $"{role.GameBiz}_{role.Uid}";


    /// <summary>读取当前账号的设置，去掉该游戏没有的类别。</summary>
    /// <param name="role">战绩角色。</param>
    /// <returns>未配置的账号默认关闭所有类别。</returns>
    public static ActivityReminderOptions Load(GameRecordRole role)
    {
        var options = LoadSaved(role);
        return options with { Categories = options.Categories & ActivityReminderRules.SupportedCategories(role.GameBiz) };
    }


    /// <summary>读取保存的设置，首次打开时保留旧菜单中的选择。</summary>
    /// <param name="role">战绩角色。</param>
    /// <returns>有效范围内的设置，可能含该游戏没有的类别。</returns>
    private static ActivityReminderOptions LoadSaved(GameRecordRole role)
    {
        string key = RoleKey(role);
        string? json = AppConfig.GetValue<string>(null, $"calendar_notify_{key}");
        if (string.IsNullOrEmpty(json))
        {
            return ActivityReminderOptions.FromLegacy(AppConfig.GetValue(0, $"calendar_notify_event_{key}"),
                AppConfig.GetValue(0, $"calendar_notify_challenge_{key}"));
        }
        try
        {
            return JsonSerializer.Deserialize(json, ActivityReminderJsonContext.Default.ActivityReminderOptions).Normalize();
        }
        catch (JsonException ex)
        {
            AppConfig.GetLogger<ActivityReminderOptions>().LogWarning(ex, "Read activity reminder options");
            return new(ActivityReminderCategory.None);
        }
    }


    /// <summary>整组写入当前账号的配置，避免后台在勾选多项时读到一半。</summary>
    /// <param name="role">战绩角色。</param>
    /// <param name="options">该账号的订阅和提前天数。</param>
    public static void Save(GameRecordRole role, ActivityReminderOptions options)
    {
        lock (Gate)
        {
            string key = RoleKey(role);
            if (options.Daily)
            {
                // 旧版记录没有发送时间。首次开启每日提醒时从现在起算，避免刚改设置就重复提醒。
                var history = Read(role.GameBiz, role.Uid);
                if (history.Any(x => x.SentAt == 0))
                {
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    history = history.Select(x => x.SentAt == 0 ? x with { SentAt = now } : x).ToList();
                    AppConfig.SetValue(JsonSerializer.Serialize(history, ActivityReminderJsonContext.Default.ListActivityReminderReceipt), $"calendar_sent_{key}");
                }
            }
            AppConfig.SetValue(JsonSerializer.Serialize(options.Normalize(), ActivityReminderJsonContext.Default.ActivityReminderOptions), $"calendar_notify_{key}");
        }
    }


    /// <summary>读取角色尚未过期的发送记录，供启动时验证通知操作和页面定位。</summary>
    /// <param name="biz">战绩区服。</param>
    /// <param name="uid">角色 UID。</param>
    /// <returns>有效发送记录。</returns>
    public static List<ActivityReminderReceipt> Read(GameBiz biz, long uid)
    {
        lock (Gate)
        {
            string? json = AppConfig.GetValue<string>(null, $"calendar_sent_{biz}_{uid}");
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var entries = JsonSerializer.Deserialize(json, ActivityReminderJsonContext.Default.ListActivityReminderReceipt);
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    return entries?.Where(x => x is not null && !string.IsNullOrWhiteSpace(x.Key) && x.End > now).ToList() ?? [];
                }
                catch (JsonException ex)
                {
                    AppConfig.GetLogger<ActivityReminderReceipt>().LogWarning(ex, "Read activity notification state");
                }
            }
            return [];
        }
    }


    /// <summary>发送前保留批次，发送失败仅回滚对应批次，避免异步失败覆盖后发的通知。</summary>
    /// <param name="biz">战绩区服。</param>
    /// <param name="uid">角色 UID。</param>
    /// <param name="batch">通知批次。</param>
    /// <param name="items">本次提醒项目；为空表示撤销批次。</param>
    public static void SetBatch(GameBiz biz, long uid, Guid batch, List<CalendarEntry>? items)
    {
        lock (Gate)
        {
            var state = Read(biz, uid);
            state.RemoveAll(x => x.Batch == batch);
            if (items is not null)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                state.AddRange(items.Select(x => new ActivityReminderReceipt(x.Key, x.End, batch, now)));
            }
            AppConfig.SetValue(JsonSerializer.Serialize(state, ActivityReminderJsonContext.Default.ListActivityReminderReceipt), $"calendar_sent_{biz}_{uid}");
        }
    }
}

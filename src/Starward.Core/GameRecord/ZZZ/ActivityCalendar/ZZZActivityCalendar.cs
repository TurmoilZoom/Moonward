using Starward.Core.JsonConverter;
using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.ZZZ.ActivityCalendar;


/// <summary>
/// 绝区零活动日历 <c>event/game_record_zzz/api/zzz/activity_calendar</c>：「日常」页的活动列表。
/// </summary>
/// <remarks>
/// 2026-12-06 抓包米游社 2.112.0（战绩 H5 v3.4.0）。时间戳是数字秒；
/// <c>left_*_ts</c> 是服务端算好的剩余秒数，页面按起止时间自己算，不读。
/// </remarks>
public class ZZZActivityCalendar
{

    [JsonPropertyName("activity_list")]
    public List<ZZZCalendarActivity> ActivityList { get; set; } = [];

}



/// <summary>
/// 活动。
/// </summary>
public class ZZZCalendarActivity
{

    [JsonPropertyName("activity_id")]
    public int ActivityId { get; set; }

    /// <summary>STATE_IN_PROGRESS / STATE_NOT_START。</summary>
    [JsonPropertyName("state")]
    public string State { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>活动可得菲林总数（字段名虽是 monochrome，官方页显示的是菲林图标）。</summary>
    [JsonPropertyName("monochrome_cnt")]
    public int MonochromeCnt { get; set; }

    /// <summary>已领取的菲林。</summary>
    [JsonPropertyName("monochrome_got_cnt")]
    public int? MonochromeGotCnt { get; set; }

    /// <summary>可选的活动完成标记。仅有菲林统计的响应没有此字段。</summary>
    [JsonPropertyName("is_finished")]
    public bool? IsFinished { get; set; }

    /// <summary>仅在接口明确列出奖励时识别母带，不能通过活动名称推断奖励。</summary>
    [JsonPropertyName("reward_list")]
    public List<ZZZCalendarReward>? RewardList { get; set; }

    [JsonPropertyName("start_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long StartTs { get; set; }

    [JsonPropertyName("end_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long EndTs { get; set; }

}



/// <summary>
/// 活动的可选物品奖励。已领取数量缺失时不能视作零。
/// </summary>
public class ZZZCalendarReward
{
    [JsonPropertyName("item_id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int ItemId { get; set; }

    [JsonPropertyName("num")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Num { get; set; }

    [JsonPropertyName("got_num")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int? GotNum { get; set; }
}


/// <summary>
/// 绝区零调频日历 <c>event/game_record_zzz/api/zzz/gacha_calendar</c>：本版本独家频段与音擎频段（含未开启的下半）。
/// </summary>
public class ZZZGachaCalendar
{

    [JsonPropertyName("avatar_gacha_schedule_list")]
    public List<ZZZGachaSchedule> AvatarGachaScheduleList { get; set; } = [];

    [JsonPropertyName("weapon_gacha_schedule_list")]
    public List<ZZZGachaSchedule> WeaponGachaScheduleList { get; set; } = [];

}



/// <summary>
/// 一期频段。
/// </summary>
public class ZZZGachaSchedule
{

    /// <summary>GACHA_TYPE_CHARACTER_UP / GACHA_TYPE_WEAPON_UP。</summary>
    [JsonPropertyName("gacha_type")]
    public string GachaType { get; set; } = "";

    /// <summary>GACHA_STATE_IN_PROGRESS / GACHA_STATE_NOT_START。</summary>
    [JsonPropertyName("gacha_state")]
    public string GachaState { get; set; } = "";

    [JsonPropertyName("start_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long StartTs { get; set; }

    [JsonPropertyName("end_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long EndTs { get; set; }

    /// <summary>版本，跨版本的频段为「3.4~3.5」。</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("avatar_list")]
    public List<ZZZGachaScheduleAvatar> AvatarList { get; set; } = [];

    [JsonPropertyName("weapon_list")]
    public List<ZZZGachaScheduleWeapon> WeaponList { get; set; } = [];

}



/// <summary>
/// 频段里的代理人。
/// </summary>
public class ZZZGachaScheduleAvatar
{

    [JsonPropertyName("avatar_id")]
    public int AvatarId { get; set; }

    [JsonPropertyName("avatar_name")]
    public string AvatarName { get; set; } = "";

    [JsonPropertyName("full_name")]
    public string FullName { get; set; } = "";

    /// <summary>S / A。</summary>
    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = "";

    /// <summary>竖版方形头像（自带底色）。</summary>
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

}



/// <summary>
/// 频段里的音擎。接口不给音擎名，只有效果标题。
/// </summary>
public class ZZZGachaScheduleWeapon
{

    [JsonPropertyName("weapon_id")]
    public int WeaponId { get; set; }

    /// <summary>S / A。</summary>
    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = "";

    /// <summary>透明底图标。</summary>
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    /// <summary>音擎效果标题（不是音擎名）。</summary>
    [JsonPropertyName("talent_title")]
    public string TalentTitle { get; set; } = "";

}

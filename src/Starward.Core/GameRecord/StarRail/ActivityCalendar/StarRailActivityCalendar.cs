using Starward.Core.JsonConverter;
using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.StarRail.ActivityCalendar;


/// <summary>
/// 星穹铁道活动日历 <c>game_record/app/hkrpg/api/get_act_calender</c>（官方拼写 calender）：跃迁、活动与挑战。
/// </summary>
/// <remarks>
/// 2026-12-06 抓包米游社 2.112.0（战绩 H5 v4.7.3）。数值大多写成字符串，时间在 <c>time_info</c> 里。
/// </remarks>
public class StarRailActivityCalendar
{

    /// <summary>角色活动跃迁。</summary>
    [JsonPropertyName("avatar_card_pool_list")]
    public List<StarRailCalendarCardPool> AvatarCardPoolList { get; set; } = [];

    /// <summary>光锥活动跃迁。</summary>
    [JsonPropertyName("equip_card_pool_list")]
    public List<StarRailCalendarCardPool> EquipCardPoolList { get; set; } = [];

    [JsonPropertyName("act_list")]
    public List<StarRailCalendarActivity> ActList { get; set; } = [];

    /// <summary>忘却之庭、虚构叙事、末日幻影、异相仲裁等挑战。</summary>
    [JsonPropertyName("challenge_list")]
    public List<StarRailCalendarChallenge> ChallengeList { get; set; } = [];

    [JsonPropertyName("cur_game_version")]
    public string CurGameVersion { get; set; } = "";

}



/// <summary>
/// 起止时间（秒级时间戳，字符串）。长期活动两个时间戳为空。
/// </summary>
public class StarRailCalendarTimeInfo
{

    [JsonPropertyName("start_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long StartTs { get; set; }

    [JsonPropertyName("end_ts")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long EndTs { get; set; }

}



/// <summary>
/// 跃迁卡池。
/// </summary>
public class StarRailCalendarCardPool
{

    [JsonPropertyName("id")]
    [JsonConverter(typeof(JsonPrimitiveStringConverter))]
    public string Id { get; set; } = "";

    /// <summary>卡池名，如「愚戏众星」。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>CardPoolRole / CardPoolEquipment。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("avatar_list")]
    public List<StarRailCalendarPoolItem> AvatarList { get; set; } = [];

    [JsonPropertyName("equip_list")]
    public List<StarRailCalendarPoolItem> EquipList { get; set; } = [];

    [JsonPropertyName("time_info")]
    public StarRailCalendarTimeInfo? TimeInfo { get; set; }

}



/// <summary>
/// 卡池里的角色或光锥：角色图标字段是 <c>icon_url</c>，光锥是 <c>item_url</c>。
/// </summary>
public class StarRailCalendarPoolItem
{

    [JsonPropertyName("item_id")]
    [JsonConverter(typeof(JsonPrimitiveStringConverter))]
    public string ItemId { get; set; } = "";

    [JsonPropertyName("item_name")]
    public string ItemName { get; set; } = "";

    /// <summary>角色头像。</summary>
    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; set; }

    /// <summary>光锥图标。</summary>
    [JsonPropertyName("item_url")]
    public string? ItemUrl { get; set; }

    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(LenientInt32JsonConverter))]
    public int Rarity { get; set; }

}



/// <summary>
/// 活动。
/// </summary>
public class StarRailCalendarActivity
{

    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>ActivityTypeDouble / ActivityTypeSign / ActivityTypeOther / ActivityTypeGridFight 等。</summary>
    [JsonPropertyName("act_type")]
    public string ActType { get; set; } = "";

    /// <summary>如 DoubleRewardActStatusProgress、DoubleRewardActStatusUnopened、SignStatusUnSignedToday、OtherActStatusUnFinish。</summary>
    [JsonPropertyName("act_status")]
    public string ActStatus { get; set; } = "";

    [JsonPropertyName("total_progress")]
    public int TotalProgress { get; set; }

    [JsonPropertyName("current_progress")]
    public int CurrentProgress { get; set; }

    [JsonPropertyName("time_info")]
    public StarRailCalendarTimeInfo? TimeInfo { get; set; }

    [JsonPropertyName("panel_desc")]
    public string PanelDesc { get; set; } = "";

    /// <summary>攻略链接，多数为空。</summary>
    [JsonPropertyName("strategy")]
    public string Strategy { get; set; } = "";

    /// <summary>全部奖励（详情里展示）；双倍奖励类活动没有。</summary>
    [JsonPropertyName("reward_list")]
    public List<StarRailCalendarReward> RewardList { get; set; } = [];

    /// <summary>行上展示的主要奖励；没有时 item_id 为 0。</summary>
    [JsonPropertyName("special_reward")]
    public StarRailCalendarReward? SpecialReward { get; set; }

    [JsonPropertyName("all_finished")]
    public bool? AllFinished { get; set; }

    /// <summary>服务端拼好的状态文案（已本地化），如「剩余次数12/12」「未签到」「未完成」「未开启」。</summary>
    [JsonPropertyName("show_text")]
    public string ShowText { get; set; } = "";

    /// <summary>ActTimeTypeDefault；ActTimeTypeLong 为长期活动（无起止时间）。</summary>
    [JsonPropertyName("act_time_type")]
    public string ActTimeType { get; set; } = "";

}



/// <summary>
/// 挑战（忘却之庭、虚构叙事、末日幻影、异相仲裁）。
/// </summary>
public class StarRailCalendarChallenge
{

    [JsonPropertyName("group_id")]
    public int GroupId { get; set; }

    [JsonPropertyName("name_mi18n")]
    public string Name { get; set; } = "";

    /// <summary>ChallengeTypeChasm / ChallengeTypeStory / ChallengeTypeBoss / ChallengeTypePeak。</summary>
    [JsonPropertyName("challenge_type")]
    public string ChallengeType { get; set; } = "";

    [JsonPropertyName("total_progress")]
    public int TotalProgress { get; set; }

    [JsonPropertyName("current_progress")]
    public int CurrentProgress { get; set; }

    /// <summary>challengeStatusInProgress / challengeStatusUnopened。</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("time_info")]
    public StarRailCalendarTimeInfo? TimeInfo { get; set; }

    /// <summary>全部奖励（详情里展示）。</summary>
    [JsonPropertyName("reward_list")]
    public List<StarRailCalendarReward> RewardList { get; set; } = [];

    /// <summary>异相仲裁为 null。</summary>
    [JsonPropertyName("special_reward")]
    public StarRailCalendarReward? SpecialReward { get; set; }

    /// <summary>服务端拼好的进度文案，如「0/12」「未开启」。</summary>
    [JsonPropertyName("show_text")]
    public string ShowText { get; set; } = "";

}



/// <summary>
/// 奖励。
/// </summary>
public class StarRailCalendarReward
{

    [JsonPropertyName("item_id")]
    public int ItemId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("num")]
    public int Num { get; set; }

    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(LenientInt32JsonConverter))]
    public int Rarity { get; set; }

}

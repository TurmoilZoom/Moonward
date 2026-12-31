using Starward.Core.JsonConverter;
using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.Genshin.ActivityCalendar;


/// <summary>
/// 原神活动日历 <c>game_record/app/genshin/api/act_calendar</c>（POST）：活动祈愿与活动一览。
/// </summary>
/// <remarks>
/// 2026-12-06 抓包米游社 2.112.0（战绩 H5 v7.2.2-gr-cn）。时间戳为字符串秒；
/// 另有 <c>selected_*</c> 列表是首页卡片挑出来的子集，与完整列表重复，不读。
/// </remarks>
public class GenshinActivityCalendar
{

    /// <summary>角色活动祈愿（可能有两个池）。</summary>
    [JsonPropertyName("avatar_card_pool_list")]
    public List<GenshinCalendarCardPool> AvatarCardPoolList { get; set; } = [];

    /// <summary>武器活动祈愿。</summary>
    [JsonPropertyName("weapon_card_pool_list")]
    public List<GenshinCalendarCardPool> WeaponCardPoolList { get; set; } = [];

    /// <summary>集录祈愿 / 溯光祈愿（角色与武器混合）。</summary>
    [JsonPropertyName("mixed_card_pool_list")]
    public List<GenshinCalendarCardPool> MixedCardPoolList { get; set; } = [];

    /// <summary>限时活动（含幽境危战、地脉移涌等）。</summary>
    [JsonPropertyName("act_list")]
    public List<GenshinCalendarActivity> ActList { get; set; } = [];

    /// <summary>常驻挑战：幻想真境剧诗、深境螺旋。</summary>
    [JsonPropertyName("fixed_act_list")]
    public List<GenshinCalendarActivity> FixedActList { get; set; } = [];

}



/// <summary>
/// 活动日历请求体；DS 签名按此 JSON 原文计算。
/// </summary>
public class GenshinActivityCalendarRequest
{

    [JsonPropertyName("role_id")]
    public string RoleId { get; set; } = "";

    [JsonPropertyName("server")]
    public string Server { get; set; } = "";

}



/// <summary>
/// 祈愿卡池。
/// </summary>
public class GenshinCalendarCardPool
{

    [JsonPropertyName("pool_id")]
    public int PoolId { get; set; }

    /// <summary>版本号，如 7.2。</summary>
    [JsonPropertyName("version_name")]
    public string VersionName { get; set; } = "";

    /// <summary>卡池名，如「角色活动祈愿 - 2」。</summary>
    [JsonPropertyName("pool_name")]
    public string PoolName { get; set; } = "";

    /// <summary>1 角色，2 武器，3 集录。</summary>
    [JsonPropertyName("pool_type")]
    public int PoolType { get; set; }

    [JsonPropertyName("avatars")]
    public List<GenshinCalendarAvatar> Avatars { get; set; } = [];

    [JsonPropertyName("weapon")]
    public List<GenshinCalendarWeapon> Weapon { get; set; } = [];

    [JsonPropertyName("start_timestamp")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long StartTimestamp { get; set; }

    [JsonPropertyName("end_timestamp")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long EndTimestamp { get; set; }

    /// <summary>抓包只见到 2（进行中）。</summary>
    [JsonPropertyName("pool_status")]
    public int PoolStatus { get; set; }

}



/// <summary>
/// 卡池里的角色。
/// </summary>
public class GenshinCalendarAvatar
{

    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>元素英文名，如 Geo。</summary>
    [JsonPropertyName("element")]
    public string Element { get; set; } = "";

    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(LenientInt32JsonConverter))]
    public int Rarity { get; set; }

    /// <summary>不在页面上显示的角色（抓包均为 false，语义按字面理解）。</summary>
    [JsonPropertyName("is_invisible")]
    public bool IsInvisible { get; set; }

}



/// <summary>
/// 卡池里的武器。
/// </summary>
public class GenshinCalendarWeapon
{

    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(LenientInt32JsonConverter))]
    public int Rarity { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

}



/// <summary>
/// 活动或常驻挑战。
/// </summary>
public class GenshinCalendarActivity
{

    /// <summary>活动 Id；常驻挑战为 0。</summary>
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    /// <summary>ActTypeOther / ActTypeHardChallenge / ActTypeDouble / ActTypeRoleCombat / ActTypeTower。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    /// <summary>未开启且时间未定时为 0。</summary>
    [JsonPropertyName("start_timestamp")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long StartTimestamp { get; set; }

    [JsonPropertyName("end_timestamp")]
    [JsonConverter(typeof(LenientInt64JsonConverter))]
    public long EndTimestamp { get; set; }

    [JsonPropertyName("desc")]
    public string Desc { get; set; } = "";

    /// <summary>1 未开启（地脉移涌这类时间未定的为 1），2 进行中。</summary>
    [JsonPropertyName("status")]
    public int Status { get; set; }

    /// <summary>攻略链接（深境螺旋、幻想真境剧诗有），其余为空。</summary>
    [JsonPropertyName("strategy")]
    public string Strategy { get; set; } = "";

    [JsonPropertyName("reward_list")]
    public List<GenshinCalendarReward> RewardList { get; set; } = [];

    [JsonPropertyName("is_finished")]
    public bool? IsFinished { get; set; }

    /// <summary>双倍掉落类活动（地脉移涌）的剩余次数。</summary>
    [JsonPropertyName("double_detail")]
    public GenshinCalendarDoubleDetail? DoubleDetail { get; set; }

    /// <summary>深境螺旋的星数。</summary>
    [JsonPropertyName("tower_detail")]
    public GenshinCalendarTowerDetail? TowerDetail { get; set; }

}



/// <summary>
/// 活动奖励。
/// </summary>
public class GenshinCalendarReward
{

    [JsonPropertyName("item_id")]
    public int ItemId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("num")]
    public int Num { get; set; }

    /// <summary>接口里是字符串，如 "5"。</summary>
    [JsonPropertyName("rarity")]
    [JsonConverter(typeof(LenientInt32JsonConverter))]
    public int Rarity { get; set; }

    /// <summary>官方页在活动行上展示的那一项（通常是原石）。</summary>
    [JsonPropertyName("homepage_show")]
    public bool HomepageShow { get; set; }

}



/// <summary>
/// 双倍掉落剩余次数。
/// </summary>
public class GenshinCalendarDoubleDetail
{

    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("left")]
    public int Left { get; set; }

}



/// <summary>
/// 深境螺旋进度。
/// </summary>
public class GenshinCalendarTowerDetail
{

    [JsonPropertyName("is_unlock")]
    public bool IsUnlock { get; set; }

    /// <summary>本期可得最高星数。</summary>
    [JsonPropertyName("max_star")]
    public int MaxStar { get; set; }

    /// <summary>已获得星数。</summary>
    [JsonPropertyName("total_star")]
    public int TotalStar { get; set; }

    [JsonPropertyName("has_data")]
    public bool HasData { get; set; }

}

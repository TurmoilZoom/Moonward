using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.Hyg;

/// <summary>
/// 星布谷地角色基础信息（game_record_hyg role/basicInfo 接口）。
/// </summary>
public class HygRoleBasicInfo
{

    /// <summary>头像地址，同时作为角色列表头像使用。</summary>
    [JsonPropertyName("avatar")]
    public string? Avatar { get; set; }


    /// <summary>角色昵称。</summary>
    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }


    /// <summary>区服标识，如 prod_gf_cn。</summary>
    [JsonPropertyName("region")]
    public string? Region { get; set; }


    /// <summary>等级。</summary>
    [JsonPropertyName("level")]
    public int Level { get; set; }


    /// <summary>星球类型。</summary>
    [JsonPropertyName("galaxy_type")]
    public int GalaxyType { get; set; }


    /// <summary>主岛名称。</summary>
    [JsonPropertyName("main_land_name")]
    public string? MainLandName { get; set; }


    /// <summary>累计入住天数。</summary>
    [JsonPropertyName("cumulative_login_days")]
    public int CumulativeLoginDays { get; set; }


    /// <summary>露卡树等级。</summary>
    [JsonPropertyName("planet_tree_level")]
    public int PlanetTreeLevel { get; set; }


    /// <summary>头像 id。</summary>
    [JsonPropertyName("avatar_id")]
    public int AvatarId { get; set; }


    /// <summary>是否在线。</summary>
    [JsonPropertyName("is_online")]
    public bool IsOnline { get; set; }


    /// <summary>注册时间（Unix 秒）。</summary>
    [JsonPropertyName("register_time")]
    public string? RegisterTime { get; set; }


    /// <summary>最后登录时间（Unix 秒）。</summary>
    [JsonPropertyName("last_login_time")]
    public string? LastLoginTime { get; set; }


    /// <summary>所在星系名称，如「塔法」。</summary>
    [JsonPropertyName("galaxy_name")]
    public string? GalaxyName { get; set; }

}

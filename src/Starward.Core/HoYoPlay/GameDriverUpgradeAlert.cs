using System.Text.Json.Serialization;

namespace Starward.Core.HoYoPlay;

/// <summary>
/// 显卡驱动升级提醒（getDriverUpgradeAlerts）。
/// 服务端按游戏、显卡型号与驱动版本区间下发，2026-12 实测只有绝区零配置了规则、只针对 NVIDIA 显卡。
/// </summary>
public class GameDriverUpgradeAlert
{

    [JsonPropertyName("game")]
    public GameId GameId { get; set; }


    /// <summary>
    /// 命中规则的显卡名称，与请求里 <see cref="GPUInfo.Name"/> 相同
    /// </summary>
    [JsonPropertyName("gpu_name")]
    public string GpuName { get; set; }


    /// <summary>
    /// 建议升级到的驱动版本（Windows 驱动版本格式，如 32.0.15.9186）
    /// </summary>
    [JsonPropertyName("target_version")]
    public string TargetVersion { get; set; }


    /// <summary>
    /// 受影响的图形 API，<see cref="DriverUpgradeDXScope"/>
    /// </summary>
    [JsonPropertyName("dx_scope")]
    public List<string>? DXScope { get; set; }


    /// <summary>
    /// 提醒方式，目前只见过 DRIVER_UPGRADE_ALERT_TYPE_PROMPT（建议升级）
    /// </summary>
    [JsonPropertyName("alert_type")]
    public string AlertType { get; set; }


    /// <summary>
    /// 驱动下载页
    /// </summary>
    [JsonPropertyName("redirect_url")]
    public string RedirectUrl { get; set; }


    /// <summary>
    /// 当前驱动版本，与请求里 <see cref="GPUInfo.DriverVersion"/> 相同
    /// </summary>
    [JsonPropertyName("current_driver_version")]
    public string CurrentDriverVersion { get; set; }

}



/// <summary>
/// <see cref="GameDriverUpgradeAlert.DXScope"/> 的取值
/// </summary>
public abstract class DriverUpgradeDXScope
{

    public const string DRIVER_UPGRADE_DX_SCOPE_DX12 = "DRIVER_UPGRADE_DX_SCOPE_DX12";

}



/// <summary>
/// 获取显卡驱动升级提醒的请求参数
/// </summary>
public class GetDriverUpgradeAlertsRequest
{

    [JsonPropertyName("launcher_id")]
    public string LauncherId { get; set; }


    [JsonPropertyName("game_ids")]
    public List<string> GameIds { get; set; }


    [JsonPropertyName("gpu_info")]
    public List<GPUInfo> GPUInfo { get; set; }

}



/// <summary>
/// 获取显卡驱动升级提醒的响应数据
/// </summary>
internal class GetDriverUpgradeAlertsResponse
{

    [JsonPropertyName("driver_upgrade_alerts")]
    public List<GameDriverUpgradeAlert>? DriverUpgradeAlerts { get; set; }

}

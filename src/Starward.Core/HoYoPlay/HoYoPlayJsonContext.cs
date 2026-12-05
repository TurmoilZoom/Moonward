using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Starward.Core.HoYoPlay;


[JsonSerializable(typeof(miHoYoApiWrapper<JsonNode>))]
[JsonSerializable(typeof(List<GameInfo>))]
[JsonSerializable(typeof(List<GameBackgroundInfo>))]
[JsonSerializable(typeof(GameContent))]
[JsonSerializable(typeof(List<GamePackage>))]
[JsonSerializable(typeof(List<GameChannelSDK>))]
[JsonSerializable(typeof(List<GameDeprecatedFileConfig>))]
[JsonSerializable(typeof(List<GameConfig>))]
[JsonSerializable(typeof(List<GameBranch>))]
[JsonSerializable(typeof(List<GameScanInfo>))]
[JsonSerializable(typeof(List<WPFPackageInfo>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameSophonChunkBuild>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameSophonPatchBuild>))]
[JsonSerializable(typeof(GetDXConfigsRequest))]
[JsonSerializable(typeof(miHoYoApiWrapper<GetDXConfigsResponse>))]
[JsonSerializable(typeof(GetDriverUpgradeAlertsRequest))]
[JsonSerializable(typeof(miHoYoApiWrapper<GetDriverUpgradeAlertsResponse>))]
[JsonSerializable(typeof(miHoYoApiWrapper<GameReservationContent>))]
[JsonSerializable(typeof(List<GamePluginRelease>))]
[JsonSerializable(typeof(List<GamePluginValidationFile>))]

internal partial class HoYoPlayJsonContext : JsonSerializerContext
{

}

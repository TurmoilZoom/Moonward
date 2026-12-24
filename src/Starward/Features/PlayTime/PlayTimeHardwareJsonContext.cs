using System.Text.Json.Serialization;

namespace Starward.Features.PlayTime;

[JsonSerializable(typeof(PlayTimeHardware))]
internal partial class PlayTimeHardwareJsonContext : JsonSerializerContext;

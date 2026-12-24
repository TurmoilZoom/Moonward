using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Starward.Features.CustomGame;

[JsonSerializable(typeof(List<CustomGameInfo>))]
[JsonSerializable(typeof(BackgroundLinks))]
internal partial class CustomGameJsonContext : JsonSerializerContext;

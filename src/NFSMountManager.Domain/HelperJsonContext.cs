using System.Text.Json;
using System.Text.Json.Serialization;

namespace NFSMountManager.Domain;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(HelperRequest))]
[JsonSerializable(typeof(HelperResponse))]
public partial class HelperJsonContext : JsonSerializerContext;

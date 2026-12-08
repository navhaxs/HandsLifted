using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HandsLiftedApp.Portal;

/// <summary>
/// Source-generated serialisation for the contract: no reflection (which trimming disables in the WASM build). camelCase
/// property names, enums as their names, nulls omitted. Unknown properties in incoming JSON are ignored, so an older client
/// tolerates fields added by a newer server.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RecordMeta))]
[JsonSerializable(typeof(MediaRef))]
[JsonSerializable(typeof(FontRecord))]
[JsonSerializable(typeof(SlotRecord))]
[JsonSerializable(typeof(SlotMediaItem))]
[JsonSerializable(typeof(PlanRecord))]
[JsonSerializable(typeof(StanzaRecord))]
[JsonSerializable(typeof(SongRecord))]
[JsonSerializable(typeof(ThemeRecord))]
[JsonSerializable(typeof(RecordEnvelope))]
[JsonSerializable(typeof(PullRequest))]
[JsonSerializable(typeof(PullResponse))]
[JsonSerializable(typeof(PushRequest))]
[JsonSerializable(typeof(PushResult))]
public partial class PortalJsonContext : JsonSerializerContext
{
}

public static class PortalJson
{
    public static string Serialize<T>(T value) where T : notnull => JsonSerializer.Serialize(value, Info<T>());

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize(json, Info<T>());

    private static JsonTypeInfo<T> Info<T>() =>
        PortalJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
        ?? throw new InvalidOperationException($"{typeof(T).Name} is not registered in PortalJsonContext.");
}

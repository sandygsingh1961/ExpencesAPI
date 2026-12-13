using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoreAPI.Application.Common;

/// <summary>JSON we stored ourselves (already validated), written to the response as-is without a parse/serialize round trip.</summary>
[JsonConverter(typeof(RawJsonConverter))]
public readonly record struct RawJson(string Value);

public sealed class RawJsonConverter : JsonConverter<RawJson>
{
    public override RawJson Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        new(JsonDocument.ParseValue(ref reader).RootElement.GetRawText());

    public override void Write(Utf8JsonWriter writer, RawJson value, JsonSerializerOptions options) =>
        writer.WriteRawValue(string.IsNullOrEmpty(value.Value) ? "null" : value.Value);
}

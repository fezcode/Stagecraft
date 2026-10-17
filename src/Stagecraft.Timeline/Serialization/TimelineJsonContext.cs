using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Timeline.Serialization;

public static class TimelineJsonContext
{
    public static JsonSerializerOptions EventLineOptions { get; } = new()
    {
        // Other tools may write events.jsonl with "type" anywhere in the object.
        AllowOutOfOrderMetadataProperties = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static JsonSerializerOptions PrettyOptions { get; } = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

using System.Text.Json.Serialization;

namespace Stagecraft.Timeline;

/// <summary>UI element metadata recorded in <c>target.resolved</c> events and <c>resolved.json</c> (spec 02 §6.3–6.4).</summary>
public sealed record ElementMetadata(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("class")] string? Class,
    [property: JsonPropertyName("runtimeId")] string? RuntimeId = null);

/// <summary>An entry in <c>resolved.json</c> (spec 02 §6.4).</summary>
public sealed record ResolvedTargetRecord
{
    [JsonPropertyName("step")]
    public required string Step { get; init; }

    [JsonPropertyName("selector")]
    public required string Selector { get; init; }

    [JsonPropertyName("at")]
    public required double At { get; init; }

    [JsonPropertyName("retries")]
    public int Retries { get; init; }

    [JsonPropertyName("element")]
    public ElementMetadata? Element { get; init; }

    [JsonPropertyName("rectScreen")]
    public IReadOnlyList<int>? RectScreen { get; init; }

    [JsonPropertyName("rectCapture")]
    public IReadOnlyList<int>? RectCapture { get; init; }

    [JsonPropertyName("point")]
    public required IReadOnlyList<int> Point { get; init; }
}

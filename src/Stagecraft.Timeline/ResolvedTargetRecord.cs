using System.Text.Json.Serialization;

namespace Stagecraft.Timeline;

/// <summary>UI element metadata recorded in <c>target.resolved</c> events and <c>resolved.json</c> (spec 02 §6.3–6.4).</summary>
public sealed record ElementMetadata(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("class")] string? Class,
    [property: JsonPropertyName("runtimeId")] string? RuntimeId = null);

/// <summary>The element of a <c>resolved.json</c> entry, with the field names of spec 02 §6.4.</summary>
public sealed record ResolvedElement(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("automationId")] string? AutomationId,
    [property: JsonPropertyName("controlType")] string? ControlType,
    [property: JsonPropertyName("className")] string? ClassName,
    [property: JsonPropertyName("runtimeId")] string? RuntimeId)
{
    public static ResolvedElement From(ElementMetadata element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return new(element.Name, element.Id, element.Type, element.Class, element.RuntimeId);
    }
}

/// <summary>An entry in <c>resolved.json</c> (spec 02 §6.4).</summary>
public sealed record ResolvedTargetRecord
{
    // Element fields follow spec 02 §6.4 (automationId/controlType/className), unlike the short names of the
    // target.resolved event's element (§6.3).
    [JsonPropertyName("step")]
    public required string Step { get; init; }

    [JsonPropertyName("selector")]
    public required string Selector { get; init; }

    [JsonPropertyName("at")]
    public required double At { get; init; }

    [JsonPropertyName("retries")]
    public int Retries { get; init; }

    [JsonPropertyName("element")]
    public ResolvedElement? Element { get; init; }

    [JsonPropertyName("rectScreen")]
    public IReadOnlyList<int>? RectScreen { get; init; }

    [JsonPropertyName("rectCapture")]
    public IReadOnlyList<int>? RectCapture { get; init; }

    [JsonPropertyName("point")]
    public required IReadOnlyList<int> Point { get; init; }
}

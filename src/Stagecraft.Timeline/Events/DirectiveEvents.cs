using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Timeline.Events;

public sealed record TargetResolvedEvent : TakeEvent
{
    [JsonPropertyName("selector")]
    public required string Selector { get; init; }

    [JsonPropertyName("rect")]
    public IReadOnlyList<int>? Rect { get; init; }

    [JsonPropertyName("point")]
    public required IReadOnlyList<int> Point { get; init; }

    [JsonPropertyName("element")]
    public ElementMetadata? Element { get; init; }

    [JsonIgnore]
    public override string EventType => "target.resolved";
}

public sealed record WindowMovedEvent : TakeEvent
{
    [JsonPropertyName("rect")]
    public required IReadOnlyList<int> Rect { get; init; }

    [JsonIgnore]
    public override string EventType => "window.moved";
}

public sealed record DirectiveEvent : TakeEvent
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("args")]
    public IReadOnlyDictionary<string, JsonElement> Args { get; init; } = new Dictionary<string, JsonElement>();

    [JsonPropertyName("duration")]
    public double? Duration { get; init; }

    [JsonPropertyName("rect")]
    public IReadOnlyList<int>? Rect { get; init; }

    [JsonPropertyName("point")]
    public IReadOnlyList<int>? Point { get; init; }

    [JsonIgnore]
    public override string EventType => "directive";
}

public sealed record TrackRectEvent : TakeEvent
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("rect")]
    public required IReadOnlyList<int> Rect { get; init; }

    [JsonIgnore]
    public override string EventType => "track.rect";
}

public sealed record WaitEvent : TakeEvent
{
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    [JsonPropertyName("condition")]
    public string? Condition { get; init; }

    [JsonPropertyName("actual")]
    public required double Actual { get; init; }

    [JsonIgnore]
    public override string EventType => "wait";
}

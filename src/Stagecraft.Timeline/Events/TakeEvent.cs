using System.Text.Json.Serialization;

namespace Stagecraft.Timeline.Events;

/// <summary>Base record for every event line in <c>events.jsonl</c> (spec 02 §6.3).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TakeBeginEvent), "take.begin")]
[JsonDerivedType(typeof(SceneBeginEvent), "scene.begin")]
[JsonDerivedType(typeof(SceneEndEvent), "scene.end")]
[JsonDerivedType(typeof(StepBeginEvent), "step.begin")]
[JsonDerivedType(typeof(StepEndEvent), "step.end")]
[JsonDerivedType(typeof(PointerMoveEvent), "pointer.move")]
[JsonDerivedType(typeof(PointerDownEvent), "pointer.down")]
[JsonDerivedType(typeof(PointerUpEvent), "pointer.up")]
[JsonDerivedType(typeof(PointerWheelEvent), "pointer.wheel")]
[JsonDerivedType(typeof(KeyDownEvent), "key.down")]
[JsonDerivedType(typeof(KeyUpEvent), "key.up")]
[JsonDerivedType(typeof(TextTypedEvent), "text.typed")]
[JsonDerivedType(typeof(TargetResolvedEvent), "target.resolved")]
[JsonDerivedType(typeof(WindowMovedEvent), "window.moved")]
[JsonDerivedType(typeof(DirectiveEvent), "directive")]
[JsonDerivedType(typeof(TrackRectEvent), "track.rect")]
[JsonDerivedType(typeof(WaitEvent), "wait")]
[JsonDerivedType(typeof(LogEvent), "log")]
[JsonDerivedType(typeof(WarningEvent), "warning")]
[JsonDerivedType(typeof(ErrorEvent), "error")]
[JsonDerivedType(typeof(CaptureDropEvent), "capture.drop")]
[JsonDerivedType(typeof(TakeEndEvent), "take.end")]
public abstract record TakeEvent
{
    [JsonPropertyName("t")]
    [JsonPropertyOrder(-10)]
    public required double T { get; init; }

    [JsonPropertyName("step")]
    [JsonPropertyOrder(-5)]
    public string? Step { get; init; }

    [JsonPropertyName("src")]
    [JsonPropertyOrder(-4)]
    public string? Src { get; init; }

    [JsonIgnore]
    public abstract string EventType { get; }
}

public sealed record TakeBeginEvent : TakeEvent
{
    [JsonPropertyName("canvas")]
    public required IReadOnlyList<int> Canvas { get; init; }

    [JsonPropertyName("fps")]
    public required double Fps { get; init; }

    [JsonIgnore]
    public override string EventType => "take.begin";
}

public sealed record SceneBeginEvent : TakeEvent
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("index")]
    public required int Index { get; init; }

    [JsonPropertyName("hidden")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }

    [JsonIgnore]
    public override string EventType => "scene.begin";
}

public sealed record SceneEndEvent : TakeEvent
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("index")]
    public required int Index { get; init; }

    [JsonIgnore]
    public override string EventType => "scene.end";
}

public sealed record StepBeginEvent : TakeEvent
{
    [JsonPropertyName("verb")]
    public required string Verb { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonIgnore]
    public override string EventType => "step.begin";
}

public sealed record StepEndEvent : TakeEvent
{
    [JsonPropertyName("verb")]
    public required string Verb { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("status")]
    public required string Status { get; init; }

    [JsonIgnore]
    public override string EventType => "step.end";
}

public sealed record LogEvent : TakeEvent
{
    [JsonPropertyName("message")]
    public required string Message { get; init; }

    [JsonIgnore]
    public override string EventType => "log";
}

public sealed record WarningEvent : TakeEvent
{
    [JsonPropertyName("code")]
    public required string Code { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }

    [JsonIgnore]
    public override string EventType => "warning";
}

public sealed record ErrorEvent : TakeEvent
{
    [JsonPropertyName("code")]
    public required string Code { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }

    [JsonIgnore]
    public override string EventType => "error";
}

public sealed record CaptureDropEvent : TakeEvent
{
    [JsonPropertyName("count")]
    public required int Count { get; init; }

    [JsonIgnore]
    public override string EventType => "capture.drop";
}

public sealed record TakeEndEvent : TakeEvent
{
    [JsonPropertyName("status")]
    public required TakeStatus Status { get; init; }

    [JsonIgnore]
    public override string EventType => "take.end";
}

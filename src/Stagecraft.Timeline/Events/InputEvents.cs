using System.Text.Json.Serialization;

namespace Stagecraft.Timeline.Events;

public sealed record PointerMoveEvent : TakeEvent
{
    [JsonPropertyName("x")]
    public required int X { get; init; }

    [JsonPropertyName("y")]
    public required int Y { get; init; }

    [JsonPropertyName("sx")]
    public required int Sx { get; init; }

    [JsonPropertyName("sy")]
    public required int Sy { get; init; }

    [JsonIgnore]
    public override string EventType => "pointer.move";
}

public sealed record PointerDownEvent : TakeEvent
{
    [JsonPropertyName("button")]
    public required string Button { get; init; }

    [JsonPropertyName("x")]
    public required int X { get; init; }

    [JsonPropertyName("y")]
    public required int Y { get; init; }

    [JsonPropertyName("sx")]
    public int Sx { get; init; }

    [JsonPropertyName("sy")]
    public int Sy { get; init; }

    [JsonIgnore]
    public override string EventType => "pointer.down";
}

public sealed record PointerUpEvent : TakeEvent
{
    [JsonPropertyName("button")]
    public required string Button { get; init; }

    [JsonPropertyName("x")]
    public required int X { get; init; }

    [JsonPropertyName("y")]
    public required int Y { get; init; }

    [JsonPropertyName("sx")]
    public int Sx { get; init; }

    [JsonPropertyName("sy")]
    public int Sy { get; init; }

    [JsonIgnore]
    public override string EventType => "pointer.up";
}

public sealed record PointerWheelEvent : TakeEvent
{
    [JsonPropertyName("dx")]
    public required int Dx { get; init; }

    [JsonPropertyName("dy")]
    public required int Dy { get; init; }

    [JsonPropertyName("x")]
    public required int X { get; init; }

    [JsonPropertyName("y")]
    public required int Y { get; init; }

    [JsonPropertyName("sx")]
    public int Sx { get; init; }

    [JsonPropertyName("sy")]
    public int Sy { get; init; }

    [JsonIgnore]
    public override string EventType => "pointer.wheel";
}

public sealed record KeyDownEvent : TakeEvent
{
    [JsonPropertyName("key")]
    public required string Key { get; init; }

    [JsonPropertyName("vk")]
    public required int Vk { get; init; }

    [JsonPropertyName("chord")]
    public string? Chord { get; init; }

    [JsonPropertyName("display")]
    public required string Display { get; init; }

    /// <summary><c>show</c> or <c>hide</c> when the statement overrides the keycast setting; null otherwise.</summary>
    [JsonPropertyName("keycast")]
    public string? Keycast { get; init; }

    [JsonIgnore]
    public override string EventType => "key.down";
}

public sealed record KeyUpEvent : TakeEvent
{
    [JsonPropertyName("key")]
    public required string Key { get; init; }

    [JsonPropertyName("vk")]
    public required int Vk { get; init; }

    [JsonPropertyName("chord")]
    public string? Chord { get; init; }

    [JsonPropertyName("display")]
    public required string Display { get; init; }

    /// <summary><c>show</c> or <c>hide</c> when the statement overrides the keycast setting; null otherwise.</summary>
    [JsonPropertyName("keycast")]
    public string? Keycast { get; init; }

    [JsonIgnore]
    public override string EventType => "key.up";
}

public sealed record TextTypedEvent : TakeEvent
{
    [JsonPropertyName("text")]
    public required string Text { get; init; }

    [JsonPropertyName("display")]
    public required string Display { get; init; }

    /// <summary><c>show</c> or <c>hide</c> when the statement overrides the keycast setting; null otherwise.</summary>
    [JsonPropertyName("keycast")]
    public string? Keycast { get; init; }

    [JsonIgnore]
    public override string EventType => "text.typed";
}

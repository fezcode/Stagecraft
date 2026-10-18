using System.Text.Json.Serialization;

namespace Stagecraft.Timeline;

/// <summary>Status of a take in <c>take.json</c> and <c>take.end</c> (spec 02 §6.1–6.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TakeStatus>))]
public enum TakeStatus
{
    [JsonStringEnumMemberName("recording")]
    Recording,

    [JsonStringEnumMemberName("complete")]
    Complete,

    [JsonStringEnumMemberName("failed")]
    Failed,

    [JsonStringEnumMemberName("aborted")]
    Aborted,
}

public sealed record ScriptRef(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("copy")] string Copy = "script.stage");

public sealed record ClockInfo(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("frequency")] long Frequency,
    [property: JsonPropertyName("t0Qpc")] long T0Qpc);

public sealed record VideoInfo(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("fps")] double Fps,
    [property: JsonPropertyName("frames")] int Frames,
    [property: JsonPropertyName("encoder")] string Encoder,
    [property: JsonPropertyName("pixelFormat")] string PixelFormat,
    [property: JsonPropertyName("cursorCaptured")] bool CursorCaptured = false);

public sealed record MonitorInfo(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("device")] string Device,
    [property: JsonPropertyName("rect")] IReadOnlyList<int> Rect,
    [property: JsonPropertyName("dpi")] int Dpi);

public sealed record CaptureInfo(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("hwnd")] string? Hwnd,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("process")] string? Process,
    [property: JsonPropertyName("rectScreen")] IReadOnlyList<int> RectScreen,
    [property: JsonPropertyName("monitor")] MonitorInfo? Monitor);

/// <summary>A target in <c>take.json</c>: exe, file version, PID, window title, class, rect and DPI (spec 02 §5.1).</summary>
public sealed record TargetMetadata(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("exe")] string? Exe,
    [property: JsonPropertyName("fileVersion")] string? FileVersion,
    [property: JsonPropertyName("pid")] int? Pid,
    [property: JsonPropertyName("title")] string? Title = null,
    [property: JsonPropertyName("class")] string? Class = null,
    [property: JsonPropertyName("rect")] IReadOnlyList<int>? Rect = null,
    [property: JsonPropertyName("dpi")] int? Dpi = null);

/// <summary>The <c>take.json</c> manifest (spec 02 §6.2).</summary>
public sealed record TakeManifest
{
    public const string CurrentFormat = "stagecraft.take/1";

    [JsonPropertyName("format")]
    public string Format { get; init; } = CurrentFormat;

    [JsonPropertyName("stagecraftVersion")]
    public required string StagecraftVersion { get; init; }

    [JsonPropertyName("createdUtc")]
    public required string CreatedUtc { get; init; }

    [JsonPropertyName("status")]
    public required TakeStatus Status { get; init; }

    [JsonPropertyName("script")]
    public required ScriptRef Script { get; init; }

    [JsonPropertyName("clock")]
    public required ClockInfo Clock { get; init; }

    [JsonPropertyName("video")]
    public VideoInfo? Video { get; init; }

    [JsonPropertyName("capture")]
    public CaptureInfo? Capture { get; init; }

    [JsonPropertyName("targets")]
    public IReadOnlyList<TargetMetadata> Targets { get; init; } = [];

    [JsonPropertyName("duration")]
    public double Duration { get; init; }

    [JsonPropertyName("seed")]
    public int Seed { get; init; } = 42;

    [JsonPropertyName("audio")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public object? Audio { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

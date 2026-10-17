using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Stagecraft.Render.Timeline;

namespace Stagecraft.Render.Compositor;

public sealed record SensitiveRegionRecord(
    [property: JsonPropertyName("directive")] string Directive,
    [property: JsonPropertyName("startTime")] double StartTime,
    [property: JsonPropertyName("endTime")] double EndTime,
    [property: JsonPropertyName("redacted")] bool Redacted);

public sealed record RenderReport
{
    [JsonPropertyName("takePath")]
    public required string TakePath { get; init; }

    [JsonPropertyName("outputPath")]
    public required string OutputPath { get; init; }

    [JsonPropertyName("preset")]
    public required string Preset { get; init; }

    [JsonPropertyName("theme")]
    public required string Theme { get; init; }

    [JsonPropertyName("canvasWidth")]
    public required int CanvasWidth { get; init; }

    [JsonPropertyName("canvasHeight")]
    public required int CanvasHeight { get; init; }

    [JsonPropertyName("fps")]
    public required double Fps { get; init; }

    [JsonPropertyName("framesRendered")]
    public required int FramesRendered { get; init; }

    [JsonPropertyName("outputDurationSeconds")]
    public required double OutputDurationSeconds { get; init; }

    [JsonPropertyName("sensitiveRegions")]
    public IReadOnlyList<SensitiveRegionRecord> SensitiveRegions { get; init; } = [];

    [JsonPropertyName("lateStepsCount")]
    public int LateStepsCount { get; init; }

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public void SaveJson(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(filePath, JsonSerializer.Serialize(this, JsonOptions) + "\n", new UTF8Encoding(false));
    }

    public static void SaveYouTubeChapters(string filePath, IReadOnlyList<ChapterMark> chapters)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        var sb = new StringBuilder();
        foreach (var ch in chapters)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, ch.OutputTimeSeconds));
            var timeStr = ts.TotalHours >= 1.0 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
            sb.AppendLine($"{timeStr} {ch.Title}");
        }
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
    }
}

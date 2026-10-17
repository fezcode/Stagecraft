using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Render.Compositor;

/// <summary>A redacted or blurred region of the output (spec 03 §10), for privacy review.</summary>
public sealed record SensitiveRegionRecord(
    [property: JsonPropertyName("directive")] string Directive,
    [property: JsonPropertyName("startTime")] double StartTime,
    [property: JsonPropertyName("endTime")] double EndTime,
    [property: JsonPropertyName("redacted")] bool Redacted)
{
    /// <summary>Marked <c>sensitive</c> in the script.</summary>
    [JsonPropertyName("sensitive")]
    public bool Sensitive { get; init; }

    [JsonPropertyName("style")]
    public string? Style { get; init; }

    /// <summary>Rect samples the region followed (1 = static).</summary>
    [JsonPropertyName("trackSamples")]
    public int Samples { get; init; }
}

/// <summary>The render report (spec 03 §11): settings, outputs, timings, sensitive regions and warnings.</summary>
public sealed record RenderReport
{
    [JsonPropertyName("takePath")] public required string TakePath { get; init; }
    [JsonPropertyName("outputPath")] public required string OutputPath { get; init; }
    [JsonPropertyName("preset")] public required string Preset { get; init; }
    [JsonPropertyName("theme")] public required string Theme { get; init; }
    [JsonPropertyName("canvasWidth")] public required int CanvasWidth { get; init; }
    [JsonPropertyName("canvasHeight")] public required int CanvasHeight { get; init; }
    [JsonPropertyName("fps")] public required double Fps { get; init; }
    [JsonPropertyName("framesRendered")] public required int FramesRendered { get; init; }
    [JsonPropertyName("outputDurationSeconds")] public required double OutputDurationSeconds { get; init; }
    [JsonPropertyName("renderSeconds")] public double RenderSeconds { get; init; }
    [JsonPropertyName("renderFramesPerSecond")] public double RenderFramesPerSecond { get; init; }
    [JsonPropertyName("workers")] public int Workers { get; init; }
    [JsonPropertyName("posterPath")] public string? PosterPath { get; init; }
    [JsonPropertyName("chaptersPath")] public string? ChaptersPath { get; init; }
    [JsonPropertyName("chapters")] public IReadOnlyList<ChapterMark> Chapters { get; init; } = [];
    [JsonPropertyName("sensitiveRegions")] public IReadOnlyList<SensitiveRegionRecord> SensitiveRegions { get; init; } = [];
    [JsonPropertyName("lateStepsCount")] public int LateStepsCount { get; init; }
    [JsonPropertyName("warnings")] public IReadOnlyList<string> Warnings { get; init; } = [];

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public void SaveJson(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(filePath, JsonSerializer.Serialize(this, JsonOptions) + "\n", new UTF8Encoding(false));
    }

    /// <summary>YouTube chapter list: <c>mm:ss Title</c> per line, the first at 00:00.</summary>
    public static void SaveYouTubeChapters(string filePath, IReadOnlyList<ChapterMark> chapters)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        File.WriteAllText(filePath, FormatYouTubeChapters(chapters), new UTF8Encoding(false));
    }

    public static string FormatYouTubeChapters(IReadOnlyList<ChapterMark> chapters)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        var sb = new StringBuilder();
        var hours = chapters.Count > 0 && chapters[^1].OutputTimeSeconds >= 3600;
        foreach (var ch in chapters)
        {
            var ts = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, ch.OutputTimeSeconds)));
            sb.Append(hours ? ts.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture) : ts.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture))
              .Append(' ').Append(ch.Title).Append('\n');
        }
        return sb.ToString();
    }
}

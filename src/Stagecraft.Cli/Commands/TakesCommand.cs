using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Cli.Commands;

static class TakesCommand
{
    sealed record TakeSummaryDto(
        [property: JsonPropertyName("folder")] string Folder,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("duration")] double Duration,
        [property: JsonPropertyName("fps")] double Fps,
        [property: JsonPropertyName("frames")] int Frames,
        [property: JsonPropertyName("script")] string Script,
        [property: JsonPropertyName("createdUtc")] string CreatedUtc);

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr)
    {
        var dir = string.IsNullOrWhiteSpace(args.Script) ? "takes" : args.Script;
        var fullDir = Path.GetFullPath(dir);

        var summaries = new List<TakeSummaryDto>();
        if (Directory.Exists(fullDir))
        {
            foreach (var subDir in Directory.GetDirectories(fullDir).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var manifestPath = Path.Combine(subDir, "take.json");
                if (!File.Exists(manifestPath)) continue;

                try
                {
                    var manifest = TakeIo.ReadManifest(manifestPath);
                    summaries.Add(new TakeSummaryDto(
                        Path.GetFileName(subDir),
                        subDir,
                        manifest.Status.ToString().ToLowerInvariant(),
                        manifest.Duration,
                        manifest.Video?.Fps ?? 0,
                        manifest.Video?.Frames ?? 0,
                        manifest.Script.Path,
                        manifest.CreatedUtc));
                }
                catch
                {
                    // Skip unreadable take folder
                }
            }
        }

        if (args.Has("--json"))
        {
            stdout.WriteLine(JsonSerializer.Serialize(summaries, JsonOptions));
            return ExitCodes.Ok;
        }

        if (summaries.Count == 0)
        {
            stdout.WriteLine($"No takes found in {fullDir}.");
            return ExitCodes.Ok;
        }

        foreach (var item in summaries)
        {
            stdout.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{item.Folder,-36}  {item.Status,-10}  {item.Duration,6:0.00}s  {item.Frames,5}f  {item.Script}"));
        }

        return ExitCodes.Ok;
    }
}

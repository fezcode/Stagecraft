using System.Text.Json;
using System.Text.Json.Serialization;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Studio.Project;

public sealed record StudioProjectConfig
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "Stagecraft Project";

    [JsonPropertyName("defaultPreset")]
    public string DefaultPreset { get; init; } = "screen-studio";

    [JsonPropertyName("defaultTheme")]
    public string DefaultTheme { get; init; } = "midnight";

    [JsonPropertyName("ffmpegPath")]
    public string? FfmpegPath { get; init; }

    [JsonPropertyName("outputDir")]
    public string OutputDir { get; init; } = "out";

    [JsonPropertyName("takesDir")]
    public string TakesDir { get; init; } = "takes";

    [JsonPropertyName("panicHotkey")]
    public string PanicHotkey { get; init; } = "Ctrl+Alt+Pause";

    [JsonPropertyName("countdownMonitor")]
    public int CountdownMonitor { get; init; } = 1;
}

public sealed record TakeSummaryItem(
    string DirectoryPath,
    string Name,
    TakeStatus Status,
    double DurationSeconds,
    string CreatedUtc,
    string ScriptPath);

/// <summary>
/// Manages a Stagecraft Studio project folder (<c>stagecraft.json</c>, <c>.gitignore</c>, scripts, markers, takes, and renders) (spec 05 §2).
/// </summary>
public sealed class StudioProject
{
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public StudioProject(string rootDirectory, StudioProjectConfig config)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
        Config = config;
    }

    public string RootDirectory { get; }
    public StudioProjectConfig Config { get; private set; }
    public string ConfigFilePath => Path.Combine(RootDirectory, "stagecraft.json");

    public static StudioProject CreateNew(string rootDirectory, string templateName = "feature-demo", string scriptFileName = "merge-and-drag.stage")
    {
        var fullRoot = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(fullRoot);
        Directory.CreateDirectory(Path.Combine(fullRoot, "presets"));
        Directory.CreateDirectory(Path.Combine(fullRoot, "themes"));
        Directory.CreateDirectory(Path.Combine(fullRoot, "assets"));
        Directory.CreateDirectory(Path.Combine(fullRoot, "takes"));
        Directory.CreateDirectory(Path.Combine(fullRoot, "out"));

        var gitignorePath = Path.Combine(fullRoot, ".gitignore");
        if (!File.Exists(gitignorePath))
        {
            File.WriteAllText(gitignorePath, "takes/\nout/\nrender-cache/\n");
        }

        var config = new StudioProjectConfig
        {
            Name = Path.GetFileName(fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
        };
        var proj = new StudioProject(fullRoot, config);
        proj.SaveConfig(config);

        var scriptPath = Path.Combine(fullRoot, scriptFileName);
        if (!File.Exists(scriptPath))
        {
            File.WriteAllText(scriptPath, GetTemplateText(templateName));
        }

        var markersPath = scriptPath + ".markers.stage";
        if (!File.Exists(markersPath))
        {
            File.WriteAllText(markersPath, "# Saved markers for " + scriptFileName + "\n");
        }

        return proj;
    }

    public static StudioProject Open(string rootDirectory)
    {
        var fullRoot = Path.GetFullPath(rootDirectory);
        var cfgPath = Path.Combine(fullRoot, "stagecraft.json");
        StudioProjectConfig config;
        if (File.Exists(cfgPath))
        {
            var json = File.ReadAllText(cfgPath);
            config = JsonSerializer.Deserialize<StudioProjectConfig>(json, JsonOpts) ?? new StudioProjectConfig();
        }
        else
        {
            config = new StudioProjectConfig
            {
                Name = Path.GetFileName(fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            };
        }
        return new StudioProject(fullRoot, config);
    }

    public void SaveConfig(StudioProjectConfig newConfig)
    {
        ArgumentNullException.ThrowIfNull(newConfig);
        Config = newConfig;
        Directory.CreateDirectory(RootDirectory);
        File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(newConfig, JsonOpts));
    }

    public IReadOnlyList<string> DiscoverStageScripts()
    {
        if (!Directory.Exists(RootDirectory)) return [];
        return Directory.GetFiles(RootDirectory, "*.stage", SearchOption.TopDirectoryOnly)
            .Where(p => !p.EndsWith(".markers.stage", StringComparison.OrdinalIgnoreCase) &&
                        !p.EndsWith(".deck.stage", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<TakeSummaryItem> DiscoverTakes()
    {
        var takesRoot = Path.Combine(RootDirectory, Config.TakesDir);
        if (!Directory.Exists(takesRoot)) return [];

        var list = new List<TakeSummaryItem>();
        foreach (var dir in Directory.GetDirectories(takesRoot).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(dir, "take.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var m = TakeIo.ReadManifest(manifestPath);
                list.Add(new TakeSummaryItem(
                    dir,
                    Path.GetFileName(dir),
                    m.Status,
                    m.Duration,
                    m.CreatedUtc,
                    m.Script.Path));
            }
            catch
            {
                // Skip malformed take folders
            }
        }
        return list;
    }

    public static string GetTemplateText(string templateName) =>
        templateName.ToLowerInvariant() switch
        {
            "bugfix-before-after" => """
                title "Bugfix — Before and After"
                canvas 1920x1080 fps 60
                theme "midnight"

                target "app" {
                  attach
                }

                scene "Before and After" {
                  slide split 3.5s {
                    kicker "Comparison"
                    title "Before & After"
                    subtitle "Side-by-side comparison of legacy and fixed behavior"
                  }
                  wait 500ms
                }
                """,
            "readme-gif" => """
                title "Quick README Demo"
                canvas 1280x720 fps 30
                theme "midnight"

                target "app" {
                  attach
                }

                scene "Quick README Demo" {
                  caption "Fast keyboard workflow" 1.5s
                  wait 1s
                }
                """,
            _ => """
                title "clockt — merge tabs, move panes"
                canvas 1920x1080 fps 60
                use preset "screen-studio"
                theme "midnight"

                target "clockt" {
                  attach
                }

                scene "Merge tabs" {
                  slide hero 3s {
                    kicker "clockt 0.5.27"
                    title "Merge tabs. Move panes."
                    subtitle "Two tabs become one — and nothing restarts."
                  }
                  zoom to (400, 300) 1.6x 500ms
                  caption "Drop a tab onto the middle of another" 2s
                  wait 1s
                  zoom out 500ms
                }
                """,
        };
}

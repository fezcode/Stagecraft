using System.Text.Json;
using System.Text.Json.Serialization;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Studio.Workspace;

public sealed record ProjectConfig
{
    [JsonPropertyName("name")] public string Name { get; init; } = "Stagecraft project";
    [JsonPropertyName("defaultPreset")] public string DefaultPreset { get; init; } = "screen-studio";
    [JsonPropertyName("outputDir")] public string OutputDir { get; init; } = "out";
    [JsonPropertyName("takesDir")] public string TakesDir { get; init; } = "takes";
}

public sealed record TakeItem(string Directory, string Name, TakeStatus Status, double DurationSeconds, DateTime CreatedUtc, string ScriptPath, int Frames)
{
    public string RawVideo => Path.Combine(Directory, "raw.mkv");
    public string Events => Path.Combine(Directory, "events.jsonl");
}

public sealed record RenderItem(string Path, string Name, long Bytes, DateTime ModifiedUtc);

/// <summary>A Studio project is a folder of scripts with <c>stagecraft.json</c>, <c>takes/</c> and <c>out/</c> (spec 05 §2).</summary>
public sealed class StudioProject
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    StudioProject(string root, ProjectConfig config)
    {
        Root = root;
        Config = config;
    }

    public string Root { get; }
    public ProjectConfig Config { get; private set; }
    public string Name => Config.Name;
    /// <summary>Always a folder strictly inside the project (a config pointing elsewhere falls back to <c>takes</c>).</summary>
    public string TakesDirectory => Inside(Config.TakesDir, "takes");

    public string OutputDirectory => Inside(Config.OutputDir, "out");

    string Inside(string relative, string fallback)
    {
        var root = Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            var full = Path.GetFullPath(Path.Combine(Root, relative));
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length) return full.TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // An unusable path falls back below.
        }
        return Path.Combine(Root, fallback);
    }

    public static StudioProject CreateNew(string root, ScriptTemplate template, string scriptFileName = "demo.stage")
    {
        ArgumentNullException.ThrowIfNull(template);
        var full = Path.GetFullPath(root);
        Directory.CreateDirectory(full);
        var project = new StudioProject(full, new ProjectConfig { Name = FolderName(full) });
        Directory.CreateDirectory(project.TakesDirectory);
        Directory.CreateDirectory(project.OutputDirectory);
        var gitignore = Path.Combine(full, ".gitignore");
        if (!File.Exists(gitignore)) File.WriteAllText(gitignore, "takes/\nout/\nrender-cache/\n");
        project.SaveConfig(project.Config);
        var script = Path.Combine(full, scriptFileName);
        if (!File.Exists(script)) File.WriteAllText(script, template.Text);
        return project;
    }

    public static StudioProject Open(string root)
    {
        var full = Path.GetFullPath(root);
        var configPath = Path.Combine(full, "stagecraft.json");
        ProjectConfig? config = null;
        if (File.Exists(configPath))
        {
            try { config = JsonSerializer.Deserialize<ProjectConfig>(File.ReadAllText(configPath), Json); }
            catch (JsonException) { config = null; }
        }
        return new StudioProject(full, config ?? new ProjectConfig { Name = FolderName(full) });
    }

    public void SaveConfig(ProjectConfig config)
    {
        Config = config;
        File.WriteAllText(Path.Combine(Root, "stagecraft.json"), JsonSerializer.Serialize(config, Json));
    }

    /// <summary>Scripts in the project folder (sidecar marker files and decks are not scripts).</summary>
    public IReadOnlyList<string> Scripts() =>
        Directory.Exists(Root)
            ? [.. Directory.GetFiles(Root, "*.stage")
                .Where(p => !p.EndsWith(".markers.stage", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".deck.stage", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)]
            : [];

    /// <summary>Takes, newest first. Folders without a readable <c>take.json</c> are skipped.</summary>
    public IReadOnlyList<TakeItem> Takes()
    {
        if (!Directory.Exists(TakesDirectory)) return [];
        var list = new List<TakeItem>();
        foreach (var dir in Directory.GetDirectories(TakesDirectory))
        {
            var manifest = Path.Combine(dir, "take.json");
            if (!File.Exists(manifest)) continue;
            try
            {
                var m = TakeIo.ReadManifest(manifest);
                var created = DateTime.TryParse(m.CreatedUtc, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var c) ? c : Directory.GetCreationTimeUtc(dir);
                list.Add(new TakeItem(dir, Path.GetFileName(dir), m.Status, m.Duration, created, m.Script.Path, m.Video?.Frames ?? 0));
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or NotSupportedException)
            {
                // A take that is being written or is damaged is simply not listed.
            }
        }
        return [.. list.OrderByDescending(t => t.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Rendered videos and GIFs in the output folder, newest first.</summary>
    public IReadOnlyList<RenderItem> Renders()
    {
        if (!Directory.Exists(OutputDirectory)) return [];
        string[] kinds = [".mp4", ".webm", ".gif", ".png", ".apng"];
        return [.. new DirectoryInfo(OutputDirectory).GetFiles()
            .Where(f => kinds.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new RenderItem(f.FullName, f.Name, f.Length, f.LastWriteTimeUtc))];
    }

    static string FolderName(string full) => Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Stagecraft.Studio.Workspace;

/// <summary>Per-user Studio settings in <c>%APPDATA%\fezcode\Stagecraft\studio.json</c> (kept on uninstall unless removed).</summary>
public sealed class StudioSettings
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fezcode", "Stagecraft", "studio.json");

    [JsonPropertyName("recentProjects")] public List<string> RecentProjects { get; set; } = [];
    [JsonPropertyName("ffmpegPath")] public string? FfmpegPath { get; set; }
    [JsonPropertyName("defaultPreset")] public string DefaultPreset { get; set; } = "screen-studio";
    [JsonPropertyName("lastScript")] public string? LastScript { get; set; }
    [JsonPropertyName("rehearseSpeed")] public double RehearseSpeed { get; set; } = 1.0;

    public static StudioSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(path), Json) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new StudioSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>Moves a project to the top of the recent list (at most 8).</summary>
    public void Remember(string projectRoot)
    {
        var full = Path.GetFullPath(projectRoot);
        RecentProjects.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, full);
        if (RecentProjects.Count > 8) RecentProjects.RemoveRange(8, RecentProjects.Count - 8);
    }
}

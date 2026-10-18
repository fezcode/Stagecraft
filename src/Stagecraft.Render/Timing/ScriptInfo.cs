using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Render.Directives;
using Stagecraft.Timeline;

namespace Stagecraft.Render.Timing;

/// <summary>Options of one <c>scene</c> statement that the event log does not carry.</summary>
public sealed record SceneOptions(TransitionValue? Transition, string? Background, bool Chapter);

/// <summary>
/// Render settings that live in the script header rather than in events: <c>use preset</c>, <c>theme</c>,
/// <c>set theme.*</c>, <c>canvas WxH fps n</c>, <c>set auto-cursor|keycast</c>, and scene options
/// (<c>transition</c>, <c>background</c>, <c>chapter off</c>). Read from the take's copy of the script.
/// </summary>
public sealed class ScriptInfo
{
    public static ScriptInfo Empty { get; } = new();

    public string? Preset { get; init; }
    public string? Theme { get; init; }
    public IReadOnlyDictionary<string, string> ThemeOverrides { get; init; } = new Dictionary<string, string>();
    public int CanvasWidth { get; init; }
    public int CanvasHeight { get; init; }

    /// <summary>The script's fps when it has a <c>canvas</c> statement; otherwise 0 (use the take's).</summary>
    public double Fps { get; init; }

    public bool? AutoCursor { get; init; }
    public bool? Keycast { get; init; }
    public IReadOnlyDictionary<int, SceneOptions> Scenes { get; init; } = new Dictionary<int, SceneOptions>();

    /// <summary>Folders searched for project presets, themes, cursors and logos.</summary>
    public IReadOnlyList<string> ProjectDirs { get; init; } = [];

    public List<string> Warnings { get; } = [];

    /// <summary>Reads <c>&lt;take&gt;/script.stage</c>; a missing or broken copy gives defaults plus a warning.</summary>
    public static ScriptInfo Load(string takeDir, TakeManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(takeDir);
        ArgumentNullException.ThrowIfNull(manifest);
        var dirs = new List<string>();
        if (Path.IsPathRooted(manifest.Script.Path) && Path.GetDirectoryName(manifest.Script.Path) is { } scriptDir) dirs.Add(scriptDir);
        var take = Path.GetFullPath(takeDir);
        dirs.Add(take);
        if (Path.GetDirectoryName(take) is { } takes)
        {
            dirs.Add(takes);
            if (Path.GetDirectoryName(takes) is { } project) dirs.Add(project);
        }

        var copy = Path.Combine(take, string.IsNullOrEmpty(manifest.Script.Copy) ? "script.stage" : manifest.Script.Copy);
        if (!File.Exists(copy))
        {
            var none = new ScriptInfo { ProjectDirs = dirs };
            none.Warnings.Add($"The take has no script copy ({copy}); header render settings (preset, theme, canvas) are not applied");
            return none;
        }
        return FromText(File.ReadAllText(copy), copy, dirs);
    }

    public static ScriptInfo FromText(string text, string path = "script.stage", IReadOnlyList<string>? projectDirs = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { [path] = text });
        var check = StageChecker.Check(StageParser.Parse(text, path), fs);
        var header = check.Script.Header;
        var overrides = check.Script.Settings
            .Where(kv => kv.Key.StartsWith("theme.", StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key["theme.".Length..], kv => kv.Value.ToString() ?? "", StringComparer.Ordinal);
        var scenes = new Dictionary<int, SceneOptions>();
        for (var i = 0; i < check.Script.Scenes.Count; i++)
        {
            var v = check.Script.Scenes[i].Values;
            var tr = v.GetOrDefault<TransitionSpec>("transition");
            scenes[i] = new SceneOptions(
                tr is null ? null : new TransitionValue(tr.Name, tr.Seconds, tr.Color),
                v.GetOrDefault<string>("background"),
                !v.Has("chapter") || v.GetOrDefault<bool>("chapter"));
        }
        var info = new ScriptInfo
        {
            Preset = header.Preset,
            Theme = header.Theme,
            ThemeOverrides = overrides,
            CanvasWidth = header.CanvasWidth,
            CanvasHeight = header.CanvasHeight,
            Fps = header.CanvasWidth > 0 ? header.Fps : 0,
            AutoCursor = check.Script.Settings.TryGetValue("auto-cursor", out var ac) && ac is bool b ? b : null,
            Keycast = check.Script.Settings.TryGetValue("keycast", out var kc) && kc is bool k ? k : null,
            Scenes = scenes,
            ProjectDirs = projectDirs ?? [],
        };
        if (check.HasErrors) info.Warnings.Add($"The take's script copy has errors; header render settings may be incomplete");
        return info;
    }
}

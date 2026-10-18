using System.Reflection;

namespace Stagecraft.Render.Themes;

/// <summary>
/// Finds render assets (<c>themes</c>, <c>presets</c>, <c>cursors</c>) by name. Search order: the project's own
/// folders (e.g. <c>presets/</c> next to the script), then <c>assets/&lt;kind&gt;</c> next to the executable, then the
/// copies embedded in this assembly — so the built-ins always exist, and users can add or override files.
/// </summary>
public static class RenderAssets
{
    static readonly Assembly Self = typeof(RenderAssets).Assembly;

    /// <summary>The executable's asset folder.</summary>
    public static string InstallDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "assets");

    /// <summary>Full path of <c>&lt;dir&gt;/&lt;kind&gt;/&lt;name&gt;&lt;ext&gt;</c> in the first folder that has it, or null.</summary>
    public static string? FindFile(string kind, string name, string extension, IEnumerable<string>? projectDirs = null)
    {
        foreach (var dir in Roots(projectDirs))
        {
            var path = Path.Combine(dir, kind, name + extension);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>The asset's text from disk or from the embedded copy; null when no such asset exists.</summary>
    public static string? ReadText(string kind, string name, string extension, IEnumerable<string>? projectDirs = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (FindFile(kind, name, extension, projectDirs) is { } file) return File.ReadAllText(file);
        using var stream = Self.GetManifestResourceStream($"{kind}/{name}{extension}");
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Every asset name of a kind across all locations, sorted.</summary>
    public static IReadOnlyList<string> Names(string kind, string extension, IEnumerable<string>? projectDirs = null)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Roots(projectDirs))
        {
            var folder = Path.Combine(dir, kind);
            if (!Directory.Exists(folder)) continue;
            foreach (var f in Directory.EnumerateFiles(folder, "*" + extension)) names.Add(Path.GetFileNameWithoutExtension(f));
        }
        var prefix = kind + "/";
        foreach (var r in Self.GetManifestResourceNames())
        {
            if (r.StartsWith(prefix, StringComparison.Ordinal) && r.EndsWith(extension, StringComparison.Ordinal))
            {
                names.Add(r[prefix.Length..^extension.Length]);
            }
        }
        return [.. names];
    }

    static IEnumerable<string> Roots(IEnumerable<string>? projectDirs)
    {
        if (projectDirs is not null)
        {
            foreach (var d in projectDirs)
            {
                if (!string.IsNullOrWhiteSpace(d)) yield return d;
            }
        }
        yield return InstallDirectory;
    }
}

namespace Stagecraft.Lang.Text;

/// <summary>The file access the language needs (imports, sidecar markers). Paths are absolute.</summary>
public interface IFileSystem
{
    bool FileExists(string path);
    string ReadAllText(string path);
}

public sealed class PhysicalFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    /// <summary>Decodes UTF-8 without stripping a BOM, so <see cref="SourceText.HasBom"/> can see it.</summary>
    public string ReadAllText(string path) => ReadKeepingBom(path);

    public static string ReadKeepingBom(string path) => new System.Text.UTF8Encoding(false).GetString(File.ReadAllBytes(path));
}

/// <summary>In-memory files for tests; keys are normalised with <see cref="Path.GetFullPath(string)"/>.</summary>
public sealed class InMemoryFileSystem : IFileSystem
{
    readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);

    public InMemoryFileSystem(IDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var (path, text) in files) this.files[Path.GetFullPath(path)] = text;
    }

    public bool FileExists(string path) => files.ContainsKey(Path.GetFullPath(path));

    public string ReadAllText(string path) =>
        files.TryGetValue(Path.GetFullPath(path), out var text) ? text : throw new FileNotFoundException(path);
}

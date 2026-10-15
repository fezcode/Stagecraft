using System.Text;
using Stagecraft.Lang.Text;

namespace Stagecraft.Cli;

/// <summary>File access for commands: read like the language does, plus writing for <c>fmt</c>.</summary>
public interface IScriptFiles : IFileSystem
{
    void WriteAllText(string path, string text, bool bom);
}

public sealed class PhysicalScriptFiles : IScriptFiles
{
    public bool FileExists(string path) => File.Exists(path);

    public string ReadAllText(string path) => PhysicalFileSystem.ReadKeepingBom(path);

    public void WriteAllText(string path, string text, bool bom) => File.WriteAllText(path, text, new UTF8Encoding(bom));
}

/// <summary>In-memory files for tests. Keys are full paths; a written BOM is stored as a leading U+FEFF.</summary>
public sealed class MemoryScriptFiles : IScriptFiles
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool FileExists(string path) => Files.ContainsKey(Path.GetFullPath(path));

    public string ReadAllText(string path) =>
        Files.TryGetValue(Path.GetFullPath(path), out var text) ? text : throw new FileNotFoundException(path);

    public void WriteAllText(string path, string text, bool bom) => Files[Path.GetFullPath(path)] = bom ? "﻿" + text : text;
}

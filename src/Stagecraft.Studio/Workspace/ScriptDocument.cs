using System.Text;

namespace Stagecraft.Studio.Workspace;

/// <summary>
/// The script open in the editor. The editor works with <c>\n</c>; saving restores the file's own line endings and
/// UTF-8 BOM, so opening and saving a script never rewrites lines you did not touch.
/// </summary>
public sealed class ScriptDocument
{
    string text;
    string savedText;
    DateTime savedWriteTimeUtc;

    ScriptDocument(string path, string text, string newLine, bool bom, DateTime writeTimeUtc)
    {
        Path = path;
        this.text = text;
        savedText = text;
        NewLine = newLine;
        HasBom = bom;
        savedWriteTimeUtc = writeTimeUtc;
    }

    public string Path { get; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string NewLine { get; }
    public bool HasBom { get; }

    public string Text
    {
        get => text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (text == value) return;
            text = value;
            Changed?.Invoke();
        }
    }

    public bool IsDirty => text != savedText;

    public event Action? Changed;

    public static ScriptDocument Load(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var bytes = File.ReadAllBytes(full);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var raw = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var newLine = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return new ScriptDocument(full, raw.ReplaceLineEndings("\n"), newLine, bom, File.GetLastWriteTimeUtc(full));
    }

    public void Save()
    {
        var output = NewLine == "\n" ? text : text.Replace("\n", NewLine, StringComparison.Ordinal);
        // Write beside the script and swap it in, so a failed save never leaves a half-written script.
        var temp = Path + ".saving";
        File.WriteAllText(temp, output, new UTF8Encoding(HasBom));
        File.Move(temp, Path, overwrite: true);
        savedText = text;
        savedWriteTimeUtc = File.GetLastWriteTimeUtc(Path);
        Changed?.Invoke();
    }

    /// <summary>True when another program changed the file since it was loaded or saved here.</summary>
    public bool ChangedOnDisk() => File.Exists(Path) && File.GetLastWriteTimeUtc(Path) > savedWriteTimeUtc;
}

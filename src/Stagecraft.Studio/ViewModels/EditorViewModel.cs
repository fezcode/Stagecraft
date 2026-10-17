using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Text;

namespace Stagecraft.Studio.ViewModels;

public sealed record OutlineItem(
    string Kind,
    string Title,
    int Line,
    int Column,
    IReadOnlyList<OutlineItem> Children);

public sealed record CompletionCandidate(
    string InsertText,
    string Category,
    string Summary);

/// <summary>
/// View model for the Stagecraft Studio <c>.stage</c> editor (spec 05 §4.1):
/// live <see cref="StageChecker"/> diagnostics, quick fixes, completions, hover docs, document formatting, and outline tree sync.
/// </summary>
public sealed class EditorViewModel : ObservableObject
{
    string scriptPath = "merge-and-drag.stage";
    string text = "";
    string sidecarMarkersText = "";
    int caretLine = 1;
    int caretColumn = 1;
    int? highlightedRunLine;
    CheckResult? lastCheckResult;
    Plan? lastPlan;
    IReadOnlyList<Diagnostic> diagnostics = [];
    IReadOnlyList<OutlineItem> outline = [];
    IReadOnlyList<string> targetNames = [];
    IReadOnlyList<string> markerNames = [];
    readonly List<string> knownUiaNames = [];

    public string ScriptPath
    {
        get => scriptPath;
        set
        {
            if (SetProperty(ref scriptPath, value))
            {
                Revalidate();
            }
        }
    }

    public string Text
    {
        get => text;
        set
        {
            if (SetProperty(ref text, value))
            {
                Revalidate();
                TextChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string SidecarMarkersText
    {
        get => sidecarMarkersText;
        set
        {
            if (SetProperty(ref sidecarMarkersText, value))
            {
                Revalidate();
            }
        }
    }

    public int CaretLine
    {
        get => caretLine;
        set => SetProperty(ref caretLine, Math.Max(1, value));
    }

    public int CaretColumn
    {
        get => caretColumn;
        set => SetProperty(ref caretColumn, Math.Max(1, value));
    }

    public int? HighlightedRunLine
    {
        get => highlightedRunLine;
        set => SetProperty(ref highlightedRunLine, value);
    }

    public CheckResult? LastCheckResult => lastCheckResult;
    public Plan? LastPlan => lastPlan;
    public IReadOnlyList<Diagnostic> Diagnostics => diagnostics;
    public IReadOnlyList<OutlineItem> Outline => outline;
    public IReadOnlyList<string> TargetNames => targetNames;
    public IReadOnlyList<string> MarkerNames => markerNames;
    public IReadOnlyList<string> KnownUiaNames => knownUiaNames;

    public event EventHandler? TextChanged;

    public void RegisterKnownUiaNames(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        foreach (var n in names)
        {
            if (!string.IsNullOrWhiteSpace(n) && !knownUiaNames.Contains(n, StringComparer.Ordinal))
            {
                knownUiaNames.Add(n);
            }
        }
    }

    public void LoadFromDisk(string path)
    {
        scriptPath = Path.GetFullPath(path);
        text = File.Exists(scriptPath) ? File.ReadAllText(scriptPath) : "";
        var sidecar = scriptPath + ".markers.stage";
        sidecarMarkersText = File.Exists(sidecar) ? File.ReadAllText(sidecar) : "";
        OnPropertyChanged(nameof(ScriptPath));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(SidecarMarkersText));
        Revalidate();
    }

    public void SaveToDisk()
    {
        File.WriteAllText(scriptPath, text);
        if (!string.IsNullOrEmpty(sidecarMarkersText))
        {
            File.WriteAllText(scriptPath + ".markers.stage", sidecarMarkersText);
        }
    }

    public void Revalidate()
    {
        var fs = new InMemoryOverlayFs(scriptPath, text, sidecarMarkersText);
        lastCheckResult = StageChecker.CheckFile(scriptPath, fs);
        lastPlan = Planner.Build(lastCheckResult);

        var allDiags = new List<Diagnostic>(lastCheckResult.Diagnostics);
        foreach (var pd in lastPlan.Diagnostics)
        {
            if (!allDiags.Contains(pd)) allDiags.Add(pd);
        }
        diagnostics = allDiags;
        outline = BuildOutline(lastCheckResult.Script);
        targetNames = [.. lastCheckResult.Script.Targets.Select(t => t.Name)];
        markerNames = [.. lastCheckResult.Script.Markers.Keys.Select(m => "@" + m)];

        OnPropertyChanged(nameof(LastCheckResult));
        OnPropertyChanged(nameof(LastPlan));
        OnPropertyChanged(nameof(Diagnostics));
        OnPropertyChanged(nameof(Outline));
        OnPropertyChanged(nameof(TargetNames));
        OnPropertyChanged(nameof(MarkerNames));
    }

    public bool FormatDocument()
    {
        var parsed = Stagecraft.Lang.Syntax.StageParser.Parse(text, scriptPath);
        if (parsed.HasErrors)
        {
            return false;
        }
        Text = StageFormatter.Format(parsed);
        return true;
    }

    public IReadOnlyList<TextEdit> GetQuickFixes(Diagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (diagnostic.Fixes.Count > 0)
        {
            return diagnostic.Fixes;
        }

        const string marker = "did you mean `";
        var idx = diagnostic.Message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            var startIdx = idx + marker.Length;
            var endIdx = diagnostic.Message.IndexOf('`', startIdx);
            if (endIdx > startIdx)
            {
                var suggestion = diagnostic.Message[startIdx..endIdx];
                return [new TextEdit(diagnostic.Span, suggestion)];
            }
        }
        return [];
    }

    public bool ApplyQuickFix(Diagnostic diagnostic, int fixIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        var fixes = GetQuickFixes(diagnostic);
        if (fixIndex < 0 || fixIndex >= fixes.Count) return false;

        var edit = fixes[fixIndex];
        var start = edit.Span.Start.Offset;
        var end = edit.Span.End.Offset;
        if (start < 0 || end < start || end > text.Length) return false;

        Text = string.Concat(text.AsSpan(0, start), edit.NewText, text.AsSpan(end));
        return true;
    }

    public void InsertAtCaret(string snippet)
    {
        ArgumentNullException.ThrowIfNull(snippet);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var lineIdx = Math.Clamp(caretLine - 1, 0, Math.Max(0, lines.Count - 1));
        if (lines.Count == 0)
        {
            Text = snippet;
            return;
        }
        var line = lines[lineIdx];
        var colIdx = Math.Clamp(caretColumn - 1, 0, line.Length);
        lines[lineIdx] = string.Concat(line.AsSpan(0, colIdx), snippet, line.AsSpan(colIdx));
        Text = string.Join("\n", lines);
    }

    public IReadOnlyList<CompletionCandidate> GetCompletions(string prefix = "")
    {
        var candidates = new List<CompletionCandidate>();
        foreach (var spec in StatementRegistry.Default.Verbs)
        {
            candidates.Add(new CompletionCandidate(spec.FullName, "verb", spec.Summary));
        }
        foreach (var tr in NameSets.Transitions.Names)
        {
            candidates.Add(new CompletionCandidate(tr, "transition", $"Transition `{tr}`"));
        }
        foreach (var cur in NameSets.CursorStyles.Names)
        {
            candidates.Add(new CompletionCandidate(cur, "cursor", $"Cursor style `{cur}`"));
        }
        foreach (var layout in NameSets.Layouts.Names)
        {
            candidates.Add(new CompletionCandidate(layout, "slide-layout", $"Slide layout `{layout}`"));
        }
        foreach (var m in markerNames)
        {
            candidates.Add(new CompletionCandidate(m, "marker", $"Defined marker `{m}`"));
        }
        foreach (var uia in knownUiaNames)
        {
            candidates.Add(new CompletionCandidate($"ui:\"{uia}\"", "uia-target", $"Known UIA element `{uia}`"));
        }

        if (string.IsNullOrWhiteSpace(prefix))
        {
            return candidates;
        }
        return candidates
            .Where(c => c.InsertText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                        c.InsertText.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public string? GetHoverDocumentation(string verbOrKeyword)
    {
        if (string.IsNullOrWhiteSpace(verbOrKeyword)) return null;
        var spec = StatementRegistry.Default.Verbs.FirstOrDefault(s =>
            string.Equals(s.FullName, verbOrKeyword.Trim(), StringComparison.OrdinalIgnoreCase));
        if (spec is null) return null;

        var pos = spec.Positionals.Count > 0
            ? string.Join(" ", spec.Positionals.Select(p => p.Required ? $"<{p.Name}:{p.Type}>" : $"[{p.Name}:{p.Type}]"))
            : "";
        return $"**{spec.FullName}** {pos}\n\n{spec.Summary}".Trim();
    }

    static List<OutlineItem> BuildOutline(BoundScript script)
    {
        var rootItems = new List<OutlineItem>();
        foreach (var scene in script.Scenes)
        {
            var title = scene.Values.GetOrDefault<Stagecraft.Lang.Syntax.StringLiteral>("name")?.Display ?? "Scene";
            var children = BuildOutlineChildren(scene.Children);
            rootItems.Add(new OutlineItem("scene", title, scene.Span.Start.Line, scene.Span.Start.Column, children));
        }
        return rootItems;
    }

    static List<OutlineItem> BuildOutlineChildren(IReadOnlyList<BoundStatement> statements)
    {
        var list = new List<OutlineItem>(statements.Count);
        foreach (var s in statements)
        {
            var sub = s.Children.Count > 0 ? BuildOutlineChildren(s.Children) : [];
            list.Add(new OutlineItem(s.Verb, s.ToString(), s.Span.Start.Line, s.Span.Start.Column, sub));
        }
        return list;
    }

    sealed class InMemoryOverlayFs(string primaryPath, string primaryContent, string sidecarContent) : IFileSystem
    {
        readonly string fullPrimary = Path.GetFullPath(primaryPath);
        readonly string fullSidecar = Path.GetFullPath(primaryPath + ".markers.stage");

        public bool FileExists(string path)
        {
            var fp = Path.GetFullPath(path);
            if (string.Equals(fp, fullPrimary, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(fp, fullSidecar, StringComparison.OrdinalIgnoreCase)) return !string.IsNullOrEmpty(sidecarContent) || File.Exists(fp);
            return File.Exists(fp);
        }

        public string ReadAllText(string path)
        {
            var fp = Path.GetFullPath(path);
            if (string.Equals(fp, fullPrimary, StringComparison.OrdinalIgnoreCase)) return primaryContent;
            if (string.Equals(fp, fullSidecar, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(sidecarContent)) return sidecarContent;
            return File.ReadAllText(fp);
        }
    }
}

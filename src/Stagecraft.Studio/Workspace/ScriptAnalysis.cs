using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Studio.Workspace;

public sealed record OutlineEntry(string Kind, string Title, int Line, IReadOnlyList<OutlineEntry> Children);

/// <summary>Everything the Studio shows about one version of a script: problems, outline and timed plan.</summary>
public sealed record AnalysisSnapshot(string Path, string Text, CheckResult Check, Plan Plan, IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyList<OutlineEntry> Outline)
{
    public int Errors => Diagnostics.Count(d => d.Severity == Severity.Error);
    public int Warnings => Diagnostics.Count(d => d.Severity == Severity.Warning);
}

/// <summary>
/// Checks and plans the script off the UI thread, debounced (spec 05 §4.1: 150 ms), so typing never waits for
/// the checker. Only the newest request produces a result.
/// </summary>
public sealed class ScriptAnalysis(TimeSpan debounce)
{
    readonly Lock gate = new();
    CancellationTokenSource? pending;
    long version;

    public event Action<AnalysisSnapshot>? Completed;

    public void Request(string path, string text)
    {
        CancellationTokenSource cts;
        long mine;
        lock (gate)
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = cts = new CancellationTokenSource();
            mine = ++version;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounce, cts.Token).ConfigureAwait(false);
                var snapshot = Analyze(path, text);
                lock (gate)
                {
                    if (mine != version) return;
                }
                Completed?.Invoke(snapshot);
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    /// <summary>Analyzes synchronously; imports and sidecar markers are read from disk next to the script.</summary>
    public static AnalysisSnapshot Analyze(string path, string text)
    {
        var fs = new OverlayFileSystem(path, text);
        var check = StageChecker.Check(StageParser.Parse(text, path), fs);
        var plan = Planner.Build(check);
        var diagnostics = check.Diagnostics.Concat(plan.Diagnostics).OrderBy(d => d.Span.Start.Offset).ToList();
        return new AnalysisSnapshot(path, text, check, plan, diagnostics, Outline(check.Script));
    }

    static List<OutlineEntry> Outline(BoundScript script) =>
        [.. script.Scenes.Select(scene => new OutlineEntry(
            "scene",
            scene.Values.GetOrDefault<StringLiteral>("name")?.Display ?? "Scene",
            scene.Span.Start.Line,
            Children(scene.Children)))];

    static List<OutlineEntry> Children(IEnumerable<BoundStatement> statements) =>
        [.. statements.Select(s => new OutlineEntry(s.Verb, TermPrinter.PrintStatementHead(s.Syntax), s.Span.Start.Line, Children(s.Children)))];

    /// <summary>The unsaved editor text stands in for the script file; everything else comes from disk.</summary>
    sealed class OverlayFileSystem(string path, string text) : IFileSystem
    {
        readonly string full = System.IO.Path.GetFullPath(path);
        readonly PhysicalFileSystem disk = new();

        public bool FileExists(string p) => Same(p) || disk.FileExists(p);

        public string ReadAllText(string p) => Same(p) ? text : disk.ReadAllText(p);

        bool Same(string p) => string.Equals(System.IO.Path.GetFullPath(p), full, StringComparison.OrdinalIgnoreCase);
    }
}

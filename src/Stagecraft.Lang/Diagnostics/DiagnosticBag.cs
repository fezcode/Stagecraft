using System.Collections;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Diagnostics;

/// <summary>Collects diagnostics for one file (the <see cref="Path"/> given at construction).</summary>
public sealed class DiagnosticBag(string path) : IEnumerable<Diagnostic>
{
    readonly List<Diagnostic> items = [];

    public string Path { get; } = path;
    public int Count => items.Count;
    public bool HasErrors => items.Exists(d => d.Severity == Severity.Error);

    public void Add(Diagnostic diagnostic) => items.Add(diagnostic);

    public void AddRange(IEnumerable<Diagnostic> diagnostics) => items.AddRange(diagnostics);

    public Diagnostic Error(string code, SourceSpan span, string message, IReadOnlyList<TextEdit>? fixes = null) =>
        Report(code, Severity.Error, span, message, fixes);

    public Diagnostic Warning(string code, SourceSpan span, string message, IReadOnlyList<TextEdit>? fixes = null) =>
        Report(code, Severity.Warning, span, message, fixes);

    public Diagnostic Info(string code, SourceSpan span, string message) => Report(code, Severity.Info, span, message, null);

    Diagnostic Report(string code, Severity severity, SourceSpan span, string message, IReadOnlyList<TextEdit>? fixes)
    {
        var d = new Diagnostic(code, severity, message, span, Path) { Fixes = fixes ?? [] };
        items.Add(d);
        return d;
    }

    public IReadOnlyList<Diagnostic> Sorted() =>
        [.. items.OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Span.Start.Offset).ThenBy(d => d.Code, StringComparer.Ordinal)];

    public IEnumerator<Diagnostic> GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

using System.Text.Json;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Text;

namespace Stagecraft.Cli.Output;

static class DiagnosticPrinter
{
    /// <summary>One line per diagnostic, fix hints, then a summary such as <c>2 errors, 1 warning</c>.</summary>
    public static void Print(IReadOnlyList<Diagnostic> diagnostics, SourceText? source, TextWriter output)
    {
        foreach (var d in diagnostics)
        {
            output.WriteLine(d.Format());
            foreach (var fix in d.Fixes)
            {
                var old = source is not null && string.Equals(source.Path, d.Path, StringComparison.OrdinalIgnoreCase)
                    ? source.Text[fix.Span.Start.Offset..fix.Span.End.Offset]
                    : null;
                output.WriteLine(old is null ? $"  fix: replace with `{fix.NewText}`" : $"  fix: replace `{old}` with `{fix.NewText}`");
            }
        }
        output.WriteLine(Summary(diagnostics));
    }

    public static string Summary(IReadOnlyList<Diagnostic> diagnostics)
    {
        var errors = diagnostics.Count(d => d.Severity == Severity.Error);
        var warnings = diagnostics.Count(d => d.Severity == Severity.Warning);
        if (errors == 0 && warnings == 0) return "ok — no problems found";
        var parts = new List<string>();
        if (errors > 0) parts.Add(Plural(errors, "error"));
        if (warnings > 0) parts.Add(Plural(warnings, "warning"));
        return string.Join(", ", parts);
    }

    static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    public static void WriteJson(Utf8JsonWriter w, Diagnostic d)
    {
        w.WriteStartObject();
        w.WriteString("file", d.Path);
        w.WriteString("code", d.Code);
        w.WriteString("severity", Diagnostic.SeverityName(d.Severity));
        w.WriteString("message", d.Message);
        WriteSpan(w, d.Span);
        w.WriteStartArray("fixes");
        foreach (var fix in d.Fixes)
        {
            w.WriteStartObject();
            WriteSpan(w, fix.Span);
            w.WriteString("text", fix.NewText);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    static void WriteSpan(Utf8JsonWriter w, SourceSpan span)
    {
        w.WriteNumber("line", span.Start.Line);
        w.WriteNumber("column", span.Start.Column);
        w.WriteNumber("endLine", span.End.Line);
        w.WriteNumber("endColumn", span.End.Column);
    }
}

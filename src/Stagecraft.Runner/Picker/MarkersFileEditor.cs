using Stagecraft.Lang.Syntax;

namespace Stagecraft.Runner.Picker;

/// <summary>
/// Updates <c>&lt;script&gt;.markers.stage</c> sidecar files (spec 02 §9). Only the one marker statement being
/// written is touched: comments, blank lines, other statements and the other markers stay byte-identical. A new
/// marker goes right after the last marker that sorts before it, so a sorted file stays sorted.
/// </summary>
public static class MarkersFileEditor
{
    public static string GetSidecarPath(string scriptPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptPath);
        return scriptPath.EndsWith(".markers.stage", StringComparison.OrdinalIgnoreCase)
            ? scriptPath
            : scriptPath + ".markers.stage";
    }

    public static string UpsertMarkerInContent(string existingContent, string markerName, string targetExpressionText)
    {
        ArgumentNullException.ThrowIfNull(existingContent);
        ArgumentNullException.ThrowIfNull(targetExpressionText);
        var cleanName = SelectorProposer.NormalizeMarkerName(markerName);
        var newStatement = $"marker @{cleanName} = {targetExpressionText.Trim()}";

        var parsed = StageParser.Parse(existingContent, "markers.stage");
        var text = parsed.Script.Source.Text;
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var markers = parsed.Script.Statements
            .Where(s => s.Verb == "marker" && s.Terms.Count > 0 && s.Terms[0] is MarkerTerm)
            .Select(s => (Name: ((MarkerTerm)s.Terms[0]).Name.TrimStart('@'), s.Span))
            .ToList();

        string result;
        var existing = markers.FindIndex(m => string.Equals(m.Name, cleanName, StringComparison.Ordinal));
        if (existing >= 0)
        {
            var span = markers[existing].Span;
            result = Replace(text, span.Start.Offset, span.End.Offset, newStatement);
        }
        else if (markers.LastOrDefault(m => string.CompareOrdinal(m.Name, cleanName) < 0) is { Name: not null } before)
        {
            var lineEnd = text.IndexOf('\n', before.Span.End.Offset);
            result = lineEnd < 0
                ? text + nl + newStatement
                : text.Insert(lineEnd + 1, newStatement + nl);
        }
        else if (markers.Count > 0)
        {
            var lineStart = LineStart(text, markers.Min(m => m.Span.Start.Offset));
            result = text.Insert(lineStart, newStatement + nl);
        }
        else
        {
            result = text.Length == 0 || text.EndsWith('\n') ? text + newStatement : text + nl + newStatement;
        }

        return result.EndsWith('\n') ? result : result + nl;
    }

    static string Replace(string text, int start, int end, string replacement) =>
        string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(end));

    static int LineStart(string text, int offset)
    {
        var nlBefore = offset > 0 ? text.LastIndexOf('\n', offset - 1) : -1;
        return nlBefore + 1;
    }
}

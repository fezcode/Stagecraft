using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Runner.Picker;

/// <summary>
/// Reads, updates, sorts, and canonically formats <c>&lt;script&gt;.markers.stage</c> sidecar files (spec 02 §9).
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
        var cleanName = SelectorProposer.NormalizeMarkerName(markerName);
        var newLine = $"marker @{cleanName} = {targetExpressionText.Trim()}";

        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in existingContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith('#')) continue;
            if (trimmed.StartsWith("marker ", StringComparison.Ordinal))
            {
                var eqIdx = trimmed.IndexOf('=', StringComparison.Ordinal);
                if (eqIdx > "marker ".Length)
                {
                    var lhs = trimmed["marker ".Length..eqIdx].Trim().TrimStart('@');
                    if (!string.IsNullOrEmpty(lhs))
                    {
                        entries[lhs] = trimmed;
                    }
                }
            }
        }

        entries[cleanName] = newLine;
        var combined = string.Join("\n", entries.Values) + "\n";
        var parsed = StageParser.Parse(combined, "markers.stage");
        return parsed.Diagnostics.Count == 0
            ? StageFormatter.Format(parsed)
            : combined;
    }
}

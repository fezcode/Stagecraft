namespace Stagecraft.Lang.Diagnostics;

/// <summary>"Did you mean …?" suggestions by edit distance.</summary>
public static class Suggest
{
    /// <summary>Case-insensitive Levenshtein distance.</summary>
    public static int Distance(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            var ca = char.ToLowerInvariant(a[i - 1]);
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>Candidates within <paramref name="maxDistance"/> edits, or starting with the input; closest first.</summary>
    public static IReadOnlyList<string> Closest(string input, IEnumerable<string> candidates, int maxDistance = 3, int max = 5)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(candidates);
        // Short inputs get a tighter budget so "x" does not "match" every two-letter word.
        var budget = Math.Min(maxDistance, Math.Max(1, input.Length / 2));
        return [.. candidates
            .Distinct(StringComparer.Ordinal)
            .Where(c => !string.Equals(c, input, StringComparison.Ordinal))
            .Select(c => (Name: c, Distance: Distance(input, c)))
            .Where(x => x.Distance <= budget
                        || (input.Length >= 3 && x.Name.StartsWith(input, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(max)
            .Select(x => x.Name)];
    }

    public static string? Best(string input, IEnumerable<string> candidates) =>
        Closest(input, candidates).FirstOrDefault();

    /// <summary><c>"; did you mean `x`?"</c> or an empty string.</summary>
    public static string DidYouMean(string input, IEnumerable<string> candidates) =>
        Best(input, candidates) is { } best ? $"; did you mean `{best}`?" : "";
}

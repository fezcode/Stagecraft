using System.Globalization;

namespace Stagecraft.Slides.Model;

/// <summary>
/// Helpers over printed terms (<c>TermPrinter</c> output): both parse paths — bound statements and logged
/// <c>events.jsonl</c> directives — see exactly the same token strings, so they share one grammar.
/// </summary>
static class SlideTokens
{
    /// <summary>Slide-body verbs (Catalog.Slides) that may start a new element when found inside another element's rest terms.</summary>
    public static readonly IReadOnlySet<string> ElementVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "kicker", "title", "subtitle", "body", "quote", "author", "code", "image", "video", "logo", "qr", "label", "stat",
        "bullets", "icon", "media", "chip", "shape", "text", "divider", "group", "background", "animate",
    };

    /// <summary>Verbs whose first positional is a string.</summary>
    public static readonly IReadOnlySet<string> TextVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "kicker", "title", "subtitle", "body", "quote", "author", "code", "image", "video", "logo", "qr", "id", "label", "stat",
    };

    public static bool IsString(string tok) => tok.Length >= 2 && (tok[0] == '"' || (tok[0] == 'r' && tok.Length >= 3 && tok[1] == '"'));

    public static bool IsList(string tok) => tok.StartsWith('[') && tok.EndsWith(']');

    public static bool IsPoint(string tok) => tok.StartsWith('(') && tok.EndsWith(')');

    /// <summary>Removes the quotes of a printed string literal and undoes the common escapes.</summary>
    public static string Unquote(string tok)
    {
        var s = tok.Trim();
        if (s.Length >= 6 && s.StartsWith("\"\"\"", StringComparison.Ordinal) && s.EndsWith("\"\"\"", StringComparison.Ordinal)) return s[3..^3].Trim('\r', '\n');
        if (s.StartsWith("r\"", StringComparison.Ordinal) && s.EndsWith('"') && s.Length >= 3) return s[2..^1];
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
        {
            s = s[1..^1];
            return s.Replace("\\\"", "\"", StringComparison.Ordinal)
                    .Replace("\\n", "\n", StringComparison.Ordinal)
                    .Replace("\\t", "\t", StringComparison.Ordinal)
                    .Replace("\\\\", "\\", StringComparison.Ordinal);
        }
        return s;
    }

    /// <summary>Items of a printed list <c>[ "a", "b" ]</c> (quotes respected, so commas inside strings survive).</summary>
    public static List<string> ListItems(string tok)
    {
        var inner = tok.Trim();
        if (inner.StartsWith('[')) inner = inner[1..];
        if (inner.EndsWith(']')) inner = inner[..^1];
        var items = new List<string>();
        var sb = new System.Text.StringBuilder();
        var inString = false;
        for (var i = 0; i < inner.Length; i++)
        {
            var ch = inner[i];
            if (ch == '\\' && inString && i + 1 < inner.Length)
            {
                sb.Append(ch).Append(inner[++i]);
                continue;
            }
            if (ch == '"') inString = !inString;
            if (ch == ',' && !inString)
            {
                Flush();
                continue;
            }
            sb.Append(ch);
        }
        Flush();
        return items;

        void Flush()
        {
            var item = sb.ToString().Trim();
            sb.Clear();
            if (item.Length > 0) items.Add(Unquote(item));
        }
    }

    public static bool IsDuration(string tok)
    {
        var s = tok.Trim();
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase)) return IsNumber(s[..^2]);
        if (s.EndsWith('s')) return IsNumber(s[..^1]);
        return false;
    }

    public static bool IsNumber(string tok) =>
        double.TryParse(tok.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    public static bool IsPercent(string tok) => tok.EndsWith('%') && IsNumber(tok[..^1]);

    /// <summary>Seconds of <c>600ms</c>, <c>1.5s</c> or a bare number (seconds).</summary>
    public static double Seconds(string tok, double fallback = 0.4)
    {
        var s = tok.Trim();
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase) && TryNumber(s[..^2], out var ms)) return ms / 1000.0;
        if (s.EndsWith('s') && TryNumber(s[..^1], out var sec)) return sec;
        return TryNumber(s, out var raw) ? raw : fallback;
    }

    /// <summary>A number with an optional unit suffix (<c>%</c>, <c>deg</c>, <c>px</c>, <c>x</c>) stripped.</summary>
    public static double Number(string tok, double fallback)
    {
        var s = tok.Trim().Trim('"');
        foreach (var unit in new[] { "deg", "px", "dp", "%", "x" })
        {
            if (s.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^unit.Length];
                break;
            }
        }
        return TryNumber(s, out var v) ? v : fallback;
    }

    public static bool TryNumber(string tok, out double value) =>
        double.TryParse(tok.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>Parses <c>(10%, 20%)</c> into two numbers.</summary>
    public static bool TryPair(string tok, out double a, out double b)
    {
        a = 0;
        b = 0;
        if (!IsPoint(tok)) return false;
        var parts = tok.Trim()[1..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2) return false;
        a = Number(parts[0], 0);
        b = Number(parts[1], 0);
        return true;
    }

    /// <summary>Arguments of a printed call <c>name(a, b)</c>; quotes respected.</summary>
    public static bool TryCall(string tok, string name, out string inner)
    {
        inner = "";
        var s = tok.Trim();
        if (!s.StartsWith(name + "(", StringComparison.OrdinalIgnoreCase) || !s.EndsWith(')')) return false;
        inner = s[(name.Length + 1)..^1].Trim();
        return true;
    }

    /// <summary>A colour: theme token (<c>accent</c>, <c>ink</c>, …) or <c>#hex</c>.</summary>
    public static bool IsColor(string tok) =>
        tok.StartsWith('#') || SlideColorTokens.Contains(tok);

    public static readonly IReadOnlySet<string> SlideColorTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "accent", "accent2", "ink", "paper", "muted", "danger", "success", "surface", "white", "black",
    };
}

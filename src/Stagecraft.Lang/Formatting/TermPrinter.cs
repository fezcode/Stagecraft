using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Formatting;

/// <summary>Prints terms canonically. Literals keep their source text; structure gets canonical spacing.</summary>
public static class TermPrinter
{
    public static string Print(Term term) => term switch
    {
        StringTerm s => s.RawText,
        NumberTerm n => n.Text,
        UnitTerm u => u.Text,
        SizeTerm s => s.Text,
        ColorTerm c => c.Hex,
        WordTerm w => w.Name,
        VarTerm v => "{" + v.Name + "}",
        OpTerm o => o.Op,
        PointTerm p => $"({Print(p.X)}, {Print(p.Y)})",
        CallTerm c => $"{c.Name}({string.Join(", ", c.Args.Select(Print))})",
        ListTerm l => l.Items.Count == 0 ? "[]" : $"[ {string.Join(", ", l.Items.Select(Print))} ]",
        MarkerTerm m => "@" + m.Name,
        SelectorTerm s => $"{s.Kind}:{(s.IsRegex ? "~" : "")}{Print(s.Value)}{Index(s.Index)}",
        AttrSelectorTerm a => $"{a.Kind}[{string.Join(", ", a.Attrs.Select(x => $"{x.Name}={Print(x.Value)}"))}]{Index(a.Index)}",
        ChainTerm c => $"{Print(c.Left)} {(c.DirectChild ? ">>" : ">")} {Print(c.Right)}",
        AnchorTerm a => $"{Print(a.Target)}.{a.Name}{(a.Args is null ? "" : $"({string.Join(", ", a.Args.Select(Print))})")}",
        OffsetTerm o => $"{Print(o.Target)} {(o.Negative ? "-" : "+")} {Print(o.Delta)}",
        ChordTerm c => c.Text,
        RateTerm r => $"{r.Duration.Text}/{r.Per}",
        _ => throw new InvalidOperationException($"Unknown term {term.GetType().Name}"),
    };

    static string Index(int? index) => index is { } n ? $" #{n}" : "";

    /// <summary>Terms on one line: single spaces, none before glued terms.</summary>
    public static string PrintInline(IEnumerable<Term> terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var sb = new System.Text.StringBuilder();
        foreach (var t in terms)
        {
            if (sb.Length > 0 && !t.Glued) sb.Append(' ');
            sb.Append(Print(t));
        }
        return sb.ToString();
    }

    /// <summary>One statement on one line without its block, e.g. for plan listings.</summary>
    public static string PrintStatementHead(StatementSyntax s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var head = s.Pin is null ? "" : $"at {(s.Pin.FromTakeStart ? "take " : "")}{Print(s.Pin.Time)} ";
        var terms = PrintInline(s.Terms);
        return head + s.Verb + (terms.Length > 0 ? " " + terms : "") + (s.IsAsync ? " async" : "");
    }
}

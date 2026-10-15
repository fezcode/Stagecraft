using System.Text.RegularExpressions;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Binding;

/// <summary>
/// Turns terms into semantic values. Each <c>Try*</c> returns false without consuming and without diagnostics
/// when the term cannot be that kind of value; when it can, it consumes and may report problems with details.
/// </summary>
public static class ValueBinder
{
    static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    public static bool TryDuration(TermCursor c, BindContext ctx, out double seconds)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ctx);
        if (c.Current is UnitTerm { Kind: UnitKind.Duration } u)
        {
            c.Take();
            seconds = Seconds(u, ctx);
            return true;
        }
        seconds = 0;
        return false;
    }

    public static double Seconds(UnitTerm u, BindContext ctx)
    {
        ArgumentNullException.ThrowIfNull(u);
        ArgumentNullException.ThrowIfNull(ctx);
        return u.Unit switch
        {
            "ms" => u.Value / 1000,
            "m" => u.Value * 60,
            "f" => u.Value / ctx.Fps,
            _ => u.Value,
        };
    }

    public static bool TryCoord(Term t, out Coord coord)
    {
        switch (t)
        {
            case NumberTerm n:
                coord = new Coord(n.Value, CoordUnit.Px);
                return true;
            case UnitTerm { Kind: UnitKind.Dimension } d:
                coord = new Coord(d.Value, d.Unit == "dp" ? CoordUnit.Dp : CoordUnit.Px);
                return true;
            case UnitTerm { Kind: UnitKind.Percent } p:
                coord = new Coord(p.Value, CoordUnit.Percent);
                return true;
            default:
                coord = default;
                return false;
        }
    }

    public static bool TryTarget(TermCursor c, BindContext ctx, out TargetExpr? target)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ctx);
        target = c.Current is { } t ? BindTarget(t, ctx) : null;
        if (target is null) return false;
        c.Take();
        if (target is BetweenTarget between && c.IsWord("at") && c.Peek(1) is NumberTerm f)
        {
            c.Take();
            c.Take();
            target = between with { Fraction = f.Value };
        }
        return true;
    }

    /// <summary>One term as a target, or null when the term is not a target at all.</summary>
    public static TargetExpr? BindTarget(Term term, BindContext ctx)
    {
        ArgumentNullException.ThrowIfNull(term);
        ArgumentNullException.ThrowIfNull(ctx);
        switch (term)
        {
            case SelectorTerm or AttrSelectorTerm or ChainTerm:
                return TrySelector(term, ctx, out var selector) ? new SelectorTarget(selector!) : null;
            case PointTerm p when TryCoord(p.X, out var x) && TryCoord(p.Y, out var y):
                return new WindowPointTarget(x, y);
            case CallTerm { Name: "screen", Args: [NumberTerm sx, NumberTerm sy] } call:
                ctx.Diagnostics.Warning(DiagnosticCodes.ScreenCoordinates, call.Span,
                    "Absolute screen coordinates break when the window moves; prefer window-relative points or selectors");
                return new ScreenPointTarget(sx.Value, sy.Value);
            case CallTerm { Name: "between", Args: [var a, var b] }:
                return BindTarget(a, ctx) is { } ta && BindTarget(b, ctx) is { } tb ? new BetweenTarget(ta, tb, 0.5) : null;
            case MarkerTerm m:
                return new MarkerTarget(m.Name);
            case WordTerm { Name: "cursor" }:
                return new CursorTarget();
            case WordTerm { Name: "focused" }:
                return new FocusedTarget();
            case WordTerm { Name: "window" }:
                return new WindowTarget();
            case AnchorTerm a:
                return BindTarget(a.Target, ctx) is { } inner ? new AnchoredTarget(inner, BindAnchor(a, ctx)) : null;
            case OffsetTerm o when TryCoord(o.Delta.X, out var dx) && TryCoord(o.Delta.Y, out var dy):
                if (BindTarget(o.Target, ctx) is not { } offsetInner) return null;
                return o.Negative
                    ? new OffsetTarget(offsetInner, dx with { Value = -dx.Value }, dy with { Value = -dy.Value })
                    : new OffsetTarget(offsetInner, dx, dy);
            default:
                return null;
        }
    }

    static Anchor BindAnchor(AnchorTerm a, BindContext ctx)
    {
        if (a.Args is null) return new Anchor(a.Name, [], null);
        if (a.Name == "at")
        {
            if (a.Args is [NumberTerm fx, NumberTerm fy] && fx.Value is >= 0 and <= 1 && fy.Value is >= 0 and <= 1)
            {
                return new Anchor(a.Name, [fx.Value, fy.Value], null);
            }
            ctx.Diagnostics.Error(DiagnosticCodes.WrongType, a.Span, "`.at(x, y)` takes two fractions between 0 and 1, like `.at(0.3, 0.9)`");
            return new Anchor(a.Name, [0.5, 0.5], null);
        }
        if (a.Args is [var inset] && TryCoord(inset, out var coord)) return new Anchor(a.Name, [], coord);
        ctx.Diagnostics.Error(DiagnosticCodes.WrongType, a.Span, $"`.{a.Name}(…)` takes one inset, like `.{a.Name}(0)` or `.{a.Name}(25%)`");
        return new Anchor(a.Name, [], null);
    }

    public static bool TrySelector(Term t, BindContext ctx, out Selector? selector)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        selector = t switch
        {
            SelectorTerm s => BindSimple(s, ctx),
            AttrSelectorTerm a => BindAttributes(a, ctx),
            ChainTerm c when TrySelector(c.Left, ctx, out var left) && TrySelector(c.Right, ctx, out var right) =>
                new ChainSelector(left!, c.DirectChild, right!),
            _ => null,
        };
        return selector is not null;
    }

    static void CheckKind(string kind, Syntax.Term term, BindContext ctx)
    {
        if (ctx.RoleNames.Contains(kind)) return;
        ctx.Diagnostics.Error(DiagnosticCodes.UnknownName, term.Span,
            $"Unknown selector kind `{kind}`{Suggest.DidYouMean(kind, ctx.RoleNames)}");
    }

    static SimpleSelector BindSimple(SelectorTerm s, BindContext ctx)
    {
        CheckKind(s.Kind, s, ctx);
        NameMatch name = s.Value switch
        {
            VarTerm v => new ParameterName(v.Name),
            StringTerm str when s.IsRegex => Regex(str, ctx),
            StringTerm str => new ExactName(str.Value),
            _ => new ExactName(StringLiteral.Constant("")),
        };
        return new SimpleSelector(s.Kind, name, new Dictionary<string, NameMatch>(), s.Index);
    }

    static RegexName Regex(StringTerm str, BindContext ctx)
    {
        var pattern = str.Value.Display;
        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
        }
        catch (ArgumentException ex)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.InvalidRegex, str.Span, $"Invalid regular expression: {ex.Message}");
        }
        return new RegexName(pattern);
    }

    static SimpleSelector BindAttributes(AttrSelectorTerm a, BindContext ctx)
    {
        CheckKind(a.Kind, a, ctx);
        var attrs = new Dictionary<string, NameMatch>(StringComparer.Ordinal);
        foreach (var attr in a.Attrs)
        {
            if (!SelectorVocabulary.Attributes.Contains(attr.Name))
            {
                ctx.Diagnostics.Error(DiagnosticCodes.UnknownOption, attr.Span,
                    $"Unknown selector attribute `{attr.Name}` (use name, id, type, class or help){Suggest.DidYouMean(attr.Name, SelectorVocabulary.Attributes)}");
                continue;
            }
            NameMatch value = attr.Value switch
            {
                StringTerm s => new ExactName(s.Value),
                WordTerm w => new ExactName(StringLiteral.Constant(w.Name)),
                NumberTerm n => new ExactName(StringLiteral.Constant(n.Text)),
                VarTerm v => new ParameterName(v.Name),
                _ => new ExactName(StringLiteral.Constant(Formatting.TermPrinter.Print(attr.Value))),
            };
            if (attr.Name == "type" && value is ExactName { Text.IsConstant: true } typeName
                && !SelectorVocabulary.ControlTypes.Contains(typeName.Text.ConstantText))
            {
                ctx.Diagnostics.Error(DiagnosticCodes.UnknownName, attr.Value.Span,
                    $"Unknown control type `{typeName.Text.ConstantText}`{Suggest.DidYouMean(typeName.Text.ConstantText, SelectorVocabulary.ControlTypes)}");
            }
            attrs[attr.Name] = value;
        }
        return new SimpleSelector(a.Kind, attrs.GetValueOrDefault("name"), attrs, a.Index);
    }

    public static bool TryRect(TermCursor c, BindContext ctx, out RectExpr? rect)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(ctx);
        rect = c.Current is { } t ? BindRect(t, ctx) : null;
        if (rect is null) return false;
        c.Take();
        if (c.IsWord("padded") && c.Peek(1) is NumberTerm pad)
        {
            c.Take();
            c.Take();
            rect = new PaddedRect(rect, pad.Value);
        }
        return true;
    }

    static RectExpr? BindRect(Term t, BindContext ctx)
    {
        switch (t)
        {
            case WordTerm { Name: "window" }:
                return new WindowRect();
            case CallTerm { Name: "rect", Args: [PointTerm origin, SizeTerm size] } when TryCoord(origin.X, out var x) && TryCoord(origin.Y, out var y):
                return new LiteralRect(x, y, size.Width, size.Height);
            case CallTerm { Name: "rect", Args: [var inner] }:
                return BindTarget(inner, ctx) is { } target ? new TargetRect(target) : null;
            case CallTerm { Name: "rect" } bad:
                ctx.Diagnostics.Error(DiagnosticCodes.WrongType, bad.Span, "`rect(…)` takes a target, or a point and a size like `rect((0, 0), 400x300)`");
                return new WindowRect();
            case CallTerm { Name: "union" } union:
                var parts = union.Args.Select(a => BindRect(a, ctx)).ToList();
                if (parts.Any(p => p is null) || parts.Count < 2)
                {
                    ctx.Diagnostics.Error(DiagnosticCodes.WrongType, union.Span, "`union(…)` takes two or more targets or rects");
                }
                return new UnionRect([.. parts.OfType<RectExpr>()]);
            default:
                return BindTarget(t, ctx) is { } target2 ? new TargetRect(target2) : null;
        }
    }

    /// <summary><c>[monitor] (n | primary | "\\.\DISPLAY2")</c></summary>
    public static bool TryMonitor(TermCursor c, out MonitorRef? monitor)
    {
        ArgumentNullException.ThrowIfNull(c);
        var start = c.Position;
        if (c.IsWord("monitor")) c.Take();
        monitor = c.Current switch
        {
            NumberTerm n when n.Value >= 1 && n.Value == Math.Floor(n.Value) => new MonitorRef((int)n.Value, false, null),
            WordTerm { Name: "primary" } => new MonitorRef(null, true, null),
            StringTerm s when s.Value.IsConstant => new MonitorRef(null, false, s.Value.ConstantText),
            _ => null,
        };
        if (monitor is null)
        {
            c.Position = start;
            return false;
        }
        c.Take();
        return true;
    }

    /// <summary><c>[take] &lt;duration&gt;</c></summary>
    public static TimePoint? TryTime(TermCursor c, BindContext ctx)
    {
        ArgumentNullException.ThrowIfNull(c);
        var start = c.Position;
        var fromTake = false;
        if (c.IsWord("take"))
        {
            c.Take();
            fromTake = true;
        }
        if (TryDuration(c, ctx, out var seconds)) return new TimePoint(seconds, fromTake);
        c.Position = start;
        return null;
    }

    /// <summary>A chord-like term. Returns true with a null chord (and a diagnostic) when the chord is invalid.</summary>
    public static bool TryChord(Term t, BindContext ctx, out KeyChord? chord)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        chord = null;
        var text = t switch
        {
            ChordTerm c => c.Text,
            WordTerm w => w.Name,
            NumberTerm n => n.Text,
            _ => null,
        };
        if (text is null) return false;
        if (!KeyChord.TryParse(text, out chord, out var error, out var forbidden))
        {
            ctx.Diagnostics.Error(forbidden ? DiagnosticCodes.ForbiddenChord : DiagnosticCodes.UnknownKey, t.Span, error!);
            chord = null;
        }
        return true;
    }
}

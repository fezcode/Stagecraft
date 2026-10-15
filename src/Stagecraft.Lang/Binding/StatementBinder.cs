using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using ValueType = Stagecraft.Lang.Registry.ValueType;

namespace Stagecraft.Lang.Binding;

/// <summary>
/// Binds a generic statement against its <see cref="VerbSpec"/>: words that name options take their values,
/// everything else fills positionals by type, in order, skipping optional positionals that do not fit.
/// </summary>
public static class StatementBinder
{
    public static BoundStatement? Bind(StatementSyntax s, Ctx ctx, BindContext bind, StatementRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(bind);
        ArgumentNullException.ThrowIfNull(registry);
        var firstWord = s.Terms.Count > 0 ? (s.Terms[0] as WordTerm)?.Name : null;
        var spec = registry.Lookup(s.Verb, firstWord, ctx, out var consumed);
        if (spec is null)
        {
            ReportUnknownVerb(s, ctx, bind, registry);
            return null;
        }

        var cursor = new TermCursor(s.Terms, consumed ? 1 : 0);
        var rest = new List<Term>();
        BoundValues values;
        if (spec.CustomBind is { } custom)
        {
            values = custom(s, cursor, bind) ?? new BoundValues();
            BindTrailingOptions(spec, cursor, values, bind, s);
        }
        else
        {
            values = BindArguments(spec, s, cursor, bind, rest);
        }

        CheckBlock(spec, s, bind);
        TimePoint? pin = s.Pin is { Time: UnitTerm time } p ? new TimePoint(ValueBinder.Seconds(time, bind), p.FromTakeStart) : null;
        return new BoundStatement
        {
            Syntax = s, Spec = spec, Values = values, Rest = rest, IsAsync = s.IsAsync, Pin = pin, Path = bind.Diagnostics.Path,
        };
    }

    static void ReportUnknownVerb(StatementSyntax s, Ctx ctx, BindContext bind, StatementRegistry registry)
    {
        var all = registry.ByName(s.Verb).ToList();
        var inContext = all.Where(v => (v.Contexts & ctx) != 0).ToList();
        if (inContext.Count > 0)
        {
            var subs = string.Join(", ", inContext.Select(v => v.SubVerb).OfType<string>().Select(x => $"`{x}`"));
            bind.Diagnostics.Error(DiagnosticCodes.UnknownStatement, s.VerbSpan, $"`{s.Verb}` needs one of: {subs}");
        }
        else if (all.Count > 0)
        {
            var where = string.Join(" or ", all.Select(v => v.Contexts).Aggregate(Ctx.None, (a, b) => a | b) switch
            {
                var c => DescribeContexts(c),
            });
            bind.Diagnostics.Error(DiagnosticCodes.NotAllowedHere, s.VerbSpan, $"`{s.Verb}` is not allowed here (allowed in {where})");
        }
        else
        {
            var candidates = registry.Verbs.Where(v => (v.Contexts & ctx) != 0).Select(v => v.Name).Distinct();
            bind.Diagnostics.Error(DiagnosticCodes.UnknownStatement, s.VerbSpan, $"Unknown statement `{s.Verb}`{Suggest.DidYouMean(s.Verb, candidates)}");
        }
    }

    static IEnumerable<string> DescribeContexts(Ctx c)
    {
        if (c.HasFlag(Ctx.File) && !c.HasFlag(Ctx.Action)) yield return "the file header";
        if (c.HasFlag(Ctx.Target)) yield return "a target block";
        if (c.HasFlag(Ctx.Action)) yield return "scenes and blocks";
        if (c.HasFlag(Ctx.Slide)) yield return "slides";
    }

    static void CheckBlock(VerbSpec spec, StatementSyntax s, BindContext bind)
    {
        if (spec.Block == BlockRule.Required && s.Block is null)
        {
            bind.Diagnostics.Error(DiagnosticCodes.BlockRule, s.Span, $"`{spec.FullName}` needs a `{{ … }}` block");
        }
        else if (spec.Block == BlockRule.None && s.Block is not null)
        {
            bind.Diagnostics.Error(DiagnosticCodes.BlockRule, s.Block.Span, $"`{spec.FullName}` does not take a block");
        }
    }

    static BoundValues BindArguments(VerbSpec spec, StatementSyntax s, TermCursor cursor, BindContext bind, List<Term> rest)
    {
        var values = new BoundValues();
        var options = StatementRegistry.OptionsFor(spec);
        var positionals = spec.Positionals;
        var posIndex = 0;
        var attempted = new HashSet<string>(StringComparer.Ordinal); // invalid values are reported once, not again as missing
        while (!cursor.AtEnd)
        {
            var t = cursor.Current!;
            if (t is WordTerm w && options.FirstOrDefault(o => o.Name == w.Name) is { } opt && !PositionalAllowsWord(positionals, posIndex, w.Name))
            {
                cursor.Take();
                BindOption(opt, cursor, values, bind, spec, w.Span);
                continue;
            }

            var bound = false;
            for (var i = posIndex; i < positionals.Count; i++)
            {
                var p = positionals[i];
                if (!Accepts(p, cursor, bind)) continue;
                var value = BindValue(p, cursor, bind, spec.FullName, s.Span, strict: true);
                attempted.Add(p.Name);
                if (p.Repeat)
                {
                    if (value is not null) AppendToList(values, p.Name, value);
                    posIndex = i;
                }
                else
                {
                    if (value is not null) values.Set(p.Name, value);
                    posIndex = i + 1;
                }
                bound = true;
                break;
            }
            if (bound) continue;

            if (spec.AllowRest)
            {
                rest.Add(cursor.Take());
                continue;
            }
            if (positionals.Skip(posIndex).FirstOrDefault(p => !values.Has(p.Name)) is { Type: ValueType.Condition } condition)
            {
                // Let the condition binder explain what is wrong (`visibel`, a dangling `and`) instead of a generic error.
                BindValue(condition, cursor, bind, spec.FullName, s.Span, strict: false);
                attempted.Add(condition.Name);
                posIndex = positionals.Count;
                continue;
            }
            if (t is WordTerm misspelt && MisspeltPositional(positionals, posIndex, values, options, misspelt.Name) is { } index)
            {
                // e.g. `cursor arrow-modrn`: report it as an unknown cursor style, not as an unknown option.
                BindValue(positionals[index], cursor, bind, spec.FullName, s.Span, strict: false);
                attempted.Add(positionals[index].Name);
                posIndex = index + 1;
                continue;
            }
            ReportUnmatched(spec, cursor, positionals, posIndex, values, options, bind);
        }

        foreach (var p in positionals.Where(p => p.Required && !values.Has(p.Name) && !attempted.Contains(p.Name)))
        {
            bind.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, $"`{spec.FullName}` needs {Describe(p)}");
        }
        foreach (var o in spec.Options.Where(o => o.Required && !values.Has(o.Name)))
        {
            bind.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, $"`{spec.FullName}` needs `{o.Name} {Placeholder(o)}`");
        }
        return values;
    }

    /// <summary>After a custom binder: allow the universal options, report anything else.</summary>
    static void BindTrailingOptions(VerbSpec spec, TermCursor cursor, BoundValues values, BindContext bind, StatementSyntax s)
    {
        var options = StatementRegistry.OptionsFor(spec);
        while (!cursor.AtEnd)
        {
            if (cursor.Current is WordTerm w && options.FirstOrDefault(o => o.Name == w.Name) is { } opt)
            {
                cursor.Take();
                BindOption(opt, cursor, values, bind, spec, w.Span);
                continue;
            }
            var extra = cursor.Take();
            bind.Diagnostics.Error(DiagnosticCodes.UnexpectedArgument, extra.Span,
                $"Unexpected `{Formatting.TermPrinter.Print(extra)}` in `{s.Verb}` (written `{s.Verb} {spec.CustomSyntax}`)");
        }
    }

    static void BindOption(ArgSpec opt, TermCursor cursor, BoundValues values, BindContext bind, VerbSpec spec, SourceSpan nameSpan)
    {
        object? value;
        if (opt.Type == ValueType.Flag)
        {
            value = true;
        }
        else if (cursor.AtEnd)
        {
            bind.Diagnostics.Error(DiagnosticCodes.MissingArgument, nameSpan, $"`{opt.Name}` needs {Describe(opt)}");
            return;
        }
        else
        {
            value = BindValue(opt, cursor, bind, spec.FullName, nameSpan, strict: false);
        }
        if (value is null) return;
        if (opt.Repeat)
        {
            AppendToList(values, opt.Name, value);
        }
        else if (values.Has(opt.Name))
        {
            bind.Diagnostics.Error(DiagnosticCodes.DuplicateOption, nameSpan, $"`{opt.Name}` is given twice");
        }
        else
        {
            values.Set(opt.Name, value);
        }
    }

    static void ReportUnmatched(VerbSpec spec, TermCursor cursor, IReadOnlyList<ArgSpec> positionals, int posIndex, BoundValues values,
                                IReadOnlyList<ArgSpec> options, BindContext bind)
    {
        var t = cursor.Take();
        var wantsDuration = positionals.Skip(posIndex).Any(p => p.Type == ValueType.Duration && !values.Has(p.Name));
        switch (t)
        {
            case NumberTerm n when wantsDuration:
                bind.Diagnostics.Error(DiagnosticCodes.DurationNeedsUnit, n.Span, $"Duration needs a unit: `{n.Text}` → `{n.Text}s`",
                    [new TextEdit(n.Span, n.Text + "s")]);
                break;
            case WordTerm w:
                var known = options.Select(o => o.Name).Concat(positionals.Skip(posIndex).SelectMany(p => p.AllWords));
                bind.Diagnostics.Error(DiagnosticCodes.UnknownOption, w.Span,
                    $"Unknown option `{w.Name}` for `{spec.FullName}`{Suggest.DidYouMean(w.Name, known)}");
                break;
            default:
                bind.Diagnostics.Error(DiagnosticCodes.UnexpectedArgument, t.Span,
                    $"Unexpected `{Formatting.TermPrinter.Print(t)}` for `{spec.FullName}`");
                break;
        }
    }

    /// <summary>
    /// The unfilled word positional whose allowed words are closer to <paramref name="word"/> than any option name,
    /// or the next unfilled required one when nothing is close at all.
    /// </summary>
    static int? MisspeltPositional(IReadOnlyList<ArgSpec> positionals, int from, BoundValues values, IReadOnlyList<ArgSpec> options, string word)
    {
        var optionDistance = options.Select(o => Suggest.Distance(word, o.Name)).DefaultIfEmpty(int.MaxValue).Min();
        int? bestIndex = null;
        var bestDistance = int.MaxValue;
        for (var i = from; i < positionals.Count; i++)
        {
            var p = positionals[i];
            var words = CandidateWords(p).ToList();
            if (values.Has(p.Name) || words.Count == 0) continue;
            var d = words.Min(x => Suggest.Distance(word, x));
            if (d < bestDistance)
            {
                bestDistance = d;
                bestIndex = i;
            }
        }
        if (bestIndex is null) return null;
        if (bestDistance <= optionDistance) return bestIndex;
        return Suggest.Best(word, options.Select(o => o.Name)) is null && positionals[bestIndex.Value].Required ? bestIndex : null;
    }

    static IEnumerable<string> CandidateWords(ArgSpec p) => p.Type switch
    {
        ValueType.Word => p.AllWords,
        ValueType.Transition => NameSets.Transitions.Names,
        ValueType.Easing => NameSets.Easings.Names,
        _ => [],
    };

    static bool PositionalAllowsWord(IReadOnlyList<ArgSpec> positionals, int from, string word) =>
        positionals.Skip(from).Any(p => p.AllowsWord(word));

    static void AppendToList(BoundValues values, string name, object value)
    {
        if (!values.Has(name)) values.Set(name, CreateList(value));
        AddToList(values.Get<object>(name), value);
    }

    static object CreateList(object first) => first switch
    {
        KeyChord => new List<KeyChord>(),
        Assignment => new List<Assignment>(),
        _ => new List<object>(),
    };

    static void AddToList(object list, object value)
    {
        switch (list)
        {
            case List<KeyChord> chords when value is KeyChord chord: chords.Add(chord); break;
            case List<Assignment> assignments when value is Assignment assignment: assignments.Add(assignment); break;
            case List<object> objects: objects.Add(value); break;
        }
    }

    /// <summary>Whether the term(s) at the cursor fit this argument, without consuming or reporting anything.</summary>
    static bool Accepts(ArgSpec spec, TermCursor cursor, BindContext bind)
    {
        var start = cursor.Position;
        var scratch = new BindContext(new DiagnosticBag(bind.Diagnostics.Path), bind.Fps) { RoleNames = bind.RoleNames };
        var ok = TryValue(spec, cursor, scratch, strict: true, out _);
        cursor.Position = start;
        return ok;
    }

    /// <summary>Binds and consumes a value for <paramref name="spec"/>; reports a diagnostic and returns null if it cannot.</summary>
    internal static object? BindValue(ArgSpec spec, TermCursor cursor, BindContext bind, string verb, SourceSpan where, bool strict = false)
    {
        if (TryValue(spec, cursor, bind, strict, out var value)) return value;
        var t = cursor.Current;
        if (t is null)
        {
            bind.Diagnostics.Error(DiagnosticCodes.MissingArgument, where, $"`{spec.Name}` needs {Describe(spec)}");
            return null;
        }
        cursor.Take();
        if (t is NumberTerm n && spec.Type == ValueType.Duration)
        {
            bind.Diagnostics.Error(DiagnosticCodes.DurationNeedsUnit, n.Span, $"Duration needs a unit: `{n.Text}` → `{n.Text}s`",
                [new TextEdit(n.Span, n.Text + "s")]);
        }
        else
        {
            bind.Diagnostics.Error(DiagnosticCodes.WrongType, t.Span,
                $"`{spec.Name}` of `{verb}` needs {Describe(spec)}, found `{Formatting.TermPrinter.Print(t)}`");
        }
        return null;
    }

    static bool TryValue(ArgSpec spec, TermCursor c, BindContext ctx, bool strict, out object? value)
    {
        value = null;
        var t = c.Current;
        if (spec.Type == ValueType.Flag)
        {
            value = true;
            return true;
        }
        if (t is null) return false;

        // Extra words accepted by non-word types (e.g. `fit` for a scale, `top` for a caption position).
        if (spec.Type != ValueType.Word && t is WordTerm extra && spec.Words.Contains(extra.Name))
        {
            c.Take();
            value = extra.Name;
            return true;
        }

        switch (spec.Type)
        {
            case ValueType.String when t is StringTerm s:
                c.Take();
                value = s.Value;
                return true;
            case ValueType.Number when t is NumberTerm n:
                c.Take();
                value = n.Value;
                return true;
            case ValueType.Integer when t is NumberTerm n && n.Value == Math.Floor(n.Value):
                c.Take();
                value = (int)n.Value;
                return true;
            case ValueType.Duration:
                if (!ValueBinder.TryDuration(c, ctx, out var seconds)) return false;
                value = seconds;
                return true;
            case ValueType.Scale when t is UnitTerm { Kind: UnitKind.Scale } u:
                c.Take();
                value = u.Value;
                return true;
            case ValueType.Percent when t is UnitTerm { Kind: UnitKind.Percent } u:
                c.Take();
                value = u.Value;
                return true;
            case ValueType.Size when t is SizeTerm size:
                c.Take();
                value = (size.Width, size.Height);
                return true;
            case ValueType.Point when t is PointTerm && ValueBinder.BindTarget(t, ctx) is WindowPointTarget point:
                c.Take();
                value = point;
                return true;
            case ValueType.Color:
                return TryColor(c, t, out value);
            case ValueType.Word when t is WordTerm w:
                return TryWord(spec, c, w, ctx, strict, out value);
            case ValueType.Bool when t is WordTerm { Name: "on" or "off" or "true" or "false" or "yes" or "no" } b:
                c.Take();
                value = b.Name is "on" or "true" or "yes";
                return true;
            case ValueType.Target:
                if (!ValueBinder.TryTarget(c, ctx, out var target)) return false;
                value = target;
                return true;
            case ValueType.Rect:
                if (!ValueBinder.TryRect(c, ctx, out var rect)) return false;
                value = rect;
                return true;
            case ValueType.Condition:
                var condition = ConditionBinder.Bind(c, ctx);
                if (condition is null)
                {
                    c.Position = c.Terms.Count; // the condition binder reported the problem
                    return !strict;
                }
                value = condition;
                return true;
            case ValueType.Chord:
                if (!ValueBinder.TryChord(t, ctx, out var chord)) return false;
                c.Take();
                value = chord;
                return true;
            case ValueType.Easing:
                return TryEasing(c, t, ctx, strict, out value);
            case ValueType.Time:
                value = ValueBinder.TryTime(c, ctx);
                return value is not null;
            case ValueType.Monitor:
                if (!ValueBinder.TryMonitor(c, out var monitor)) return false;
                value = monitor;
                return true;
            case ValueType.Icon when t is SelectorTerm { Value: StringTerm name } icon && NameSets.IconSets.Contains(icon.Kind):
                c.Take();
                value = new IconRef(icon.Kind, name.Value.Display);
                return true;
            case ValueType.StringList when t is ListTerm list && list.Items.All(i => i is StringTerm):
                c.Take();
                value = list.Items.Cast<StringTerm>().Select(i => i.Value).ToList();
                return true;
            case ValueType.Transition when t is WordTerm w:
                return TryTransition(c, w, ctx, strict, out value);
            case ValueType.MatchString:
                return TryMatchString(c, t, out value);
            case ValueType.Assignment when t is WordTerm name && c.Peek(1) is OpTerm { Op: "=" } && c.Peek(2) is StringTerm v:
                c.Take();
                c.Take();
                c.Take();
                value = new Assignment(name.Name, v.Value);
                return true;
            case ValueType.LifeSpan:
                if (ValueBinder.TryDuration(c, ctx, out var life))
                {
                    value = new LifeSpan(life, null);
                    return true;
                }
                if (t is WordTerm { Name: "scene" or "take" } scope)
                {
                    c.Take();
                    value = new LifeSpan(null, scope.Name);
                    return true;
                }
                return false;
            case ValueType.Rate when t is RateTerm rate:
                c.Take();
                value = new Rate(ValueBinder.Seconds(rate.Duration, ctx), rate.Per);
                return true;
            case ValueType.Rate:
                if (!ValueBinder.TryDuration(c, ctx, out var perChar)) return false;
                value = new Rate(perChar, "char");
                return true;
            case ValueType.WindowRef:
                return TryWindowRef(c, t, out value);
            case ValueType.Dimension:
                if (t is NumberTerm or UnitTerm { Kind: UnitKind.Dimension } && ValueBinder.TryCoord(t, out var coord))
                {
                    c.Take();
                    value = coord;
                    return true;
                }
                return false;
            case ValueType.Any:
                value = c.Take();
                return true;
            default:
                return false;
        }
    }

    static bool TryWord(ArgSpec spec, TermCursor c, WordTerm w, BindContext ctx, bool strict, out object? value)
    {
        value = null;
        var constrained = spec.Words.Count > 0 || spec.Names is not null;
        if (!constrained || spec.AllowsWord(w.Name))
        {
            c.Take();
            value = w.Name;
            return true;
        }
        if (strict) return false;
        c.Take();
        var what = spec.Names?.What ?? $"value for `{spec.Name}`";
        ctx.Diagnostics.Error(DiagnosticCodes.UnknownName, w.Span, $"Unknown {what} `{w.Name}`{Suggest.DidYouMean(w.Name, spec.AllWords)}");
        return true; // consumed and reported
    }

    static bool TryColor(TermCursor c, Term t, out object? value)
    {
        value = t switch
        {
            ColorTerm color => color.Hex,
            WordTerm w when NameSets.ThemeTokens.Contains(w.Name) => w.Name,
            CallTerm { Name: "rgb" or "hsl" } call => Formatting.TermPrinter.Print(call),
            _ => null,
        };
        if (value is null) return false;
        c.Take();
        return true;
    }

    static bool TryEasing(TermCursor c, Term t, BindContext ctx, bool strict, out object? value)
    {
        value = null;
        if (t is CallTerm { Name: "spring", Args: [NumberTerm, NumberTerm] } spring)
        {
            c.Take();
            value = Formatting.TermPrinter.Print(spring);
            return true;
        }
        if (t is not WordTerm w) return false;
        return TryWord(new ArgSpec("ease", ValueType.Word) { Names = NameSets.Easings }, c, w, ctx, strict, out value);
    }

    static bool TryTransition(TermCursor c, WordTerm w, BindContext ctx, bool strict, out object? value)
    {
        value = null;
        if (!TryWord(new ArgSpec("transition", ValueType.Word) { Names = NameSets.Transitions }, c, w, ctx, strict, out _)) return false;
        double? seconds = null;
        string? color = null;
        for (var i = 0; i < 2 && !c.AtEnd; i++)
        {
            if (seconds is null && ValueBinder.TryDuration(c, ctx, out var d)) seconds = d;
            else if (color is null && c.Current is ColorTerm col)
            {
                c.Take();
                color = col.Hex;
            }
        }
        value = new TransitionSpec(w.Name, seconds, color);
        return true;
    }

    static bool TryMatchString(TermCursor c, Term t, out object? value)
    {
        value = null;
        if (t is StringTerm exact)
        {
            c.Take();
            value = new MatchString(false, exact.Value);
            return true;
        }
        if (t is OpTerm { Op: "~" or "=" } op && c.Peek(1) is StringTerm s)
        {
            c.Take();
            c.Take();
            value = new MatchString(op.Op == "~", s.Value);
            return true;
        }
        return false;
    }

    static bool TryWindowRef(TermCursor c, Term t, out object? value)
    {
        value = t switch
        {
            StringTerm s => s.Value.Display,
            SelectorTerm { Kind: "window", Value: StringTerm s } => s.Value.Display,
            WordTerm { Name: "window" } => "",
            _ => null,
        };
        if (value is null) return false;
        c.Take();
        return true;
    }

    /// <summary>How an argument is written, for messages and docs: <c>&lt;target&gt;</c>, <c>up|down</c>.</summary>
    public static string Placeholder(ArgSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Type == ValueType.Word) return spec.Names is { } set ? $"<{set.What}>" : string.Join('|', spec.Words);
        var basic = spec.Type switch
        {
            ValueType.Flag => "",
            ValueType.String => $"\"{spec.Name}\"",
            ValueType.Number => "<number>",
            ValueType.Integer => "<integer>",
            ValueType.Duration => "<duration>",
            ValueType.Scale => "<scale>x",
            ValueType.Percent => "<percent>%",
            ValueType.Size => "<W>x<H>",
            ValueType.Point => "(x, y)",
            ValueType.Color => "<colour>",
            ValueType.Bool => "on|off",
            ValueType.Target => "<target>",
            ValueType.Rect => "<rect>",
            ValueType.Condition => "<condition>",
            ValueType.Chord => "<chord>",
            ValueType.Easing => "<easing>",
            ValueType.Time => "[take] <duration>",
            ValueType.Monitor => "<n>|primary|\"device\"",
            ValueType.Icon => "lucide:\"name\"",
            ValueType.StringList => "[ \"…\", … ]",
            ValueType.Transition => "<transition> [<duration>]",
            ValueType.MatchString => "~ \"regex\" | = \"text\"",
            ValueType.Assignment => "NAME = \"value\"",
            ValueType.LifeSpan => "<duration>|scene|take",
            ValueType.Rate => "<duration>/char",
            ValueType.WindowRef => "\"target\"",
            ValueType.Dimension => "<n>|<n>px",
            _ => "<value>",
        };
        return spec.Words.Count > 0 ? basic + "|" + string.Join('|', spec.Words) : basic;
    }

    static string Describe(ArgSpec spec) => $"`{Placeholder(spec)}`";
}

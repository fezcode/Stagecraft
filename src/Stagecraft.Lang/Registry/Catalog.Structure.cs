using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Syntax;

namespace Stagecraft.Lang.Registry;

/// <summary>The verb catalog. Each part lives in its own file: structure, live, render, slides.</summary>
static partial class Catalog
{
    public static IEnumerable<VerbSpec> All() => Structure().Concat(Live()).Concat(Render()).Concat(Slides());

    // ---- builders ---------------------------------------------------------------------------------------------

    static ArgSpec A(string name, ValueType type, bool req = false, NameSet? names = null, string[]? words = null, bool repeat = false) =>
        new(name, type) { Required = req, Names = names, Words = words ?? [], Repeat = repeat };

    static ArgSpec Req(string name, ValueType type, NameSet? names = null, string[]? words = null) => A(name, type, req: true, names, words);

    static ArgSpec Flag(string name) => new(name, ValueType.Flag);

    static ArgSpec W(string name, params string[] words) => A(name, ValueType.Word, words: words);

    static ArgSpec Dur(string name = "duration") => new(name, ValueType.Duration);

    // ---- header, structure, control, target body --------------------------------------------------------------

    static IEnumerable<VerbSpec> Structure()
    {
        const StatementKind H = StatementKind.Header;
        yield return new("title", H, Ctx.File) { Positionals = [Req("text", ValueType.String)], Summary = "Title of the video" };
        yield return new("output", H, Ctx.File) { Positionals = [Req("path", ValueType.String)], Summary = "Output file of the render (default: the script name with .mp4, next to it)" };
        yield return new("canvas", H, Ctx.File)
        {
            Positionals = [Req("size", ValueType.Size)], Options = [A("fps", ValueType.Integer)],
            Summary = "Final video size and frame rate (default: target size, 60 fps)",
        };
        yield return new("speed", H, Ctx.File) { Positionals = [Req("factor", ValueType.Number)], Summary = "Multiplier for all authored durations (2.0 = twice as fast)" };
        yield return new("theme", H, Ctx.File) { Positionals = [Req("name", ValueType.String)], Summary = "Render and slide theme" };
        yield return new("use", H, Ctx.File) { SubVerb = "preset", Positionals = [Req("name", ValueType.String)], Summary = "Bundle of render defaults" };
        yield return new("import", H, Ctx.File) { Positionals = [Req("path", ValueType.String)], Summary = "Bring in another file's defines, lets and markers" };
        yield return new("target", H, Ctx.File)
        {
            Positionals = [Req("name", ValueType.String)], Block = BlockRule.Required, BlockContext = Ctx.Target,
            Summary = "An application to drive: how to launch or attach, find, place and wait for it",
        };
        yield return new("capture", H, Ctx.File) { SubVerb = "window", Positionals = [Req("target", ValueType.String)], Summary = "Record only this target's window (default: the first target)" };
        yield return new("capture", H, Ctx.File) { SubVerb = "monitor", Positionals = [Req("monitor", ValueType.Monitor)], Summary = "Record a whole monitor (privacy preflight applies)" };
        yield return new("capture", H, Ctx.File)
        {
            SubVerb = "region", Positionals = [Req("origin", ValueType.Point), Req("size", ValueType.Size)],
            Options = [Req("monitor", ValueType.Monitor)], Summary = "Record a region of a monitor (privacy preflight applies)",
        };

        yield return new("scene", StatementKind.Structure, Ctx.File)
        {
            Positionals = [Req("name", ValueType.String)],
            Options = [A("transition", ValueType.Transition), A("background", ValueType.Color), A("chapter", ValueType.Bool), Flag("hidden")],
            Block = BlockRule.Required, Summary = "A named part of the video; `hidden` runs live but is cut from the render",
        };
        yield return new("together", StatementKind.Structure, Ctx.Script) { Block = BlockRule.Required, Summary = "Run children at the same time; ends with the longest" };
        yield return new("sequence", StatementKind.Structure, Ctx.Script) { Block = BlockRule.Required, Summary = "Run children one after another (inside together)" };
        yield return new("repeat", StatementKind.Structure, Ctx.Script)
        {
            Positionals = [Req("count", ValueType.Integer)], Block = BlockRule.Required, Summary = "Run the block n times",
        };
        yield return new("use", StatementKind.Structure, Ctx.Script)
        {
            CustomBind = BindUse, CustomSyntax = "name(args…)", Summary = "Expand a define inline",
        };
        yield return new("let", StatementKind.Structure, Ctx.Script)
        {
            CustomBind = BindLet, CustomSyntax = "name = value", Summary = "Bind a value (string, number, duration, selector, point, colour)",
        };
        yield return new("define", StatementKind.Structure, Ctx.Script)
        {
            CustomBind = BindDefine, CustomSyntax = "name(param, …)", Block = BlockRule.Required, Summary = "A reusable block, expanded by `use`",
        };
        yield return new("marker", StatementKind.Structure, Ctx.Script)
        {
            CustomBind = BindMarker, CustomSyntax = "@name = <target> [at <fraction>]", Summary = "A named point",
        };

        yield return new("set", StatementKind.Control, Ctx.Script)
        {
            CustomBind = BindSet, CustomSyntax = "<option> <value>",
            Summary = "Runtime option: " + string.Join(", ", SetOptions.Select(o => $"`{o.Name}`")) + ", `theme.<token>`",
        };
        yield return new("log", StatementKind.Control, Ctx.Script) { Positionals = [Req("message", ValueType.String)], Summary = "Write to run.log and the event log" };
        yield return new("checkpoint", StatementKind.Control, Ctx.Script) { Positionals = [Req("name", ValueType.String)], Summary = "Named point; `run --from` resumes there" };
        yield return new("fail", StatementKind.Control, Ctx.Script) { Positionals = [Req("message", ValueType.String)], Summary = "Abort the run with a message" };

        const StatementKind T = StatementKind.TargetSetting;
        yield return new("launch", T, Ctx.Target)
        {
            Positionals = [Req("path", ValueType.String)], Options = [A("args", ValueType.String), A("cwd", ValueType.String)],
            Summary = "Start the application (isolated data via `env`)",
        };
        yield return new("attach", T, Ctx.Target) { Summary = "Use an already running instance (the window must match exactly one)" };
        yield return new("env", T, Ctx.Target) { Positionals = [Req("assignment", ValueType.Assignment)], Summary = "Environment variable for the launched process" };
        yield return new("window", T, Ctx.Target)
        {
            Options = [A("title", ValueType.MatchString), A("process", ValueType.String), A("class", ValueType.String)],
            Summary = "How to find the window: title (= exact, ~ regex), process, class",
        };
        yield return new("place", T, Ctx.Target)
        {
            Options = [A("on", ValueType.Monitor), A("at", ValueType.Point), A("size", ValueType.Size)],
            Summary = "Move/resize the window before recording",
        };
        yield return new("ready", T, Ctx.Target)
        {
            SubVerb = "when", Positionals = [Req("condition", ValueType.Condition)], Options = [Dur("timeout")],
            Summary = "Wait for a condition after launch (default timeout 20 s)",
        };
        yield return new("close", T, Ctx.Target)
        {
            Positionals = [Req("state", ValueType.Word, words: ["on", "off"]), W("when", "finish")],
            Summary = "Close what was launched when the run ends (default: on)",
        };
        yield return new("role", T, Ctx.Target)
        {
            CustomBind = BindRole, CustomSyntax = "<name> = <selector with {name}>", Summary = "Teach the resolver what a role shorthand means for this app",
        };
        yield return new("part", T, Ctx.Target)
        {
            CustomBind = BindPart, CustomSyntax = "<part> of <role> = <selector>", Summary = "Make `role:\"x\".part` resolve to a child element",
        };
    }

    // ---- custom binders -----------------------------------------------------------------------------------------

    static bool ExpectAssign(TermCursor c, StatementSyntax s, BindContext ctx, string usage)
    {
        if (c.Current is OpTerm { Op: "=" })
        {
            c.Take();
            if (!c.AtEnd) return true;
        }
        ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, $"`{s.Verb}` is written `{s.Verb} {usage}`");
        return false;
    }

    static BoundValues? BindLet(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        if (c.Current is not WordTerm name)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`let` is written `let name = value`");
            return null;
        }
        c.Take();
        if (!ExpectAssign(c, s, ctx, "name = value")) return null;
        var values = new BoundValues();
        values.Set("name", name.Name);
        values.Set("value", c.Take());
        return values;
    }

    static BoundValues? BindMarker(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        if (c.Current is not MarkerTerm marker)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`marker` is written `marker @name = <target>`");
            return null;
        }
        c.Take();
        if (!ExpectAssign(c, s, ctx, "@name = <target>")) return null;
        if (!ValueBinder.TryTarget(c, ctx, out var target))
        {
            ctx.Diagnostics.Error(DiagnosticCodes.WrongType, c.Current!.Span, "A marker needs a target: a point like `(120, 225)`, a selector or another marker");
            c.Position = c.Terms.Count;
            return null;
        }
        var values = new BoundValues();
        values.Set("name", marker.Name);
        values.Set("target", target!);
        return values;
    }

    static BoundValues? BindRole(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        if (c.Current is not WordTerm name)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`role` is written `role tab = ui[…, name={name}]`");
            return null;
        }
        c.Take();
        if (!ExpectAssign(c, s, ctx, "<name> = <selector>")) return null;
        var term = c.Take();
        if (!ValueBinder.TrySelector(term, ctx, out var selector))
        {
            ctx.Diagnostics.Error(DiagnosticCodes.WrongType, term.Span, "A role needs a selector, like `ui[class=\"SidebarItem\", name={name}]`");
            return null;
        }
        var values = new BoundValues();
        values.Set("name", name.Name);
        values.Set("selector", selector!);
        return values;
    }

    static BoundValues? BindPart(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        if (c.Current is not WordTerm part || !c.IsWord("of", 1) || c.Peek(2) is not WordTerm role)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`part` is written `part header of pane = ui[…]`");
            return null;
        }
        c.Take();
        c.Take();
        c.Take();
        if (!ExpectAssign(c, s, ctx, "<part> of <role> = <selector>")) return null;
        var term = c.Take();
        if (!ValueBinder.TrySelector(term, ctx, out var selector))
        {
            ctx.Diagnostics.Error(DiagnosticCodes.WrongType, term.Span, "A part needs a selector, like `ui[class=\"PaneHeader\"]`");
            return null;
        }
        var values = new BoundValues();
        values.Set("part", part.Name);
        values.Set("role", role.Name);
        values.Set("selector", selector!);
        return values;
    }

    static BoundValues? BindDefine(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        var values = new BoundValues();
        switch (c.Current)
        {
            case CallTerm call when call.Args.All(a => a is WordTerm):
                c.Take();
                values.Set("name", call.Name);
                values.Set("params", call.Args.Cast<WordTerm>().Select(w => w.Name).ToList());
                return values;
            case WordTerm w:
                c.Take();
                values.Set("name", w.Name);
                values.Set("params", new List<string>());
                return values;
            default:
                ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`define` is written `define name(param, …) { … }`");
                return null;
        }
    }

    static BoundValues? BindUse(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        var values = new BoundValues();
        switch (c.Current)
        {
            case CallTerm call:
                c.Take();
                values.Set("name", call.Name);
                values.Set("args", call.Args);
                return values;
            case WordTerm w:
                c.Take();
                values.Set("name", w.Name);
                values.Set("args", Array.Empty<Term>());
                return values;
            default:
                ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`use` is written `use name(args…)` or `use preset \"name\"`");
                return null;
        }
    }

    internal static IReadOnlyList<ArgSpec> SetOptions { get; } =
    [
        Dur("target-timeout"),
        A("keycast", ValueType.Bool),
        A("sample-rate", ValueType.Integer),
        Req("on-interference", ValueType.Word, words: ["pause", "abort"]),
        A("seed", ValueType.Integer),
        A("auto-cursor", ValueType.Bool),
    ];

    static BoundValues? BindSet(StatementSyntax s, TermCursor c, BindContext ctx)
    {
        string? option = null;
        ArgSpec? spec = null;
        switch (c.Current)
        {
            case AnchorTerm { Target: WordTerm { Name: "theme" }, Args: null } theme:
                option = "theme." + theme.Name;
                spec = new ArgSpec(option, ValueType.Color);
                break;
            case WordTerm w:
                option = w.Name;
                spec = SetOptions.FirstOrDefault(o => o.Name == w.Name);
                if (spec is null)
                {
                    ctx.Diagnostics.Error(DiagnosticCodes.UnknownOption, w.Span,
                        $"Unknown option `{w.Name}` for `set`{Suggest.DidYouMean(w.Name, SetOptions.Select(o => o.Name))}");
                    c.Position = c.Terms.Count;
                    return null;
                }
                break;
        }
        if (option is null || spec is null)
        {
            ctx.Diagnostics.Error(DiagnosticCodes.MissingArgument, s.Span, "`set` is written `set <option> <value>`");
            return null;
        }
        c.Take();
        var values = new BoundValues();
        values.Set("option", option);
        if (StatementBinder.BindValue(spec, c, ctx, "set", s.Span) is { } value) values.Set("value", value);
        return values;
    }
}

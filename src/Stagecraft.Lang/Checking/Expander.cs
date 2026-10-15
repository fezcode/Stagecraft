using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Checking;

/// <summary>A statement after expansion: variables substituted, <c>use</c> replaced by the define's body.</summary>
internal sealed record ExpandedStatement(StatementSyntax Syntax, IReadOnlyList<ExpandedStatement> Children, SourceSpan? ExpandedFrom, string Path);

/// <summary>Diagnostics for several files (imports, sidecar markers), one bag per path.</summary>
internal sealed class DiagnosticSink
{
    readonly Dictionary<string, DiagnosticBag> bags = new(StringComparer.OrdinalIgnoreCase);

    public DiagnosticBag For(string path)
    {
        if (!bags.TryGetValue(path, out var bag)) bags[path] = bag = new DiagnosticBag(path);
        return bag;
    }

    public void AddRange(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var d in diagnostics) For(d.Path).Add(d);
    }

    public IReadOnlyList<Diagnostic> All() => [.. bags.Values.SelectMany(b => b.Sorted())];
}

/// <summary>
/// Imports, <c>let</c>, <c>define</c>/<c>use</c> and interpolation, on the syntax tree (spec 01 §3.2, §13).
/// Hygiene: a define body sees its parameters and file-level lets only.
/// </summary>
internal sealed class Expander(IFileSystem fs, DiagnosticSink sink)
{
    /// <summary>Values the runner fills in at run time.</summary>
    public static readonly IReadOnlySet<string> RuntimeNames = new HashSet<string>(["take", "run-id", "script-dir"], StringComparer.Ordinal);

    sealed record DefineInfo(string Name, IReadOnlyList<string> Params, BlockSyntax Body, string Path, SourceSpan Span);

    sealed class Scope(Scope? parent)
    {
        public Scope? Parent { get; } = parent;
        public Dictionary<string, Term> Lets { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, DefineInfo> Defines { get; } = new(StringComparer.Ordinal);

        public Term? Let(string name) => Lets.TryGetValue(name, out var t) ? t : Parent?.Let(name);

        public DefineInfo? Define(string name) => Defines.TryGetValue(name, out var d) ? d : Parent?.Define(name);

        public IEnumerable<string> AllDefines() => Defines.Keys.Concat(Parent?.AllDefines() ?? []);
    }

    /// <summary>Caps on <c>use</c> expansion so a script cannot hang or overflow the checker.</summary>
    public const int MaxExpandedStatements = 100_000, MaxUseDepth = 64;

    readonly Scope global = new(null);
    readonly Stack<string> active = new();
    readonly HashSet<string> loaded = new(StringComparer.OrdinalIgnoreCase);
    int expanded;
    bool capReported;

    /// <summary>Marker statements from imports and the sidecar, to be bound at file level.</summary>
    public List<ExpandedStatement> ImportedMarkers { get; } = [];

    public List<ExpandedStatement> SidecarMarkers { get; } = [];

    public List<ExpandedStatement> Expand(ScriptSyntax script)
    {
        ArgumentNullException.ThrowIfNull(script);
        LoadImports(script, [Normalize(script.Path)]);
        LoadSidecar(script.Path);
        return Walk(script.Statements, global, script.Path, expandedFrom: null, topLevel: true);
    }

    static string Normalize(string path) => Path.GetFullPath(path);

    void LoadImports(ScriptSyntax script, List<string> chain)
    {
        foreach (var s in script.Statements.Where(s => s.Verb == "import"))
        {
            if (s.Terms is not [StringTerm { Value.IsConstant: true } file]) continue; // the binder reports the shape
            var dir = Path.GetDirectoryName(Normalize(script.Path)) ?? ".";
            var target = Normalize(Path.Combine(dir, file.Value.ConstantText));
            var bag = sink.For(script.Path);
            if (chain.Contains(target, StringComparer.OrdinalIgnoreCase))
            {
                var names = chain.Append(target).Select(Path.GetFileName);
                bag.Error(DiagnosticCodes.ImportProblem, s.Span, $"Import cycle: {string.Join(" → ", names)}");
                continue;
            }
            if (!loaded.Add(target)) continue; // diamond or repeated import: load each file once
            if (!fs.FileExists(target))
            {
                bag.Error(DiagnosticCodes.ImportProblem, s.Span, $"Import not found: `{file.Value.ConstantText}` (looked for {target})");
                continue;
            }
            var parsed = StageParser.Parse(fs.ReadAllText(target), target);
            sink.AddRange(parsed.Diagnostics);
            LoadImports(parsed.Script, [.. chain, target]);
            CollectDefines(parsed.Script.Statements, global, target);
            foreach (var st in parsed.Script.Statements)
            {
                if (st.Verb == "let") ApplyLet(st, global, target);
                else if (st.Verb == "marker") ImportedMarkers.Add(new ExpandedStatement(Rewrite(st, global, target), [], null, target));
            }
        }
    }

    void LoadSidecar(string scriptPath)
    {
        var sidecar = Normalize(scriptPath) + ".markers.stage";
        if (!fs.FileExists(sidecar)) return;
        var parsed = StageParser.Parse(fs.ReadAllText(sidecar), sidecar);
        sink.AddRange(parsed.Diagnostics);
        foreach (var st in parsed.Script.Statements.Where(st => st.Verb == "marker"))
        {
            SidecarMarkers.Add(new ExpandedStatement(st, [], null, sidecar));
        }
    }

    void CollectDefines(IEnumerable<StatementSyntax> statements, Scope scope, string path)
    {
        foreach (var s in statements.Where(s => s.Verb == "define" && s.Block is not null))
        {
            var (name, parameters) = s.Terms switch
            {
                [CallTerm call] when call.Args.All(a => a is WordTerm) => (call.Name, call.Args.Cast<WordTerm>().Select(w => w.Name).ToList()),
                [WordTerm w] => (w.Name, new List<string>()),
                _ => (null, null),
            };
            if (name is null) continue; // the binder reports the shape
            if (scope.Defines.ContainsKey(name))
            {
                sink.For(path).Error(DiagnosticCodes.DuplicateDefinition, s.Span, $"`{name}` is already defined");
                continue;
            }
            scope.Defines[name] = new DefineInfo(name, parameters!, s.Block!, path, s.Span);
        }
    }

    bool ApplyLet(StatementSyntax s, Scope scope, string path)
    {
        if (s.Terms is not [WordTerm name, OpTerm { Op: "=" }, var value]) return false;
        scope.Lets[name.Name] = RewriteTerm(value, scope, path, inRole: false);
        return true;
    }

    List<ExpandedStatement> Walk(IReadOnlyList<StatementSyntax> statements, Scope scope, string path, SourceSpan? expandedFrom, bool topLevel)
    {
        CollectDefines(statements, scope, path);
        var output = new List<ExpandedStatement>();
        foreach (var s in statements)
        {
            switch (s.Verb)
            {
                case "define" when s.Block is not null:
                    continue;
                case "let" when ApplyLet(s, scope, path):
                    continue;
                case "import" when topLevel:
                    continue;
                case "use" when s.Terms is [CallTerm or WordTerm] && s.Terms[0] is not WordTerm { Name: "preset" }:
                    if (ExpandUse(s, scope, path) is { } expanded) output.Add(expanded);
                    continue;
            }
            expanded++;
            var rewritten = Rewrite(s, scope, path);
            var children = s.Block is null ? [] : Walk(s.Block.Statements, new Scope(scope), path, expandedFrom, topLevel: false);
            output.Add(new ExpandedStatement(rewritten, children, expandedFrom, path));
        }
        return output;
    }

    ExpandedStatement? ExpandUse(StatementSyntax s, Scope scope, string path)
    {
        var bag = sink.For(path);
        var (name, args) = s.Terms[0] switch
        {
            CallTerm call => (call.Name, call.Args),
            WordTerm w => (w.Name, (IReadOnlyList<Term>)[]),
            _ => throw new InvalidOperationException(),
        };
        var define = scope.Define(name);
        if (define is null)
        {
            bag.Error(DiagnosticCodes.UnknownDefine, s.Span, $"Unknown define `{name}`{Suggest.DidYouMean(name, scope.AllDefines())}");
            return null;
        }
        if (define.Params.Count != args.Count)
        {
            bag.Error(DiagnosticCodes.WrongArgumentCount, s.Span,
                $"`{name}` takes {define.Params.Count} argument{(define.Params.Count == 1 ? "" : "s")}, got {args.Count}");
            return null;
        }
        if (expanded > MaxExpandedStatements || active.Count >= MaxUseDepth)
        {
            if (!capReported)
            {
                bag.Error(DiagnosticCodes.RecursiveDefine, s.Span,
                    $"`use` expansion produced too many statements (more than {MaxExpandedStatements:N0}, or defines nested more than {MaxUseDepth} deep)");
                capReported = true;
            }
            return null;
        }
        if (active.Contains(name))
        {
            var cycle = string.Join(" → ", active.Reverse().SkipWhile(a => a != name).Append(name).Select(a => $"`{a}`"));
            bag.Error(DiagnosticCodes.RecursiveDefine, s.Span, $"Recursive define: {cycle}");
            return null;
        }

        var bodyScope = new Scope(global);
        for (var i = 0; i < args.Count; i++) bodyScope.Lets[define.Params[i]] = RewriteTerm(args[i], scope, path, inRole: false);
        active.Push(name);
        try
        {
            var children = Walk(define.Body.Statements, bodyScope, define.Path, s.Span, topLevel: false);
            var sequence = new StatementSyntax("sequence", s.VerbSpan, [], new BlockSyntax([], [], true, s.Span), s.Pin, s.IsAsync, s.Span)
            {
                LeadingTrivia = s.LeadingTrivia,
            };
            return new ExpandedStatement(sequence, children, s.Span, path);
        }
        finally
        {
            active.Pop();
        }
    }

    StatementSyntax Rewrite(StatementSyntax s, Scope scope, string path)
    {
        var inRole = s.Verb == "role";
        return s with { Terms = [.. s.Terms.Select(t => RewriteTerm(t, scope, path, inRole))] };
    }

    Term RewriteTerm(Term term, Scope scope, string path, bool inRole)
    {
        Term R(Term t) => RewriteTerm(t, scope, path, inRole);
        switch (term)
        {
            case VarTerm v:
                if (scope.Let(v.Name) is { } value) return value with { Span = v.Span, Glued = v.Glued, BreakBefore = v.BreakBefore };
                if (!(inRole && v.Name == "name"))
                {
                    sink.For(path).Error(DiagnosticCodes.UnknownVariable, v.Span, $"Unknown variable `{{{v.Name}}}`");
                }
                return v;
            case StringTerm s:
                var literal = Interpolate(s, scope, path, inRole);
                return literal.Equals(s.Value) ? s : s with { Value = literal, RawText = literal.ToSource() };
            case PointTerm p:
                return p with { X = R(p.X), Y = R(p.Y) };
            case CallTerm c:
                return c with { Args = [.. c.Args.Select(R)] };
            case ListTerm l:
                return l with { Items = [.. l.Items.Select(R)] };
            case SelectorTerm sel:
                return sel with { Value = R(sel.Value) };
            case AttrSelectorTerm a:
                return a with { Attrs = [.. a.Attrs.Select(x => x with { Value = R(x.Value) })] };
            case ChainTerm ch:
                return ch with { Left = R(ch.Left), Right = R(ch.Right) };
            case AnchorTerm an:
                return an with { Target = R(an.Target), Args = an.Args is null ? null : [.. an.Args.Select(R)] };
            case OffsetTerm o:
                return o with { Target = R(o.Target), Delta = (PointTerm)R(o.Delta) };
            default:
                return term;
        }
    }

    StringLiteral Interpolate(StringTerm s, Scope scope, string path, bool inRole)
    {
        if (s.Value.IsConstant) return s.Value;
        foreach (var part in s.Value.Interpolations)
        {
            if (scope.Let(part.Name) is null && !RuntimeNames.Contains(part.Name) && !(inRole && part.Name == "name"))
            {
                sink.For(path).Error(DiagnosticCodes.UnknownVariable, part.Span, $"Unknown variable `{{{part.Name}}}`");
            }
        }
        return s.Value.Substitute(name => scope.Let(name) switch
        {
            null => null,
            StringTerm str => str.Value,
            var other => StringLiteral.Constant(TermPrinter.Print(other)),
        });
    }
}

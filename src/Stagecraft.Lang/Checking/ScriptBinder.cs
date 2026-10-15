using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Registry;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;

namespace Stagecraft.Lang.Checking;

/// <summary>Binds expanded statements in their contexts and collects header, targets, capture, markers and scenes.</summary>
internal sealed class ScriptBinder(StatementRegistry registry, DiagnosticSink sink)
{
    readonly Dictionary<string, BindContext> contexts = new(StringComparer.OrdinalIgnoreCase);
    double fps = 60;
    IReadOnlySet<string> roleNames = NameSets.Roles.Names;

    BindContext Ctx(string path)
    {
        if (!contexts.TryGetValue(path, out var c)) contexts[path] = c = new BindContext(sink.For(path), fps) { RoleNames = roleNames };
        return c;
    }

    public BoundScript Bind(string path, IReadOnlyList<ExpandedStatement> top, IReadOnlyList<ExpandedStatement> importedMarkers,
                            IReadOnlyList<ExpandedStatement> sidecarMarkers)
    {
        fps = FindFps(top) ?? 60;
        roleNames = new HashSet<string>(NameSets.Roles.Names.Concat(DeclaredRoles(top)), StringComparer.Ordinal);

        var header = new HeaderInfo { Fps = fps };
        var targets = new List<TargetDecl>();
        CaptureDecl? capture = null;
        var settings = new Dictionary<string, object>(StringComparer.Ordinal);
        var scenes = new List<BoundStatement>();
        var implicitChildren = new List<BoundStatement>();
        var implicitFirst = false;
        var markers = new Dictionary<string, MarkerDecl>(StringComparer.Ordinal);

        foreach (var m in sidecarMarkers.Concat(importedMarkers)) AddMarker(markers, BindOne(m, Registry.Ctx.File), conflictIsWarning: false, overwrite: true);

        var scriptMarkers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in top)
        {
            var b = BindOne(e, Registry.Ctx.File);
            if (b is null) continue;
            var v = b.Values;
            switch (b.Verb)
            {
                case "title": header = header with { Title = v.GetOrDefault<StringLiteral>("text")?.Display }; break;
                case "output": header = header with { Output = v.GetOrDefault<StringLiteral>("path") }; break;
                case "canvas":
                    if (v.Has("size"))
                    {
                        var (w, h) = v.Get<(int, int)>("size");
                        header = header with { CanvasWidth = w, CanvasHeight = h };
                    }
                    break;
                case "speed":
                    if (!v.Has("factor")) break;
                    var speed = v.Get<double>("factor");
                    if (speed <= 0) Ctx(e.Path).Diagnostics.Error(DiagnosticCodes.OutOfRange, b.Span, "`speed` must be greater than 0");
                    else header = header with { Speed = speed };
                    break;
                case "theme": header = header with { Theme = v.GetOrDefault<StringLiteral>("name")?.Display }; break;
                case "use preset": header = header with { Preset = v.GetOrDefault<StringLiteral>("name")?.Display }; break;
                case "cursor": header = header with { DefaultCursor = b }; break;
                case "import": break;
                case "target": targets.Add(BuildTarget(b, e, targets)); break;
                case "capture window": capture = new CaptureDecl(CaptureKind.Window, v.GetOrDefault<StringLiteral>("target")?.Display, null, null, null, b.Span); break;
                case "capture monitor": capture = new CaptureDecl(CaptureKind.Monitor, null, v.GetOrDefault<MonitorRef>("monitor"), null, null, b.Span); break;
                case "capture region":
                    capture = new CaptureDecl(CaptureKind.Region, null, v.GetOrDefault<MonitorRef>("monitor"), v.GetOrDefault<WindowPointTarget>("origin"),
                                              v.Has("size") ? v.Get<(int, int)>("size") : null, b.Span);
                    break;
                case "marker":
                    if (v.Has("name") && scriptMarkers.Contains(v.Get<string>("name")))
                    {
                        Ctx(e.Path).Diagnostics.Error(DiagnosticCodes.DuplicateDefinition, b.Span, $"Marker `@{v.Get<string>("name")}` is already defined");
                        break;
                    }
                    if (v.Has("name")) scriptMarkers.Add(v.Get<string>("name"));
                    AddMarker(markers, b, conflictIsWarning: true, overwrite: true);
                    break;
                case "set":
                    if (v.Has("value") && v.Has("option")) settings[v.Get<string>("option")] = v.Get<object>("value");
                    break;
                case "scene":
                    BindChildren(b, e);
                    scenes.Add(b);
                    break;
                default:
                    BindChildren(b, e);
                    if (scenes.Count == 0) implicitFirst = true;
                    implicitChildren.Add(b);
                    break;
            }
        }

        if (implicitChildren.Count > 0)
        {
            var scene = ImplicitScene(path, implicitChildren);
            if (implicitFirst) scenes.Insert(0, scene);
            else scenes.Add(scene);
        }
        CollectNestedMarkers(scenes, markers);

        capture ??= targets.Count > 0 ? new CaptureDecl(CaptureKind.Window, targets[0].Name, null, null, null, targets[0].Span) : null;
        return new BoundScript
        {
            Path = path, Header = header, Targets = targets, Capture = capture, Markers = markers, Scenes = scenes, Settings = settings,
        };
    }

    BoundStatement? BindOne(ExpandedStatement e, Registry.Ctx ctx)
    {
        var b = StatementBinder.Bind(e.Syntax, ctx, Ctx(e.Path), registry);
        if (b is not null) b.ExpandedFrom = e.ExpandedFrom;
        return b;
    }

    void BindChildren(BoundStatement parent, ExpandedStatement e)
    {
        foreach (var child in e.Children)
        {
            if (BindOne(child, parent.Spec.BlockContext) is not { } b) continue;
            BindChildren(b, child);
            parent.Children.Add(b);
        }
    }

    void AddMarker(Dictionary<string, MarkerDecl> markers, BoundStatement? b, bool conflictIsWarning, bool overwrite)
    {
        if (b is null || b.Verb != "marker" || !b.Values.Has("target")) return;
        var name = b.Values.Get<string>("name");
        if (conflictIsWarning && markers.TryGetValue(name, out var existing) && existing.Path.EndsWith(".markers.stage", StringComparison.OrdinalIgnoreCase))
        {
            Ctx(b.Path).Diagnostics.Warning(DiagnosticCodes.MarkerConflict, b.Span,
                $"Marker `@{name}` is also defined in {System.IO.Path.GetFileName(existing.Path)}; the script's definition wins");
        }
        if (overwrite || !markers.ContainsKey(name)) markers[name] = new MarkerDecl(name, b.Values.Get<TargetExpr>("target"), b.Path, b.Span);
    }

    void CollectNestedMarkers(IEnumerable<BoundStatement> statements, Dictionary<string, MarkerDecl> markers)
    {
        foreach (var s in statements)
        {
            if (s.Verb == "marker") AddMarker(markers, s, conflictIsWarning: true, overwrite: true);
            CollectNestedMarkers(s.Children, markers);
        }
    }

    BoundStatement ImplicitScene(string path, List<BoundStatement> children)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        var span = children[0].Span;
        var syntax = new StatementSyntax("scene", span, [new StringTerm(StringLiteral.Constant(name), $"\"{name}\"", span)], null, null, false, span);
        var values = new BoundValues();
        values.Set("name", StringLiteral.Constant(name));
        var scene = new BoundStatement
        {
            Syntax = syntax, Spec = registry.Lookup("scene", null, Registry.Ctx.File, out _)!, Values = values, Path = path,
        };
        scene.Children.AddRange(children);
        return scene;
    }

    TargetDecl BuildTarget(BoundStatement b, ExpandedStatement e, List<TargetDecl> existing)
    {
        var name = b.Values.GetOrDefault<StringLiteral>("name")?.Display ?? "";
        if (existing.Any(t => t.Name == name))
        {
            Ctx(e.Path).Diagnostics.Error(DiagnosticCodes.DuplicateDefinition, b.Span, $"Target `{name}` is already defined");
        }
        BindChildren(b, e);
        var t = new TargetDecl(name, b.Span);
        var env = new List<Assignment>();
        var roles = new Dictionary<string, Selector>(StringComparer.Ordinal);
        var parts = new List<PartDecl>();
        foreach (var c in b.Children)
        {
            var v = c.Values;
            switch (c.Verb)
            {
                case "launch":
                    t = t with { Launch = v.GetOrDefault<StringLiteral>("path"), Args = v.GetOrDefault<StringLiteral>("args"), Cwd = v.GetOrDefault<StringLiteral>("cwd") };
                    break;
                case "attach": t = t with { Attach = true }; break;
                case "env" when v.Has("assignment"): env.Add(v.Get<Assignment>("assignment")); break;
                case "window":
                    t = t with { Window = new WindowMatch(v.GetOrDefault<MatchString>("title"), v.GetOrDefault<StringLiteral>("process")?.Display, v.GetOrDefault<StringLiteral>("class")?.Display) };
                    break;
                case "place":
                    t = t with { Place = new PlaceSpec(v.GetOrDefault<MonitorRef>("on"), v.GetOrDefault<WindowPointTarget>("at"), v.Has("size") ? v.Get<(int, int)>("size") : null) };
                    break;
                case "ready when":
                    t = t with { Ready = v.GetOrDefault<Condition>("condition"), ReadyTimeout = v.Has("timeout") ? v.Get<double>("timeout") : 20 };
                    break;
                case "close": t = t with { CloseOnFinish = v.GetOrDefault<string>("state") != "off" }; break;
                case "role" when v.Has("selector") && v.Has("name"): roles[v.Get<string>("name")] = v.Get<Selector>("selector"); break;
                case "part" when v.Has("selector"): parts.Add(new PartDecl(v.Get<string>("part"), v.Get<string>("role"), v.Get<Selector>("selector"))); break;
            }
        }
        if (t.Launch is not null && t.Attach)
        {
            Ctx(e.Path).Diagnostics.Error(DiagnosticCodes.UnexpectedArgument, b.Span, $"Target `{name}` cannot both `launch` and `attach`");
        }
        return t with { Env = env, Roles = roles, Parts = parts };
    }

    static double? FindFps(IEnumerable<ExpandedStatement> top)
    {
        foreach (var e in top.Where(e => e.Syntax.Verb == "canvas"))
        {
            var terms = e.Syntax.Terms;
            for (var i = 0; i + 1 < terms.Count; i++)
            {
                if (terms[i] is WordTerm { Name: "fps" } && terms[i + 1] is NumberTerm n && n.Value > 0) return n.Value;
            }
        }
        return null;
    }

    static IEnumerable<string> DeclaredRoles(IEnumerable<ExpandedStatement> top) =>
        top.Where(e => e.Syntax.Verb == "target")
           .SelectMany(e => e.Children)
           .Where(c => c.Syntax.Verb == "role" && c.Syntax.Terms.Count > 0 && c.Syntax.Terms[0] is WordTerm)
           .Select(c => ((WordTerm)c.Syntax.Terms[0]).Name);
}

using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Xunit;

public class ExpanderTests
{
    internal static CheckResult C(string text, Dictionary<string, string>? files = null)
    {
        var fs = new InMemoryFileSystem(files ?? []);
        return StageChecker.Check(StageParser.Parse(text, Path.GetFullPath("demo.stage")), fs);
    }

    internal static IEnumerable<BoundStatement> All(CheckResult r) => r.Script.Scenes.SelectMany(Flatten);

    static IEnumerable<BoundStatement> Flatten(BoundStatement s) => s.Children.SelectMany(Flatten).Prepend(s);

    static string Dump(CheckResult r) => string.Join("\n", r.Diagnostics.Select(d => d.Format()));

    [Fact]
    public void Lets_and_defines_expand_with_hoisting()
    {
        var r = C("""
            let pace = 0.8s
            let api = tab:"api"
            scene "a" {
              use merge(tab:"web", {api})
            }
            define merge(src, dst) {
              move to {src}
              drag to {dst}.middle {pace}
            }
            """);
        Assert.False(r.HasErrors, Dump(r));
        var drag = All(r).Single(s => s.Verb == "drag");
        Assert.Equal(0.8, drag.Values.Get<double>("duration"), 9);
        Assert.NotNull(drag.ExpandedFrom);
        var to = Assert.IsType<AnchoredTarget>(drag.Values.Get<TargetExpr>("to"));
        var sel = Assert.IsType<SimpleSelector>(Assert.IsType<SelectorTarget>(to.Inner).Selector);
        Assert.Equal("api", Assert.IsType<ExactName>(sel.Name).Text.ConstantText);
    }

    [Fact]
    public void String_interpolation_of_params_and_runtime_names()
    {
        var r = C("""
            define out(session, line) {
              run "clockt send {session} \"{line}\" {take}" wait
            }
            scene "a" { use out("api", "GET /health") }
            """);
        Assert.False(r.HasErrors, Dump(r));
        var run = All(r).Single(s => s.Verb == "run");
        Assert.Equal("clockt send api \"GET /health\" {take}", run.Values.Get<StringLiteral>("command").Display);
    }

    [Fact]
    public void Substituted_strings_print_their_new_text()
    {
        var r = C("define d(x) {\n  log \"a {x} \\\"q\\\" {take} {{lit}}\"\n}\nscene \"s\" { use d(\"b\\\\c\") }");
        Assert.False(r.HasErrors, Dump(r));
        var log = All(r).Single(s => s.Verb == "log");
        Assert.Equal("log \"a b\\\\c \\\"q\\\" {take} {{lit}}\"", log.ToString());
        Assert.Equal("a b\\c \"q\" {take} {lit}", log.Values.Get<StringLiteral>("message").Display);
    }

    [Fact]
    public void Unknown_variable()
    {
        Assert.Contains(C("scene \"a\" { move to {nope} }").Diagnostics, d => d.Code == DiagnosticCodes.UnknownVariable);
        Assert.Equal(DiagnosticCodes.UnknownVariable, C("scene \"a\" { log \"{nope}\" }").Diagnostics.Single().Code);
    }

    [Fact]
    public void Define_hygiene_hides_caller_lets()
    {
        var r = C("""
            define d() { log "{inner}" }
            scene "a" {
              let inner = "x"
              use d()
            }
            """);
        Assert.Equal(DiagnosticCodes.UnknownVariable, r.Diagnostics.Single().Code);
    }

    [Fact]
    public void Arity_unknown_and_recursion()
    {
        Assert.Equal(DiagnosticCodes.WrongArgumentCount, C("define d(a) { wait 1s }\nscene \"s\" { use d() }").Diagnostics.Single().Code);
        Assert.Equal(DiagnosticCodes.UnknownDefine, C("scene \"s\" { use nope() }").Diagnostics.Single().Code);
        var rec = C("define a() { use b() }\ndefine b() { use a() }\nscene \"s\" { use a() }");
        Assert.Equal(DiagnosticCodes.RecursiveDefine, rec.Diagnostics.Single().Code);
    }

    [Fact]
    public void Duplicate_define()
    {
        Assert.Equal(DiagnosticCodes.DuplicateDefinition, C("define d() { log \"a\" }\ndefine d() { log \"b\" }").Diagnostics.Single().Code);
    }

    [Fact]
    public void Imports_bring_defines_lets_markers_not_scenes_and_detect_cycles()
    {
        var common = Path.GetFullPath("common.stage");
        var r = C("import \"common.stage\"\nscene \"s\" { use hi()\n move to @m }", new()
        {
            [common] = "define hi() { log \"hi\" }\nmarker @m = (1, 2)\nscene \"ignored\" { wait 1s }",
        });
        Assert.False(r.HasErrors, Dump(r));
        Assert.Single(r.Script.Scenes);

        var a = Path.GetFullPath("a.stage"); var b = Path.GetFullPath("b.stage");
        var cyc = C("import \"a.stage\"", new() { [a] = "import \"b.stage\"", [b] = "import \"a.stage\"" });
        Assert.Contains(cyc.Diagnostics, d => d.Code == DiagnosticCodes.ImportProblem);
        Assert.Contains(C("import \"missing.stage\"").Diagnostics, d => d.Code == DiagnosticCodes.ImportProblem);
    }

    [Fact]
    public void Sidecar_markers_merge_with_script_winning()
    {
        var sidecar = Path.GetFullPath("demo.stage.markers.stage");
        var r = C("target \"t\" { attach }\nmarker @a = (1, 1)\nscene \"s\" { move to @a\n move to @b }", new()
        {
            [sidecar] = "marker @a = (9, 9)\nmarker @b = (2, 2)",
        });
        Assert.Equal(DiagnosticCodes.MarkerConflict, r.Diagnostics.Single().Code);
        Assert.Equal(new WindowPointTarget(new Coord(1, CoordUnit.Px), new Coord(1, CoordUnit.Px)), r.Script.Markers["a"].Target);
        Assert.True(r.Script.Markers.ContainsKey("b"));
    }

    [Fact]
    public void Lets_are_scoped_to_their_block()
    {
        var r = C("scene \"a\" {\n  let x = \"1\"\n}\nscene \"b\" { log \"{x}\" }");
        Assert.Equal(DiagnosticCodes.UnknownVariable, r.Diagnostics.Single().Code);
    }
}

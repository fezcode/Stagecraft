using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;
using Xunit;

namespace Stagecraft.Runner.Tests;

/// <summary>Resolution must ask the backend narrow questions, never snapshot the whole tree (spec 02 §5.2).</summary>
public class UiaQueryResolutionTests
{
    static (BoundScript Script, ResolveContext Context) Bind(string scriptText, double timeout = 0.3)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        var target = check.Script.Targets.FirstOrDefault();
        var ctx = new ResolveContext("s1", target?.Name, timeout, new PixelRect(0, 0, 800, 600), 96,
            new PixelPoint(0, 0), check.Script.Markers, _ => null, 0x1001, target);
        return (check.Script, ctx);
    }

    static TargetExpr First(BoundScript script) => script.Scenes[0].Children[0].Values.Get<TargetExpr>("to");

    static UiaElementNode App(params UiaElementNode[] children) =>
        new("app", "root", "Window", "Win", new PixelRect(0, 0, 800, 600), Children: children);

    [Fact]
    public async Task Pushes_exact_name_and_role_control_types_into_the_query_and_never_snapshots_the_tree()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, App(
            new UiaElementNode("Save", "save", "Button", "Btn", new PixelRect(10, 10, 80, 30)),
            new UiaElementNode("Open", "open", "Button", "Btn", new PixelRect(100, 10, 80, 30))));
        var clock = new FakeClock();
        clock.Start();
        var (script, ctx) = Bind("target \"app\" { attach }\nscene \"s\" {\n  move to button:\"Save\"\n}\n");

        var resolved = await new LiveTargetResolver(uia, clock).ResolveAsync(First(script), ctx);

        Assert.Equal("save", resolved.Element?.Id);
        Assert.Equal(0, uia.WindowRootCalls);
        var q = Assert.Single(uia.Queries);
        Assert.Equal("Save", q.Name);
        Assert.Equal(["Button"], q.ControlTypes);
    }

    [Fact]
    public async Task Resolves_elements_in_other_top_level_windows_of_the_process_such_as_context_menus()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, App(new UiaElementNode("Merge", "m", "Button", "Btn", new PixelRect(10, 10, 80, 30))));
        uia.AddPopupRoot(0x1001, new UiaElementNode("Context", null, "Menu", "Popup", new PixelRect(300, 300, 150, 80),
            Children: [new UiaElementNode("Merge Into", "mi", "MenuItem", "Item", new PixelRect(305, 305, 140, 24))]));
        var clock = new FakeClock();
        clock.Start();
        var (script, ctx) = Bind("target \"app\" { attach }\nscene \"s\" {\n  move to menu:\"Merge Into\"\n}\n");

        var resolved = await new LiveTargetResolver(uia, clock).ResolveAsync(First(script), ctx);

        Assert.Equal("mi", resolved.Element?.Id);
        Assert.Equal(new PixelPoint(375, 317), resolved.ScreenPoint);
    }

    [Fact]
    public async Task Computes_suggestions_once_at_the_final_failure_not_on_every_retry()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, App(new UiaElementNode("Merge Into", "mi", "MenuItem", "Item", new PixelRect(5, 5, 100, 20))));
        var clock = new FakeClock();
        clock.Start();
        var (script, ctx) = Bind("target \"app\" { attach }\nscene \"s\" {\n  move to ui:\"Merge in\"\n}\n", timeout: 0.5);

        var ex = await Assert.ThrowsAsync<RunnerException>(() => new LiveTargetResolver(uia, clock).ResolveAsync(First(script), ctx));

        Assert.Equal("STG2101", ex.Code);
        Assert.Contains("\"Merge Into\" (MenuItem)", ex.Message);
        Assert.True(uia.Queries.Count > 5, "it retried every 50 ms");
        Assert.Single(uia.Queries, q => q == UiaQuery.Any);
    }

    [Fact]
    public async Task Regex_names_query_broadly_and_filter_client_side()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, App(
            new UiaElementNode("Merge Into", "mi", "Button", "Btn", new PixelRect(5, 5, 100, 20)),
            new UiaElementNode("Split", "sp", "Button", "Btn", new PixelRect(5, 50, 100, 20))));
        var clock = new FakeClock();
        clock.Start();
        var (script, ctx) = Bind("target \"app\" { attach }\nscene \"s\" {\n  move to button:~\"^Merge\"\n}\n");

        var resolved = await new LiveTargetResolver(uia, clock).ResolveAsync(First(script), ctx);

        Assert.Equal("mi", resolved.Element?.Id);
        var q = Assert.Single(uia.Queries);
        Assert.Null(q.Name);
        Assert.Equal(["Button"], q.ControlTypes);
    }

    [Fact]
    public async Task Attribute_selectors_push_id_class_and_type_into_the_query()
    {
        var uia = new InMemoryUiaBackend();
        uia.SetWindowRoot(0x1001, App(new UiaElementNode("x", "closeBtn", "Button", "TitleBtn", new PixelRect(5, 5, 20, 20))));
        var clock = new FakeClock();
        clock.Start();
        var (script, ctx) = Bind("target \"app\" { attach }\nscene \"s\" {\n  move to ui[type=Button, id=\"closeBtn\", class=\"TitleBtn\"]\n}\n");

        var resolved = await new LiveTargetResolver(uia, clock).ResolveAsync(First(script), ctx);

        Assert.Equal("closeBtn", resolved.Element?.Id);
        var q = Assert.Single(uia.Queries);
        Assert.Equal("closeBtn", q.AutomationId);
        Assert.Equal("TitleBtn", q.ClassName);
        Assert.Equal(["Button"], q.ControlTypes);
    }
}

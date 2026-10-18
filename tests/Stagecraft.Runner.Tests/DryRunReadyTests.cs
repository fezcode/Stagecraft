using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Xunit;

namespace Stagecraft.Runner.Tests;

public class DryRunReadyTests
{
    static Plan PlanOf(string script)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));
        return Planner.Build(check);
    }

    const string Script = "target \"app\" {\n attach\n ready when ui:\"Go\" visible timeout 1s\n}\nscene \"s\" {\n  click (5, 5)\n}\n";

    [Fact]
    public async Task Dry_run_waits_for_ready_when_before_resolving()
    {
        var clock = new FakeClock();
        var probe = new FakeConditionProbe();
        var calls = 0;
        probe.Predicate = (_, _) => ++calls >= 4;

        var result = await new DryRunInspector(clock, new FakeTargetResolver(), new FakeWindowController(), probe).RunAsync(PlanOf(Script), highlight: false);

        Assert.True(result.Success, result.FailureMessage);
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task Dry_run_fails_with_STG2103_when_the_target_never_gets_ready()
    {
        var clock = new FakeClock();
        var probe = new FakeConditionProbe { Predicate = (_, _) => false };

        var result = await new DryRunInspector(clock, new FakeTargetResolver(), new FakeWindowController(), probe).RunAsync(PlanOf(Script), highlight: false);

        Assert.False(result.Success);
        Assert.Equal("STG2103", result.FailureCode);
        Assert.Equal(1, result.FailureSpan?.Start.Line);
    }

    [Fact]
    public async Task Dry_run_resolver_errors_carry_the_statement_span()
    {
        var resolver = new FakeTargetResolver();
        resolver.RegisterDynamic("(5, 5)", () => throw new RunnerException("STG2101", "gone"));

        var result = await new DryRunInspector(new FakeClock(), resolver, new FakeWindowController(), new FakeConditionProbe()).RunAsync(PlanOf(Script), highlight: false);

        Assert.Equal(6, result.FailureSpan?.Start.Line);
    }
}

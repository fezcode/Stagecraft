using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Tests.Support;

/// <summary>
/// Produces a genuine event log by running a <c>.stage</c> script through the real runner
/// (<see cref="Scheduler"/>, <see cref="DirectiveLogger"/>, executors) on a <see cref="FakeClock"/> with fake services.
/// Tests use this instead of hand-written directive names, so the renderer is checked against what the runner writes.
/// </summary>
public static class RealTake
{
    /// <summary>Capture bounds of every generated take: a 960×600 window at screen (100, 100).</summary>
    public static readonly PixelRect CaptureBounds = new(100, 100, 960, 600);

    public static IReadOnlyList<TakeEvent> Run(string script, Action<FakeTargetResolver, FakeClock>? setup = null, PixelRect? capture = null)
    {
        var bounds = capture ?? CaptureBounds;
        ArgumentNullException.ThrowIfNull(script);
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = script });
        var check = StageChecker.Check(StageParser.Parse(script, "demo.stage"), fs);
        if (check.HasErrors)
        {
            throw new InvalidOperationException("Script has errors: " + string.Join("; ", check.Diagnostics.Select(d => d.ToString())));
        }

        var plan = Planner.Build(check);
        var clock = new FakeClock();
        clock.Start();
        var resolver = new FakeTargetResolver();
        setup?.Invoke(resolver, clock);
        var windows = new FakeWindowController { DefaultBounds = bounds };
        var ctx = new RunnerExecutionContext(check.Script, clock, new FakeInputDriver(clock), resolver,
            windows, new FakeConditionProbe(), new FakeShellRunner(), captureBounds: bounds);

        new Scheduler(ctx).RunPlanAsync(plan, CancellationToken.None).GetAwaiter().GetResult();
        return [.. ctx.Events.OrderBy(e => e.T)];
    }

    /// <summary>Registers a selector key (as the fake resolver prints it) at a capture-space rect.</summary>
    public static void At(this FakeTargetResolver resolver, string key, int x, int y, int w, int h, string type = "Custom")
    {
        ArgumentNullException.ThrowIfNull(resolver);
        resolver.Register(key,
            new PixelPoint(CaptureBounds.X + x + w / 2, CaptureBounds.Y + y + h / 2),
            new PixelRect(CaptureBounds.X + x, CaptureBounds.Y + y, w, h),
            new ElementMetadata(key, null, type, null));
    }
}

using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Syntax;
using Stagecraft.Lang.Text;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Fakes;
using Stagecraft.Runner.Motion;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;
using Xunit;

namespace Stagecraft.Runner.Tests;

/// <summary>Executor regressions from the phase 1 recovery audit (keyboard focus, window state, minor verbs).</summary>
public class ExecutorAuditTests
{
    sealed record Harness(
        RunnerExecutionContext Ctx,
        FakeClock Clock,
        FakeInputDriver Input,
        FakeTargetResolver Resolver,
        FakeWindowController Window);

    static async Task<Harness> CreateAsync(string scriptText)
    {
        var fs = new InMemoryFileSystem(new Dictionary<string, string> { ["demo.stage"] = scriptText });
        var check = StageChecker.Check(StageParser.Parse(scriptText, "demo.stage"), fs);
        Assert.False(check.HasErrors, string.Join("\n", check.Diagnostics));

        var clock = new FakeClock();
        clock.Start();
        var input = new FakeInputDriver(clock);
        var resolver = new FakeTargetResolver();
        var window = new FakeWindowController { DefaultBounds = new PixelRect(100, 50, 1600, 960) };
        foreach (var target in check.Script.Targets)
        {
            await window.LaunchOrAttachAsync(target, _ => null);
        }
        var ctx = new RunnerExecutionContext(check.Script, clock, input, resolver, window, new FakeConditionProbe(), new FakeShellRunner(),
            captureBounds: new PixelRect(100, 50, 1600, 960));
        return new Harness(ctx, clock, input, resolver, window);
    }

    static BoundStatement First(Harness h) => h.Ctx.Script.Scenes[0].Children[0];

    [Fact]
    public async Task Keys_focus_the_target_window_first_when_it_is_not_foreground()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  keys ctrl+s\n}\n");
        h.Window.ForegroundCheck = _ => false;

        await KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.Contains("focus:app", h.Window.Operations);
        Assert.NotEmpty(h.Input.Events);
    }

    [Fact]
    public async Task Keys_fail_with_STG2203_and_inject_nothing_when_Windows_refuses_focus()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  type \"hello\"\n}\n");
        h.Window.ForegroundCheck = _ => false;
        h.Window.RefuseFocus = true;

        var ex = await Assert.ThrowsAsync<RunnerException>(() => KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None));

        Assert.Equal("STG2203", ex.Code);
        Assert.Empty(h.Input.Events);
    }

    [Fact]
    public async Task A_click_on_a_covered_target_is_not_sent_and_fails_with_STG2208()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  click (10, 10)\n}\n");
        h.Window.Hit = _ => new PointerHit(true, null, "ChatGPT");

        var ex = await Assert.ThrowsAsync<RunnerException>(() => PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None));

        Assert.Equal("STG2208", ex.Code);
        Assert.Contains("ChatGPT", ex.Message, StringComparison.Ordinal);
        Assert.Contains("focus:app", h.Window.Operations); // it tried to bring the target forward first
        Assert.DoesNotContain(h.Input.Events, e => e.Kind == InjectedInputKind.MouseDown);
    }

    [Fact]
    public async Task A_covered_target_is_brought_to_the_front_and_then_clicked()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  click (10, 10)\n}\n");
        h.Window.Hit = _ => h.Window.Operations.Contains("focus:app") ? new PointerHit(true, "app", null) : new PointerHit(true, null, "ChatGPT");

        await PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.Contains("focus:app", h.Window.Operations);
        Assert.Single(h.Input.Events, e => e.Kind == InjectedInputKind.MouseDown);
    }

    [Fact]
    public async Task A_drag_never_presses_on_another_program()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  drag from (10, 10) to (200, 10)\n}\n");
        h.Window.Hit = _ => new PointerHit(true, null, "Explorer");
        h.Window.RefuseFocus = true;

        var ex = await Assert.ThrowsAsync<RunnerException>(() => PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None));

        Assert.Equal("STG2208", ex.Code);
        Assert.DoesNotContain(h.Input.Events, e => e.Kind == InjectedInputKind.MouseDown);
    }

    [Fact]
    public async Task Keys_do_not_refocus_a_window_that_is_already_foreground()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  keys enter\n}\n");

        await KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.DoesNotContain("focus:app", h.Window.Operations);
    }

    [Fact]
    public async Task Maximize_updates_capture_bounds_and_logs_window_moved()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  maximize \"app\"\n}\n");
        h.Window.MaximizedBounds = new PixelRect(0, 0, 2560, 1400);

        await WindowExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.Equal(new PixelRect(0, 0, 2560, 1400), h.Ctx.CaptureBounds);
        var moved = Assert.Single(h.Ctx.Events.OfType<WindowMovedEvent>());
        Assert.Equal([0, 0, 2560, 1400], moved.Rect);
    }

    [Fact]
    public async Task Pointer_coordinates_after_maximize_are_relative_to_the_new_window()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  maximize window\n  click (10, 10)\n}\n");
        h.Window.MaximizedBounds = new PixelRect(0, 0, 2560, 1400);
        var scene = h.Ctx.Script.Scenes[0].Children;

        await WindowExecutor.ExecuteAsync(scene[0], "s1", h.Ctx, CancellationToken.None);
        await PointerExecutor.ExecuteAsync(scene[1], "s2", h.Ctx, CancellationToken.None);

        var down = Assert.Single(h.Input.Events, e => e.Kind == InjectedInputKind.MouseDown);
        Assert.Equal(new PixelPoint(10, 10), down.Point);
        var logged = Assert.Single(h.Ctx.Events.OfType<PointerDownEvent>());
        Assert.Equal((10, 10), (logged.X, logged.Y));
    }

    [Fact]
    public async Task Focus_window_means_the_capture_target()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  focus window\n}\n");

        await WindowExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.Contains("focus:app", h.Window.Operations);
    }

    [Fact]
    public async Task Type_has_a_default_jitter_so_keystrokes_are_not_metronomic()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  type \"abcdefghij\"\n}\n");

        await KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        var downs = h.Input.Events.Where(e => e.Kind == InjectedInputKind.CharDown).Select(e => e.Time).ToList();
        var gaps = downs.Zip(downs.Skip(1), (a, b) => Math.Round(b - a, 6)).ToList();
        Assert.True(gaps.Distinct().Count() > 1, "gaps should vary with the default 15 ms jitter");
        Assert.All(gaps, g => Assert.InRange(g, 0.025 - 1e-6, 0.055 + 1e-6));
    }

    [Theory]
    [InlineData("keys ctrl+s show", "show")]
    [InlineData("keys ctrl+s hide", "hide")]
    [InlineData("type \"ab\" show", "show")]
    [InlineData("type \"ab\" hide", "hide")]
    public async Task Keycast_show_and_hide_are_logged_on_the_key_events(string statement, string expected)
    {
        var h = await CreateAsync($"target \"app\" {{ attach }}\nscene \"s\" {{\n  {statement}\n}}\n");

        await KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.All(h.Ctx.Events.OfType<KeyDownEvent>(), k => Assert.Equal(expected, k.Keycast));
        Assert.All(h.Ctx.Events.OfType<KeyUpEvent>(), k => Assert.Equal(expected, k.Keycast));
        Assert.All(h.Ctx.Events.OfType<TextTypedEvent>(), k => Assert.Equal(expected, k.Keycast));
    }

    [Fact]
    public async Task Keys_without_show_or_hide_leave_keycast_unset()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  keys ctrl+s\n}\n");

        await KeyboardExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        Assert.All(h.Ctx.Events.OfType<KeyDownEvent>(), k => Assert.Null(k.Keycast));
    }

    [Theory]
    [InlineData("right-click (5, 5) hold 300ms", MouseButton.Right)]
    [InlineData("middle-click (5, 5) hold 300ms", MouseButton.Middle)]
    [InlineData("click (5, 5) button right hold 300ms", MouseButton.Right)]
    public async Task Hold_keeps_the_button_down_on_every_click_verb(string statement, MouseButton button)
    {
        var h = await CreateAsync($"target \"app\" {{ attach }}\nscene \"s\" {{\n  {statement}\n}}\n");

        await PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        var down = Assert.Single(h.Input.Events, e => e.Kind == InjectedInputKind.MouseDown);
        var up = Assert.Single(h.Input.Events, e => e.Kind == InjectedInputKind.MouseUp);
        Assert.Equal(button, down.Button);
        Assert.Equal(0.3, up.Time - down.Time, 3);
    }

    [Fact]
    public async Task Double_click_hold_applies_to_both_clicks()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  double-click (5, 5) hold 50ms\n}\n");

        await PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        var downs = h.Input.Events.Where(e => e.Kind == InjectedInputKind.MouseDown).ToList();
        var ups = h.Input.Events.Where(e => e.Kind == InjectedInputKind.MouseUp).ToList();
        Assert.Equal(2, downs.Count);
        Assert.All(downs.Zip(ups), p => Assert.Equal(0.05, p.Second.Time - p.First.Time, 3));
    }

    [Fact]
    public async Task Scroll_spreads_its_notches_over_the_duration()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  scroll down 3 0.3s\n}\n");

        await PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        var wheels = h.Input.Events.Where(e => e.Kind == InjectedInputKind.Wheel).ToList();
        Assert.Equal(3, wheels.Count);
        Assert.All(wheels, w => Assert.Equal(-120, w.WheelDy));
        Assert.Equal(0.1, wheels[1].Time - wheels[0].Time, 3);
        Assert.Equal(0.1, wheels[2].Time - wheels[1].Time, 3);
        Assert.Equal(3, h.Ctx.Events.OfType<PointerWheelEvent>().Count());
        Assert.Equal(0.3, h.Clock.Now, 3);
    }

    [Fact]
    public async Task Scroll_in_pixels_sends_wheel_steps_that_add_up()
    {
        var h = await CreateAsync("target \"app\" { attach }\nscene \"s\" {\n  scroll up 300px 0.2s\n}\n");

        await PointerExecutor.ExecuteAsync(First(h), "s1", h.Ctx, CancellationToken.None);

        var wheels = h.Input.Events.Where(e => e.Kind == InjectedInputKind.Wheel).ToList();
        Assert.Equal(300, wheels.Sum(w => w.WheelDy));
        Assert.All(wheels, w => Assert.InRange(w.WheelDy, 1, 120));
    }

    [Fact]
    public void Spring_easing_is_a_real_spring_not_ease_in_out()
    {
        var spring = Easings.Evaluate("spring(170, 26)", 0.25);
        var easeInOut = Easings.Evaluate("ease-in-out", 0.25);

        Assert.NotEqual(easeInOut, spring, 3);
        Assert.Equal(1.0, Easings.Evaluate("spring(170, 26)", 1.0), 9);
        Assert.Equal(0.0, Easings.Evaluate("spring(170, 26)", 0.0), 9);
        // An under-damped spring overshoots its target before settling.
        var samples = Enumerable.Range(1, 99).Select(i => Easings.Evaluate("spring(300, 8)", i / 100.0)).ToList();
        Assert.Contains(samples, v => v > 1.0);
    }
}

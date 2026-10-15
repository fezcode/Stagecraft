namespace Stagecraft.Lang.Registry;

static partial class Catalog
{
    static IEnumerable<VerbSpec> Live()
    {
        const StatementKind L = StatementKind.Live;
        var ease = A("ease", ValueType.Easing);
        var path = A("path", ValueType.Word, names: NameSets.Paths);
        var button = A("button", ValueType.Word, names: NameSets.Buttons);

        yield return new("move", L, Ctx.Script)
        {
            Positionals = [Dur()], Options = [Req("to", ValueType.Target), ease, path], UsesPointer = true,
            Estimate = Estimates.Move, Summary = "Glide the pointer to a target (auto duration 0.35–0.9 s by distance)",
        };
        yield return new("click", L, Ctx.Script)
        {
            Positionals = [A("target", ValueType.Target), Dur()], Options = [button, Dur("hold")], UsesPointer = true,
            Estimate = Estimates.Click, Summary = "Click (moving to the target first when given)",
        };
        foreach (var (verb, what) in new[] { ("double-click", "Double-click"), ("right-click", "Right-click"), ("middle-click", "Middle-click") })
        {
            yield return new(verb, L, Ctx.Script)
            {
                Positionals = [A("target", ValueType.Target), Dur()], Options = [Dur("hold")], UsesPointer = true,
                Estimate = Estimates.Click, Summary = $"{what} (moving to the target first when given)",
            };
        }
        yield return new("press", L, Ctx.Script)
        {
            Positionals = [A("target", ValueType.Target)], Options = [button], UsesPointer = true,
            Estimate = Estimates.PressRelease, Summary = "Press a mouse button and keep it down",
        };
        yield return new("release", L, Ctx.Script)
        {
            Options = [button], UsesPointer = true, Estimate = Estimates.PressRelease, Summary = "Release a pressed mouse button",
        };
        yield return new("drag", L, Ctx.Script)
        {
            Positionals = [Dur()],
            Options = [A("from", ValueType.Target), Req("to", ValueType.Target), ease, path, Dur("hold"), Dur("pause-before"), Dur("pause-after")],
            UsesPointer = true, Estimate = Estimates.Drag,
            Summary = "Press, pause, move along a path, pause (drop hints show), release",
        };
        yield return new("hover", L, Ctx.Script)
        {
            Positionals = [Req("target", ValueType.Target), Dur()], UsesPointer = true,
            Estimate = Estimates.Hover, Summary = "Move to a target and dwell (default 600 ms)",
        };
        yield return new("scroll", L, Ctx.Script)
        {
            Positionals = [A("target", ValueType.Target), Req("direction", ValueType.Word, words: ["up", "down", "left", "right"]), Req("amount", ValueType.Dimension), Dur()],
            UsesPointer = true, Estimate = Estimates.Scroll, Summary = "Scroll by notches (3) or pixels (120px)",
        };
        yield return new("keys", L, Ctx.Script)
        {
            Positionals = [A("chords", ValueType.Chord, req: true, repeat: true)],
            Options = [Dur("gap"), Flag("show"), Flag("hide")], Chords = true,
            Estimate = Estimates.Keys, Summary = "Press key chords in order (ctrl+shift+p escape)",
        };
        yield return new("type", L, Ctx.Script)
        {
            Positionals = [Req("text", ValueType.String), A("rate", ValueType.Rate)],
            Options = [Flag("secret"), Dur("jitter"), Flag("show"), Flag("hide")],
            Estimate = Estimates.Type, Summary = "Type text (default 40ms/char); `secret` is never shown or logged",
        };
        yield return new("hold-key", L, Ctx.Script)
        {
            Positionals = [Req("chord", ValueType.Chord)], Options = [Req("for", ValueType.Duration)], Chords = true,
            Estimate = Estimates.HoldKey, Summary = "Hold modifiers while other things happen (inside together)",
        };
        foreach (var (verb, what) in new[] { ("focus", "Bring a window to the front"), ("maximize", "Maximize a window"), ("restore", "Restore a window"), ("minimize", "Minimize a window") })
        {
            yield return new(verb, L, Ctx.Script)
            {
                Positionals = [Req("window", ValueType.WindowRef)], Estimate = Estimates.WindowOp, Summary = what,
            };
        }
        yield return new("place", L, Ctx.Script)
        {
            Positionals = [Req("window", ValueType.WindowRef)],
            Options = [A("on", ValueType.Monitor), A("at", ValueType.Point), A("size", ValueType.Size)],
            Estimate = Estimates.WindowOp, Summary = "Move/resize a window",
        };
        yield return new("launch", L, Ctx.Script)
        {
            Positionals = [Req("path", ValueType.String)],
            Options = [A("args", ValueType.String), A("cwd", ValueType.String), A("env", ValueType.Assignment, repeat: true), A("as", ValueType.String)],
            Estimate = Estimates.Launch, Summary = "Start another application mid-script (`as` names it)",
        };
        yield return new("close", L, Ctx.Script)
        {
            Positionals = [Req("window", ValueType.WindowRef)], Options = [Flag("force")],
            Estimate = Estimates.WindowOp, Summary = "Close a window this run launched",
        };
        yield return new("run", L, Ctx.Script)
        {
            Positionals = [Req("command", ValueType.String)],
            Options = [A("shell", ValueType.Word, words: ["pwsh", "powershell", "cmd"]), Flag("wait"), Flag("no-wait"), Dur("timeout")],
            Estimate = Estimates.Run, Summary = "Run a setup/teardown command; output goes to run.log",
        };
        yield return new("wait", L, Ctx.Script)
        {
            Positionals = [Req("duration", ValueType.Duration)], Estimate = Estimates.Wait, Summary = "Idle time",
        };
        yield return new("wait", L, Ctx.Script)
        {
            SubVerb = "until", Positionals = [Req("condition", ValueType.Condition)], Options = [Dur("timeout"), Dur("poll")],
            Estimate = Estimates.WaitUntil, Summary = "Wait for a UI condition (default timeout 10 s, poll 50 ms)",
        };
    }

    static IEnumerable<VerbSpec> Render() => [];

    static IEnumerable<VerbSpec> Slides() => [];
}

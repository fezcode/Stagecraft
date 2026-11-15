namespace Stagecraft.Lang.Registry;

static partial class Catalog
{
    /// <summary>Render directives: validated and logged by the runner, executed by the renderer (spec 01 §8).</summary>
    static IEnumerable<VerbSpec> Render()
    {
        const StatementKind R = StatementKind.Render;
        var ease = A("ease", ValueType.Easing);

        yield return new("cursor", R, Ctx.Script)
        {
            Positionals = [Req("style", ValueType.Word, names: NameSets.CursorStyles), A("file", ValueType.String)],
            Options =
            [
                A("size", ValueType.Number), A("color", ValueType.Color), A("tilt", ValueType.Bool, words: ["full"]),
                A("trail", ValueType.Bool), A("ripple", ValueType.Bool), A("hide-when-idle", ValueType.Duration, words: ["off"]),
                A("hotspot", ValueType.Point), A("stretch", ValueType.Bool), A("smooth", ValueType.Number), A("scale-with-zoom", ValueType.Bool),
            ],
            Blocks = false, Summary = "Cursor style (tilt on = rotates toward its direction of travel)",
        };
        yield return new("cursor", R, Ctx.Script) { SubVerb = "hide", Positionals = [Dur()], Options = [Flag("fade")], Blocks = false, Summary = "Hide the cursor (optionally fading)" };
        yield return new("cursor", R, Ctx.Script) { SubVerb = "show", Positionals = [Dur()], Options = [Flag("fade")], Blocks = false, Summary = "Show the cursor again" };

        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "to", DefaultSubVerb = true,
            Positionals = [Req("rect", ValueType.Rect), A("scale", ValueType.Scale, words: ["fit"]), Dur()],
            Options = [ease, Flag("hold")], Estimate = Estimates.DurationOr(0.8),
            Summary = "Dramatic zoom onto a target or rect (`zoom <rect>` means `zoom to`)",
        };
        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "out", Positionals = [Dur()], Options = [ease], Estimate = Estimates.DurationOr(0.6), Summary = "Zoom back to the whole frame",
        };
        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "by", Positionals = [Req("scale", ValueType.Scale), Dur()], Options = [Req("around", ValueType.Target), ease],
            Estimate = Estimates.DurationOr(0.8), Summary = "Zoom by a factor around a point",
        };
        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "punch", Positionals = [Req("rect", ValueType.Rect), A("scale", ValueType.Scale), Dur()],
            Options = [Dur("hold"), ease], Estimate = Estimates.DurationOr(0.3),
            Summary = "Snap zoom onto a target with a small overshoot, hold (default 1 s), then zoom back out",
        };
        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "drift", Positionals = [A("scale", ValueType.Scale), Dur()], Options = [A("around", ValueType.Target), ease],
            Blocks = false, Summary = "Slow Ken Burns push (default 1.12x over 6 s) that runs while the script continues",
        };
        yield return new("zoom", R, Ctx.Script)
        {
            SubVerb = "pulse", Positionals = [A("scale", ValueType.Scale), Dur()], Options = [A("at", ValueType.Target)],
            Blocks = false, Summary = "Quick zoom bump that returns by itself (default 1.08x, 0.45 s, at the cursor)",
        };
        yield return new("follow", R, Ctx.Script)
        {
            SubVerb = "cursor", Positionals = [A("scale", ValueType.Scale)], Options = [A("deadzone", ValueType.Percent), Dur("lag")],
            Blocks = false, Summary = "Camera tracks the cursor while zoomed",
        };
        yield return new("follow", R, Ctx.Script) { SubVerb = "off", Blocks = false, Summary = "Stop following the cursor" };
        yield return new("pan", R, Ctx.Script)
        {
            Positionals = [Dur()], Options = [Req("to", ValueType.Target), ease], Estimate = Estimates.DurationOr(0.8), Summary = "Move the camera to a target",
        };
        yield return new("shake", R, Ctx.Script)
        {
            Positionals = [A("amount", ValueType.Dimension), Dur()], Estimate = Estimates.DurationOr(0.3), Summary = "Camera shake for emphasis",
        };

        yield return new("caption", R, Ctx.Script)
        {
            Positionals = [Req("text", ValueType.String), Dur()],
            Options =
            [
                A("at", ValueType.Target, words: ["top", "bottom"]), A("style", ValueType.Word, names: NameSets.CaptionStyles),
                A("animate", ValueType.Word, words: ["typewriter", "words", "fade"]),
            ],
            Estimate = Estimates.DurationOr(2.5), Summary = "On-screen caption (default 2.5 s, lower-third)",
        };
        yield return new("callout", R, Ctx.Script)
        {
            Positionals = [Req("text", ValueType.String), Dur()],
            Options = [Req("pointing", ValueType.Target), A("side", ValueType.Word, names: NameSets.CalloutSides)],
            Estimate = Estimates.DurationOr(2.5), Summary = "Label with an arrow pointing at a target",
        };
        yield return new("keycast", R, Ctx.Script)
        {
            Positionals = [Req("enabled", ValueType.Bool)],
            Options =
            [
                A("style", ValueType.Word, names: NameSets.KeycastStyles), A("position", ValueType.Word, names: NameSets.KeycastPositions),
                A("show-mouse", ValueType.Bool), A("key-labels", ValueType.Word, words: ["symbols", "words"]),
            ],
            Blocks = false, Summary = "Show pressed keys (and mouse buttons with show-mouse on)",
        };
        yield return new("title-card", R, Ctx.Script)
        {
            Positionals = [Req("text", ValueType.String), Dur()], Options = [A("subtitle", ValueType.String)],
            Estimate = Estimates.DurationOr(2.5), Summary = "Quick in-video title (lighter than a slide)",
        };

        yield return new("highlight", R, Ctx.Script)
        {
            Positionals = [Req("rect", ValueType.Rect), Dur()],
            Options = [A("style", ValueType.Word, names: NameSets.HighlightStyles), A("color", ValueType.Color)],
            Estimate = Estimates.DurationOr(1.0), Summary = "Animated ring, glow, box or underline around a target",
        };
        yield return new("spotlight", R, Ctx.Script)
        {
            Positionals = [Req("rect", ValueType.Rect), Dur()], Options = [A("dim", ValueType.Percent)],
            Estimate = Estimates.DurationOr(1.5), Summary = "Darken everything except the target",
        };
        yield return new("blur", R, Ctx.Script)
        {
            Positionals = [Req("rect", ValueType.Rect), A("lifespan", ValueType.LifeSpan)],
            Options = [A("until", ValueType.Time), A("radius", ValueType.Number)],
            Blocks = false, Summary = "Blur a tracked region for a duration, until a time, or the scene",
        };
        yield return new("redact", R, Ctx.Script)
        {
            Positionals = [Req("rect", ValueType.Rect), A("lifespan", ValueType.LifeSpan)],
            Options = [A("style", ValueType.Word, names: NameSets.RedactStyles), Flag("sensitive")],
            Blocks = false, Summary = "Privacy: blur, pixelate or bar a tracked region in the render",
        };
        yield return new("magnify", R, Ctx.Script)
        {
            Positionals = [Req("target", ValueType.Target), A("scale", ValueType.Scale), Dur()], Options = [A("radius", ValueType.Number)],
            Estimate = Estimates.DurationOr(1.5), Summary = "Loupe magnifying around a target",
        };
        yield return new("annotate", R, Ctx.Script)
        {
            SubVerb = "arrow", Positionals = [Dur()],
            Options = [Req("from", ValueType.Target), Req("to", ValueType.Target), A("style", ValueType.Word, names: NameSets.AnnotateStyles)],
            Estimate = Estimates.DurationOr(1.0), Summary = "Draw an arrow between two targets",
        };
        foreach (var shape in new[] { "box", "circle" })
        {
            yield return new("annotate", R, Ctx.Script)
            {
                SubVerb = shape, Positionals = [Req("rect", ValueType.Rect), Dur()],
                Options = [A("style", ValueType.Word, names: NameSets.AnnotateStyles)],
                Estimate = Estimates.DurationOr(1.0), Summary = $"Draw a {shape} around a target",
            };
        }
        yield return new("confetti", R, Ctx.Script)
        {
            Positionals = [Dur()], Options = [A("at", ValueType.Target)], Estimate = Estimates.DurationOr(1.5), Summary = "Particle burst for \"done!\" moments",
        };

        yield return new("transition", R, Ctx.Script)
        {
            Positionals = [Req("transition", ValueType.Transition)], Blocks = false, Summary = "Transition into the current scene (usually a scene option)",
        };
        yield return new("effect", R, Ctx.Script)
        {
            Positionals = [Req("name", ValueType.Word, names: NameSets.Effects)], AllowRest = true, Blocks = false,
            Summary = "Global effect with parameters (vignette, frame rounded 14 …)",
        };
        yield return new("chapter", R, Ctx.Script) { Positionals = [Req("name", ValueType.String)], Blocks = false, Summary = "Explicit chapter mark" };
        yield return new("beat", R, Ctx.Script) { Positionals = [Req("name", ValueType.String)], Blocks = false, Summary = "Named instant (timeline label, poster frame)" };
        yield return new("cut", R, Ctx.Script) { Positionals = [Dur()], Blocks = false, Summary = "Remove the next stretch of footage from the render" };
        yield return new("speed-ramp", R, Ctx.Script)
        {
            Positionals = [Req("factor", ValueType.Scale), Dur()], Blocks = false, Summary = "Render-time speed change (fast-forward a build)",
        };
        yield return new("deck", R, Ctx.Script) { Positionals = [Req("path", ValueType.String)], Blocks = false, Summary = "Import slides defined in another file" };
        yield return new("slide", R, Ctx.Script)
        {
            Positionals = [Req("layout", ValueType.Word, names: NameSets.Layouts), A("title", ValueType.String), Dur()],
            Options =
            [
                Flag("over"), A("transition", ValueType.Transition),
                A("position", ValueType.Word, words: ["top", "bottom", "left", "right", "center"]),
                A("height", ValueType.Percent), A("width", ValueType.Percent),
            ],
            Block = BlockRule.Optional, BlockContext = Ctx.Slide, Estimate = Estimates.DurationOr(3),
            Summary = "Hero slide (live recording pauses; `over` overlays it on live footage instead)",
        };
    }
}

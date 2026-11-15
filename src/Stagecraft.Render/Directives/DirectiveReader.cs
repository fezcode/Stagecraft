using System.Globalization;
using Stagecraft.Render.Geometry;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;
using N = Stagecraft.Render.Directives.DirectiveNames;

namespace Stagecraft.Render.Directives;

/// <summary>
/// The single place that maps what <c>DirectiveLogger</c> writes (name = verb full name, args keyed by catalog
/// argument names) into typed directives. Every other renderer component reads <see cref="TakeDirectives"/>,
/// never raw JSON, so a contract change has exactly one place to update.
/// </summary>
public static class DirectiveReader
{
    // Argument keys, each checked against the catalog when this class initialises.
    static readonly string CursorStyle = N.Arg(N.Cursor, "style"), CursorFile = N.Arg(N.Cursor, "file"),
        CursorSize = N.Arg(N.Cursor, "size"), CursorColor = N.Arg(N.Cursor, "color"), CursorTilt = N.Arg(N.Cursor, "tilt"),
        CursorTrail = N.Arg(N.Cursor, "trail"), CursorRipple = N.Arg(N.Cursor, "ripple"),
        CursorIdle = N.Arg(N.Cursor, "hide-when-idle"), CursorHotspot = N.Arg(N.Cursor, "hotspot"),
        CursorStretch = N.Arg(N.Cursor, "stretch"), CursorSmooth = N.Arg(N.Cursor, "smooth"),
        CursorScaleWithZoom = N.Arg(N.Cursor, "scale-with-zoom"), CursorFade = N.Arg(N.CursorHide, "fade"),
        ZoomScale = N.Arg(N.ZoomTo, "scale"), ZoomEase = N.Arg(N.ZoomTo, "ease"), ZoomHold = N.Arg(N.ZoomTo, "hold"),
        ZoomByScale = N.Arg(N.ZoomBy, "scale"), ZoomByAround = N.Arg(N.ZoomBy, "around"), PanTo = N.Arg(N.Pan, "to"),
        PunchScale = N.Arg(N.ZoomPunch, "scale"), PunchHold = N.Arg(N.ZoomPunch, "hold"), PunchEase = N.Arg(N.ZoomPunch, "ease"),
        DriftScale = N.Arg(N.ZoomDrift, "scale"), DriftAround = N.Arg(N.ZoomDrift, "around"), DriftEase = N.Arg(N.ZoomDrift, "ease"),
        PulseScale = N.Arg(N.ZoomPulse, "scale"), PulseAt = N.Arg(N.ZoomPulse, "at"),
        FollowScale = N.Arg(N.FollowCursor, "scale"), FollowDeadzone = N.Arg(N.FollowCursor, "deadzone"),
        FollowLag = N.Arg(N.FollowCursor, "lag"), ShakeAmount = N.Arg(N.Shake, "amount"),
        CaptionText = N.Arg(N.Caption, "text"), CaptionAt = N.Arg(N.Caption, "at"), CaptionStyle = N.Arg(N.Caption, "style"),
        CaptionAnimate = N.Arg(N.Caption, "animate"), CalloutText = N.Arg(N.Callout, "text"),
        CalloutPointing = N.Arg(N.Callout, "pointing"), CalloutSide = N.Arg(N.Callout, "side"),
        KeycastEnabled = N.Arg(N.Keycast, "enabled"), KeycastStyle = N.Arg(N.Keycast, "style"),
        KeycastPosition = N.Arg(N.Keycast, "position"), KeycastMouse = N.Arg(N.Keycast, "show-mouse"),
        KeycastLabels = N.Arg(N.Keycast, "key-labels"), TitleText = N.Arg(N.TitleCard, "text"),
        TitleSubtitle = N.Arg(N.TitleCard, "subtitle"), HighlightStyle = N.Arg(N.Highlight, "style"),
        HighlightColor = N.Arg(N.Highlight, "color"), SpotlightDim = N.Arg(N.Spotlight, "dim"),
        BlurRadius = N.Arg(N.Blur, "radius"), BlurUntil = N.Arg(N.Blur, "until"), RedactStyle = N.Arg(N.Redact, "style"),
        RedactSensitive = N.Arg(N.Redact, "sensitive"), MagnifyTarget = N.Arg(N.Magnify, "target"),
        MagnifyScale = N.Arg(N.Magnify, "scale"), MagnifyRadius = N.Arg(N.Magnify, "radius"),
        ArrowFrom = N.Arg(N.AnnotateArrow, "from"), ArrowTo = N.Arg(N.AnnotateArrow, "to"),
        AnnotateStyle = N.Arg(N.AnnotateArrow, "style"), ConfettiAt = N.Arg(N.Confetti, "at"),
        TransitionValueKey = N.Arg(N.Transition, "transition"), EffectName = N.Arg(N.Effect, "name"),
        ChapterName = N.Arg(N.Chapter, "name"), BeatName = N.Arg(N.Beat, "name"), SpeedFactor = N.Arg(N.SpeedRamp, "factor"),
        SlideOver = N.Arg(N.Slide, "over"), SlideTransition = N.Arg(N.Slide, "transition"), Duration = N.Arg(N.Cut, "duration");

    public static TakeDirectives Read(IReadOnlyList<TakeEvent> events) => Read(new TakeIndex(events));

    public static TakeDirectives Read(TakeIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var result = new TakeDirectives();
        var tracks = index.TrackUpdates.GroupBy(u => u.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var d in index.Directives)
        {
            try
            {
                ReadOne(d, index, tracks, result);
            }
            catch (FormatException ex)
            {
                result.Warnings.Add($"{d.Src ?? d.Step}: `{d.Name}` {ex.Message}");
            }
        }
        return result;
    }

    static void ReadOne(DirectiveEvent d, TakeIndex index, Dictionary<string, List<TrackRectEvent>> tracks, TakeDirectives r)
    {
        var a = new ArgReader(d);
        var t = d.T;
        double Dur(double fallback) => d.Duration ?? a.Number(Duration) ?? fallback;
        var name = d.Name;

        if (name == N.Cursor)
        {
            var idle = a.BoolOrWord(CursorIdle);
            r.Cursors.Add(new CursorDirective(t, a.String(CursorStyle) ?? "arrow-modern")
            {
                File = a.String(CursorFile),
                Size = a.Number(CursorSize),
                Color = a.String(CursorColor),
                Tilt = a.BoolOrWord(CursorTilt) switch { "on" => TiltMode.On, "off" => TiltMode.Off, "full" => TiltMode.Full, _ => null },
                Trail = a.Bool(CursorTrail),
                Ripple = a.Bool(CursorRipple),
                HideWhenIdle = idle is null ? null : idle == "off" ? 0 : a.Number(CursorIdle),
                Hotspot = a.Point(CursorHotspot),
                Stretch = a.Bool(CursorStretch),
                Smooth = a.Number(CursorSmooth),
                ScaleWithZoom = a.Bool(CursorScaleWithZoom),
            });
        }
        else if (name == N.CursorHide || name == N.CursorShow)
        {
            var fade = Dur(0);
            if (fade <= 0 && a.Flag(CursorFade)) fade = 0.3;
            r.CursorVisibility.Add(new CursorVisibilityDirective(t, name == N.CursorShow, fade));
        }
        else if (name == N.ZoomTo)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.ZoomTo, Dur(0.8))
            {
                Rect = Box.FromArray(d.Rect),
                Point = d.Point is { Count: >= 2 } p ? new(p[0], p[1]) : null,
                Scale = a.Number(ZoomScale),
                Fit = a.String(ZoomScale) == "fit",
                Ease = a.String(ZoomEase),
                Hold = a.Flag(ZoomHold),
            });
        }
        else if (name == N.ZoomOut)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.ZoomOut, Dur(0.6)) { Ease = a.String(ZoomEase) });
        }
        else if (name == N.ZoomBy)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.ZoomBy, Dur(0.8))
            {
                Scale = a.Number(ZoomByScale) ?? throw new FormatException("needs a scale"),
                Point = a.Point(ZoomByAround) ?? Box.FromArray(d.Rect)?.Center,
                Ease = a.String(ZoomEase),
            });
        }
        else if (name == N.ZoomPunch)
        {
            // A punch is a fast zoom-to with a back-out overshoot, then a scheduled zoom-out after the hold. Expanding
            // it here keeps the simulator's model (and auto-zoom's explicit-span rules) unchanged.
            var punchIn = Dur(0.3);
            var hold = Math.Max(0, a.Number(PunchHold) ?? 1.0);
            r.Camera.Add(new CameraDirective(t, CameraKind.ZoomTo, punchIn)
            {
                Rect = Box.FromArray(d.Rect),
                Point = d.Point is { Count: >= 2 } p ? new(p[0], p[1]) : null,
                Scale = a.Number(PunchScale) ?? 1.8,
                Ease = a.String(PunchEase) ?? "back-out",
            });
            r.Camera.Add(new CameraDirective(t + punchIn + hold, CameraKind.ZoomOut, 0.45) { Ease = a.String(PunchEase) });
        }
        else if (name == N.ZoomDrift)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.ZoomBy, Dur(6))
            {
                Scale = a.Number(DriftScale) ?? 1.12,
                Point = a.Point(DriftAround),
                Ease = a.String(DriftEase) ?? "smoothstep",
            });
        }
        else if (name == N.ZoomPulse)
        {
            var scale = Math.Clamp(a.Number(PulseScale) ?? 1.08, 1, 3);
            r.Pulses.Add(new PulseDirective(t, Math.Max(0.1, Dur(0.45)), scale, a.Point(PulseAt)));
        }
        else if (name == N.Pan)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.Pan, Dur(0.8))
            {
                Point = a.Point(PanTo) ?? Box.FromArray(d.Rect)?.Center ?? throw new FormatException("needs `to <target>`"),
                Ease = a.String(ZoomEase),
            });
        }
        else if (name == N.FollowCursor)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.FollowCursor, 0)
            {
                Scale = a.Number(FollowScale),
                DeadzonePercent = a.Number(FollowDeadzone),
                LagSeconds = a.Number(FollowLag),
            });
        }
        else if (name == N.FollowOff)
        {
            r.Camera.Add(new CameraDirective(t, CameraKind.FollowOff, 0));
        }
        else if (name == N.Shake)
        {
            r.Shakes.Add(new ShakeDirective(t, Dur(0.3), a.Dimension(ShakeAmount) ?? 6));
        }
        else if (name == N.Caption)
        {
            var at = a.String(CaptionAt);
            var point = a.Point(CaptionAt);
            r.Captions.Add(new CaptionDirective(t, Dur(2.5), a.String(CaptionText) ?? "")
            {
                Anchor = at == "top" ? CaptionAnchor.Top : point is not null ? CaptionAnchor.Target : CaptionAnchor.Bottom,
                TargetPoint = point,
                TargetRect = point is not null ? Box.FromArray(d.Rect) : null,
                Style = a.String(CaptionStyle) ?? (point is not null ? "bubble" : "lower-third"),
                Animate = a.String(CaptionAnimate),
            });
        }
        else if (name == N.Callout)
        {
            var target = a.Point(CalloutPointing) ?? (d.Point is { Count: >= 2 } p ? new(p[0], p[1]) : throw new FormatException("needs `pointing <target>`"));
            r.Callouts.Add(new CalloutDirective(t, Dur(2.5), a.String(CalloutText) ?? "", target)
            {
                TargetRect = Box.FromArray(d.Rect),
                Side = a.String(CalloutSide) ?? "auto",
            });
        }
        else if (name == N.Keycast)
        {
            r.Keycasts.Add(new KeycastDirective(t, a.Bool(KeycastEnabled) ?? true)
            {
                Style = a.String(KeycastStyle),
                Position = a.String(KeycastPosition),
                ShowMouse = a.Bool(KeycastMouse),
                KeyLabels = a.String(KeycastLabels),
            });
        }
        else if (name == N.TitleCard)
        {
            r.TitleCards.Add(new TitleCardDirective(t, Dur(2.5), a.String(TitleText) ?? "", a.String(TitleSubtitle)));
        }
        else if (name == N.Highlight || name == N.Spotlight || name == N.Blur || name == N.Redact)
        {
            ReadRegion(d, a, index, tracks, r);
        }
        else if (name == N.Magnify)
        {
            var target = a.Point(MagnifyTarget) ?? (d.Point is { Count: >= 2 } p ? new(p[0], p[1]) : throw new FormatException("needs a target"));
            r.Magnifiers.Add(new MagnifyDirective(t, Dur(1.5), target, a.Number(MagnifyScale) ?? 2, a.Number(MagnifyRadius) ?? 120));
        }
        else if (name == N.AnnotateArrow)
        {
            r.Annotations.Add(new AnnotateDirective(t, Dur(1.0), AnnotateKind.Arrow, a.String(AnnotateStyle) ?? "hand-drawn")
            {
                From = a.Point(ArrowFrom),
                To = a.Point(ArrowTo) ?? throw new FormatException("needs `to <target>`"),
            });
        }
        else if (name == N.AnnotateBox || name == N.AnnotateCircle)
        {
            r.Annotations.Add(new AnnotateDirective(t, Dur(1.0), name == N.AnnotateBox ? AnnotateKind.Box : AnnotateKind.Circle,
                a.String(AnnotateStyle) ?? "hand-drawn")
            {
                Rect = Box.FromArray(d.Rect) ?? throw new FormatException("needs a target rect"),
            });
        }
        else if (name == N.Confetti)
        {
            r.Confetti.Add(new ConfettiDirective(t, Dur(1.5), a.Point(ConfettiAt)));
        }
        else if (name == N.Transition)
        {
            r.Transitions.Add(new TransitionDirective(t, a.Transition(TransitionValueKey) ?? throw new FormatException("needs a transition name")));
        }
        else if (name == N.Effect)
        {
            ReadEffect(d, a, index, r);
        }
        else if (name == N.Chapter)
        {
            r.Chapters.Add(new MarkDirective(t, a.String(ChapterName) ?? "Chapter"));
        }
        else if (name == N.Beat)
        {
            r.Beats.Add(new MarkDirective(t, a.String(BeatName) ?? ""));
        }
        else if (name == N.Cut)
        {
            var length = Dur(0);
            if (length <= 0) throw new FormatException("has no duration; nothing is cut (write `cut 2s`)");
            r.Cuts.Add(new CutDirective(t, length));
        }
        else if (name == N.SpeedRamp)
        {
            var factor = a.Number(SpeedFactor) ?? throw new FormatException("needs a factor");
            if (factor <= 0.01) throw new FormatException("factor must be greater than 0");
            var length = Dur(0);
            if (length <= 0) length = (index.SceneAt(t)?.End ?? index.Duration) - t;
            r.SpeedRamps.Add(new SpeedRampDirective(t, Math.Max(0, length), factor));
        }
        else if (name == N.Slide)
        {
            r.Slides.Add(new SlideDirective(t, Math.Max(0.1, Dur(3)), a.Flag(SlideOver), a.Transition(SlideTransition), d));
        }
        else if (name == N.Deck)
        {
            r.Warnings.Add($"{d.Src ?? d.Step}: `deck` imports are expanded by the slides engine; nothing to render here");
        }
        else
        {
            r.Warnings.Add($"{d.Src ?? d.Step}: unknown directive `{name}` ignored");
        }
    }

    static void ReadRegion(DirectiveEvent d, ArgReader a, TakeIndex index, Dictionary<string, List<TrackRectEvent>> tracks, TakeDirectives r)
    {
        var rect = Box.FromArray(d.Rect) ?? throw new FormatException("has no resolved rect");
        var id = a.String(LoggerKeys.TrackId) ?? d.Step ?? "";
        var samples = new List<(double, Box)> { (d.T, rect) };
        if (tracks.TryGetValue(id, out var updates))
        {
            samples.AddRange(updates.Where(u => u.T >= d.T - 1e-9 && Box.FromArray(u.Rect) is not null).Select(u => (u.T, Box.FromArray(u.Rect)!.Value)));
        }
        var track = new TrackedRect(id, samples);

        var kind = d.Name == N.Highlight ? RegionKind.Highlight
            : d.Name == N.Spotlight ? RegionKind.Spotlight
            : d.Name == N.Blur ? RegionKind.Blur
            : RegionKind.Redact;

        double end;
        if (kind is RegionKind.Highlight)
        {
            end = d.T + (d.Duration ?? a.Number(Duration) ?? 1.0);
        }
        else if (kind is RegionKind.Spotlight)
        {
            end = d.T + (d.Duration ?? a.Number(Duration) ?? 1.5);
        }
        else
        {
            end = LifespanEnd(d, a, index);
        }

        r.Regions.Add(new RegionDirective(d.T, end, kind, track)
        {
            Style = kind == RegionKind.Highlight ? a.String(HighlightStyle) : kind == RegionKind.Redact ? a.String(RedactStyle) : null,
            Color = kind == RegionKind.Highlight ? a.String(HighlightColor) : null,
            DimPercent = kind == RegionKind.Spotlight ? a.Number(SpotlightDim) : null,
            Radius = kind == RegionKind.Blur ? a.Number(BlurRadius) : null,
            Sensitive = kind == RegionKind.Redact && a.Flag(RedactSensitive),
        });
    }

    /// <summary>End of a <c>blur</c>/<c>redact</c> lifespan: <c>&lt;d&gt;</c>, <c>until &lt;time&gt;</c>, <c>scene</c> (default) or <c>take</c>.</summary>
    static double LifespanEnd(DirectiveEvent d, ArgReader a, TakeIndex index)
    {
        if (a.Number(LoggerKeys.LifespanSeconds) is { } seconds) return d.T + seconds;
        if (d.Duration is { } dur && dur > 0) return d.T + dur;
        var scene = index.SceneAt(d.T);
        if (a.Number(BlurUntil) is { } until)
        {
            var fromTake = a.Bool(BlurUntil + LoggerKeys.FromTakeSuffix) ?? false;
            return Math.Max(d.T, fromTake ? until : (scene?.Start ?? 0) + until);
        }
        return a.String(LoggerKeys.Scope) == "take" ? index.Duration : scene?.End ?? index.Duration;
    }

    static void ReadEffect(DirectiveEvent d, ArgReader a, TakeIndex index, TakeDirectives r)
    {
        var effect = a.String(EffectName) ?? throw new FormatException("needs a name");
        var rest = a.Rest();
        var parameters = new List<string>();
        var end = index.Duration;
        var off = false;
        foreach (var word in rest)
        {
            if (word == "scene") end = index.SceneAt(d.T)?.End ?? index.Duration;
            else if (word == "take") end = index.Duration;
            else if (word == "off") off = true;
            else if (word == "on") continue;
            else if (TryDuration(word, out var seconds)) end = d.T + seconds;
            else parameters.Add(word);
        }
        r.Effects.Add(new EffectDirective(d.T, Math.Max(d.T, end), effect, parameters, off));
    }

    /// <summary>Parses <c>2s</c>, <c>500ms</c>, <c>1.5s</c>, <c>2m</c>.</summary>
    public static bool TryDuration(string word, out double seconds)
    {
        ArgumentNullException.ThrowIfNull(word);
        seconds = 0;
        var (number, scale) = word.EndsWith("ms", StringComparison.Ordinal) ? (word[..^2], 0.001)
            : word.EndsWith('s') ? (word[..^1], 1.0)
            : word.EndsWith('m') ? (word[..^1], 60.0)
            : ("", 0.0);
        if (scale == 0 || !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return false;
        seconds = v * scale;
        return true;
    }
}

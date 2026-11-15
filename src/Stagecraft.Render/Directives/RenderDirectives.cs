using Stagecraft.Render.Geometry;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Directives;

public enum TiltMode { Off, On, Full }

/// <summary><c>cursor &lt;style&gt; [size] [color] [tilt on|off|full] [trail] [ripple] [hide-when-idle] [hotspot] [stretch] [smooth] [scale-with-zoom]</c>.</summary>
public sealed record CursorDirective(double T, string Style)
{
    public string? File { get; init; }
    public double? Size { get; init; }
    public string? Color { get; init; }
    public TiltMode? Tilt { get; init; }
    public bool? Trail { get; init; }
    public bool? Ripple { get; init; }

    /// <summary>Seconds without motion before the cursor fades; 0 = off; null = not given.</summary>
    public double? HideWhenIdle { get; init; }

    public FractionalPoint? Hotspot { get; init; }
    public bool? Stretch { get; init; }
    public double? Smooth { get; init; }
    public bool? ScaleWithZoom { get; init; }
}

/// <summary><c>cursor hide [&lt;d&gt; fade]</c> / <c>cursor show [&lt;d&gt; fade]</c>.</summary>
public sealed record CursorVisibilityDirective(double T, bool Visible, double FadeSeconds);

public enum CameraKind { ZoomTo, ZoomOut, ZoomBy, Pan, FollowCursor, FollowOff }

/// <summary>A camera directive: <c>zoom to|out|by</c>, <c>pan</c>, <c>follow cursor|off</c>.</summary>
public sealed record CameraDirective(double T, CameraKind Kind, double Duration)
{
    public Box? Rect { get; init; }
    public FractionalPoint? Point { get; init; }

    /// <summary>Requested scale (<c>1.5x</c>); null = the default for the kind.</summary>
    public double? Scale { get; init; }

    public bool Fit { get; init; }
    public string? Ease { get; init; }
    public bool Hold { get; init; }
    public double? DeadzonePercent { get; init; }
    public double? LagSeconds { get; init; }
}

public sealed record ShakeDirective(double T, double Duration, double AmountPx);

/// <summary>
/// <c>zoom pulse</c> (or one click under <c>effect click-pulse</c>): a transient zoom bump about a point, layered on
/// top of the simulated camera so it never changes where the camera rests. Null <see cref="Point"/> = the cursor.
/// </summary>
public sealed record PulseDirective(double T, double Duration, double Scale, FractionalPoint? Point);

public enum CaptionAnchor { Bottom, Top, Target }

public sealed record CaptionDirective(double T, double Duration, string Text)
{
    public CaptionAnchor Anchor { get; init; } = CaptionAnchor.Bottom;
    public FractionalPoint? TargetPoint { get; init; }
    public Box? TargetRect { get; init; }
    public string Style { get; init; } = "lower-third";
    public string? Animate { get; init; }
}

public sealed record CalloutDirective(double T, double Duration, string Text, FractionalPoint Target)
{
    public Box? TargetRect { get; init; }
    public string Side { get; init; } = "auto";
}

public sealed record KeycastDirective(double T, bool Enabled)
{
    public string? Style { get; init; }
    public string? Position { get; init; }
    public bool? ShowMouse { get; init; }
    public string? KeyLabels { get; init; }
}

public sealed record TitleCardDirective(double T, double Duration, string Text, string? Subtitle);

public enum RegionKind { Highlight, Spotlight, Blur, Redact }

/// <summary>A tracked region effect (<c>highlight</c>, <c>spotlight</c>, <c>blur</c>, <c>redact</c>) active over [T, End).</summary>
public sealed record RegionDirective(double T, double End, RegionKind Kind, TrackedRect Track)
{
    public string? Style { get; init; }
    public string? Color { get; init; }
    public double? DimPercent { get; init; }
    public double? Radius { get; init; }
    public bool Sensitive { get; init; }
    public double Duration => End - T;
}

public sealed record MagnifyDirective(double T, double Duration, FractionalPoint Target, double Scale, double Radius);

public enum AnnotateKind { Arrow, Box, Circle }

public sealed record AnnotateDirective(double T, double Duration, AnnotateKind Kind, string Style)
{
    public FractionalPoint? From { get; init; }
    public FractionalPoint? To { get; init; }
    public Box? Rect { get; init; }
}

public sealed record ConfettiDirective(double T, double Duration, FractionalPoint? At);

public sealed record TransitionDirective(double T, TransitionValue Value);

/// <summary><c>effect &lt;name&gt; [params…] [&lt;d&gt;|scene|take]</c>, active over [T, End).</summary>
public sealed record EffectDirective(double T, double End, string Name, IReadOnlyList<string> Params, bool Off);

public sealed record MarkDirective(double T, string Name);

public sealed record CutDirective(double T, double Duration);

public sealed record SpeedRampDirective(double T, double Duration, double Factor);

public sealed record SlideDirective(double T, double Duration, bool Over, TransitionValue? Transition, DirectiveEvent Event);

/// <summary>Every render directive of a take in typed form, in time order per kind.</summary>
public sealed class TakeDirectives
{
    public List<CursorDirective> Cursors { get; } = [];
    public List<CursorVisibilityDirective> CursorVisibility { get; } = [];
    public List<CameraDirective> Camera { get; } = [];
    public List<ShakeDirective> Shakes { get; } = [];
    public List<PulseDirective> Pulses { get; } = [];
    public List<CaptionDirective> Captions { get; } = [];
    public List<CalloutDirective> Callouts { get; } = [];
    public List<KeycastDirective> Keycasts { get; } = [];
    public List<TitleCardDirective> TitleCards { get; } = [];
    public List<RegionDirective> Regions { get; } = [];
    public List<MagnifyDirective> Magnifiers { get; } = [];
    public List<AnnotateDirective> Annotations { get; } = [];
    public List<ConfettiDirective> Confetti { get; } = [];
    public List<TransitionDirective> Transitions { get; } = [];
    public List<EffectDirective> Effects { get; } = [];
    public List<MarkDirective> Chapters { get; } = [];
    public List<MarkDirective> Beats { get; } = [];
    public List<CutDirective> Cuts { get; } = [];
    public List<SpeedRampDirective> SpeedRamps { get; } = [];
    public List<SlideDirective> Slides { get; } = [];

    /// <summary>Problems found while reading (unknown names, missing required values); surfaced in the render report.</summary>
    public List<string> Warnings { get; } = [];
}

/// <summary>
/// A rect that follows its element: the directive's rect at its start, then every <c>track.rect</c> update with the
/// same track id, linearly interpolated between the 10 Hz samples and held after the last one.
/// </summary>
public sealed class TrackedRect
{
    readonly double[] times;
    readonly Box[] rects;

    public TrackedRect(string id, IReadOnlyList<(double T, Box Rect)> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        Id = id;
        var ordered = samples.OrderBy(s => s.T).ToList();
        times = [.. ordered.Select(s => s.T)];
        rects = [.. ordered.Select(s => s.Rect)];
    }

    public string Id { get; }
    public int SampleCount => times.Length;

    public Box At(double t)
    {
        if (times.Length == 0) return default;
        if (t <= times[0]) return rects[0];
        if (t >= times[^1]) return rects[^1];
        var i = Timing.TakeIndex.LastAtOrBefore(times, t);
        var span = times[i + 1] - times[i];
        var u = span <= 1e-9 ? 1 : (t - times[i]) / span;
        return Box.Lerp(rects[i], rects[i + 1], u);
    }

    /// <summary>How far the rect moves per second around <paramref name="t"/> (to pad fast-moving redactions).</summary>
    public double SpeedAt(double t)
    {
        if (times.Length < 2) return 0;
        var a = At(t - 0.05);
        var b = At(t + 0.05);
        var dx = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Right - a.Right));
        var dy = Math.Max(Math.Abs(b.Y - a.Y), Math.Abs(b.Bottom - a.Bottom));
        return Math.Sqrt(dx * dx + dy * dy) / 0.1;
    }
}

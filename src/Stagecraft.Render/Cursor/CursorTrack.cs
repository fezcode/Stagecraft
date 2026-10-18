using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Cursor;

/// <summary>A click effect in flight: where, how far along (0–1, eased), which button, double-click.</summary>
public sealed record ClickRippleState(FractionalPoint Position, double Progress, string Button, bool IsDoubleClick);

/// <summary>The cursor at one instant: everything the renderer needs, computed as a pure function of time.</summary>
public sealed record CursorSampleState
{
    public required FractionalPoint Position { get; init; }
    public double VelocityX { get; init; }
    public double VelocityY { get; init; }
    public double SpeedPxPerSec { get; init; }

    /// <summary>Degrees, clockwise positive, pivoting on the hotspot.</summary>
    public double TiltDegrees { get; init; }

    /// <summary>Scale along the velocity (1 = none); the perpendicular scale is its inverse.</summary>
    public double StretchAlongVelocity { get; init; } = 1;

    public double PressSquashScale { get; init; } = 1;
    public double Opacity { get; init; } = 1;
    public required string Style { get; init; }
    public required CursorConfig Config { get; init; }
    public IReadOnlyList<FractionalPoint> TrailPoints { get; init; } = [];
    public IReadOnlyList<ClickRippleState> ActiveRipples { get; init; } = [];
}

/// <summary>
/// The cursor over the whole take (spec 03 §4): path, tilt pre-simulated at 1 kHz, squash and stretch along the
/// velocity, auto-cursor (grabbing while dragging, I-beam while typing into an edit, hand over buttons and links),
/// visibility (hide/show fades, hide-when-idle, outside the window) and click ripples.
/// </summary>
public sealed class CursorTrack
{
    const double RippleSeconds = 0.38;
    readonly CursorMotion motion;
    readonly float[] tilt;
    readonly (double T, CursorConfig Config)[] configs;
    readonly List<(double Start, double End)> drags = [];
    readonly List<(double Start, double End)> typing = [];
    readonly IReadOnlyList<TargetResolvedEvent> resolved;
    readonly IReadOnlyList<PointerDownEvent> downs;
    readonly IReadOnlyList<CursorVisibilityDirective> visibility;
    readonly bool autoCursor;
    readonly bool handOnHover;
    readonly int width;
    readonly int height;

    /// <summary>Compatibility constructor (Studio sparkline): preset defaults with the given style and tilt.</summary>
    public CursorTrack(
        IReadOnlyList<TakeEvent> events,
        int captureWidth,
        int captureHeight,
        double durationSeconds,
        string defaultStyle = "arrow-modern",
        string tiltMode = "on",
        bool autoCursor = true,
        double hideWhenIdleSeconds = 0.0)
        : this(new TakeIndex(events, durationSeconds), null, new CursorSettings
        {
            Style = defaultStyle,
            Tilt = tiltMode is "off" or "full" ? tiltMode : "on",
            AutoCursor = autoCursor,
            HideWhenIdle = hideWhenIdleSeconds,
        }, captureWidth, captureHeight)
    {
    }

    public CursorTrack(TakeIndex index, TakeDirectives? directives, CursorSettings preset, int captureWidth, int captureHeight, bool? autoCursorSetting = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(preset);
        directives ??= DirectiveReader.Read(index);
        width = Math.Max(1, captureWidth);
        height = Math.Max(1, captureHeight);
        autoCursor = autoCursorSetting ?? preset.AutoCursor;
        handOnHover = preset.HandOnHover;
        resolved = index.Resolved;
        downs = index.Downs;
        visibility = directives.CursorVisibility;
        Duration = index.Duration;

        var list = new List<(double, CursorConfig)>();
        var current = CursorConfig.FromPreset(preset);
        list.Add((double.NegativeInfinity, current));
        foreach (var d in directives.Cursors)
        {
            current = current.Apply(d);
            list.Add((d.T, current));
        }
        configs = [.. list];

        motion = new CursorMotion(index.MoveT, index.MoveX, index.MoveY,
            configs.Any(c => c.Config.Smooth > 0) ? time => ConfigAt(time).Smooth : null);
        BuildDrags(index);
        BuildTyping(index);
        tilt = CursorTilt.Simulate(Duration + 0.5, motion.Velocity, time =>
        {
            var cfg = ConfigAt(time);
            return ArtFor(StyleAt(time, motion.At(time), cfg), cfg).Rotates ? cfg.Tilt : TiltMode.Off;
        });
    }

    public double Duration { get; }

    public CursorConfig ConfigAt(double t)
    {
        var i = TakeIndex.LastAtOrBefore(configs, c => c.T, t);
        return configs[Math.Max(0, i)].Config;
    }

    /// <summary>The art for a resolved style (custom files are looked up by the renderer, so fall back to the arrow here).</summary>
    static CursorArt ArtFor(string style, CursorConfig cfg) =>
        style == "custom" || !CursorLibrary.BuiltInStyles.Contains(style) ? CursorLibrary.Get("arrow-modern") : CursorLibrary.Get(style);

    public CursorSampleState SampleAt(double t, bool includeTrail = false)
    {
        var cfg = ConfigAt(t);
        if (motion.IsEmpty)
        {
            return new CursorSampleState { Position = new(width / 2.0, height / 2.0), Style = cfg.Style, Config = cfg, Opacity = 0 };
        }
        var raw = motion.At(t);
        var pos = Clamp(raw);
        var (vx, vy) = motion.Velocity(t);
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var style = StyleAt(t, pos, cfg);
        var w = CursorTilt.SmoothStep(CursorTilt.SpeedLow, CursorTilt.SpeedHigh, speed);

        var trail = new List<FractionalPoint>();
        if ((includeTrail || cfg.Trail) && speed > 60)
        {
            for (var i = 1; i <= 8; i++) trail.Add(Clamp(motion.At(t - i * 0.012)));
        }

        return new CursorSampleState
        {
            Position = pos,
            VelocityX = vx,
            VelocityY = vy,
            SpeedPxPerSec = speed,
            TiltDegrees = CursorTilt.Sample(tilt, t),
            StretchAlongVelocity = cfg.Stretch ? 1 + 0.08 * w : 1,
            PressSquashScale = PressSquash(t),
            Opacity = Opacity(t, raw, cfg),
            Style = style,
            Config = cfg,
            TrailPoints = trail,
            ActiveRipples = cfg.Ripple ? Ripples(t) : [],
        };
    }

    FractionalPoint Clamp(FractionalPoint p) => new(Math.Clamp(p.X, 0, width), Math.Clamp(p.Y, 0, height));

    string StyleAt(double t, FractionalPoint pos, CursorConfig cfg)
    {
        var style = cfg.Style;
        if (!autoCursor || style is "dot" or "ring" or "spotlight" or "custom") return style;
        if (Inside(drags, t)) return "grabbing";
        if (Inside(typing, t)) return "ibeam";
        if (handOnHover && style.StartsWith("arrow", StringComparison.Ordinal))
        {
            var i = TakeIndex.LastAtOrBefore(resolved, r => r.T, t);
            if (i >= 0 && resolved[i].Element?.Type is "Button" or "Hyperlink" or "MenuItem" or "TabItem" &&
                resolved[i].Rect is { Count: >= 4 } r && pos.X >= r[0] && pos.X <= r[0] + r[2] && pos.Y >= r[1] && pos.Y <= r[1] + r[3])
            {
                return "hand";
            }
        }
        return style;
    }

    static bool Inside(List<(double Start, double End)> spans, double t)
    {
        var i = TakeIndex.LastAtOrBefore(spans, s => s.Start, t);
        return i >= 0 && t <= spans[i].End;
    }

    /// <summary>A press that moves more than 6 px before release is a drag: <c>grabbing</c> from press to release.</summary>
    void BuildDrags(TakeIndex index)
    {
        foreach (var down in index.Downs)
        {
            var up =index.Ups.FirstOrDefault(u => u.T >= down.T && u.Button == down.Button);
            var end = up?.T ?? index.Duration;
            var moved = false;
            for (var s = Math.Max(0, TakeIndex.LastAtOrBefore(index.MoveT, down.T)); s < index.MoveT.Length && index.MoveT[s] <= end; s++)
            {
                if (Math.Abs(index.MoveX[s] - down.X) + Math.Abs(index.MoveY[s] - down.Y) > 6)
                {
                    moved = true;
                    break;
                }
            }
            if (moved) drags.Add((down.T, end));
        }
    }

    /// <summary><c>type</c> into an edit (the last resolved element before typing is an Edit/Document): I-beam while typing.</summary>
    void BuildTyping(TakeIndex index)
    {
        foreach (var typed in index.Typed)
        {
            var keys = index.KeyDowns.Where(k => k.Step == typed.Step).ToList();
            var start = keys.Count > 0 ? keys[0].T : typed.T;
            var r = TakeIndex.LastAtOrBefore(index.Resolved, e => e.T, start);
            if (r >= 0 && index.Resolved[r].Element?.Type is "Edit" or "Document" or "ComboBox")
            {
                typing.Add((start, typed.T + 0.3));
            }
        }
        typing.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    double PressSquash(double t)
    {
        var i = TakeIndex.LastAtOrBefore(downs, d => d.T, t);
        if (i < 0) return 1;
        var age = t - downs[i].T;
        if (age > 0.09) return 1;
        return 1 - 0.12 * Math.Sin(age / 0.09 * Math.PI);
    }

    double Opacity(double t, FractionalPoint raw, CursorConfig cfg)
    {
        var opacity = 1.0;
        var v = TakeIndex.LastAtOrBefore(visibility, x => x.T, t);
        if (v >= 0)
        {
            var d = visibility[v];
            var p = d.FadeSeconds <= 0 ? 1 : Math.Clamp((t - d.T) / d.FadeSeconds, 0, 1);
            opacity = d.Visible ? Math.Min(1, (v > 0 && !visibility[v - 1].Visible ? 0 : 1) + p) : 1 - p;
        }
        if (cfg.HideWhenIdle > 0)
        {
            var idle = motion.IdleSeconds(t);
            if (idle > cfg.HideWhenIdle) opacity *= Math.Clamp(1 - (idle - cfg.HideWhenIdle) / 0.25, 0, 1);
        }
        // The pointer outside the captured window is not drawn at the window edge.
        var outside = Math.Max(Math.Max(-raw.X, raw.X - width), Math.Max(-raw.Y, raw.Y - height));
        if (outside > 4) opacity *= Math.Clamp(1 - (outside - 4) / 24, 0, 1);
        return opacity;
    }

    IReadOnlyList<ClickRippleState> Ripples(double t)
    {
        var list = new List<ClickRippleState>();
        var i = TakeIndex.LastAtOrBefore(downs, d => d.T, t);
        for (; i >= 0 && t - downs[i].T <= RippleSeconds + 0.2; i--)
        {
            var d = downs[i];
            var age = t - d.T;
            var isDouble = i > 0 && d.T - downs[i - 1].T <= 0.45 && Math.Abs(d.X - downs[i - 1].X) + Math.Abs(d.Y - downs[i - 1].Y) <= 8;
            var length = isDouble ? RippleSeconds + 0.2 : RippleSeconds;
            if (age > length) continue;
            var p = age / length;
            list.Add(new ClickRippleState(new FractionalPoint(d.X, d.Y), 1 - Math.Pow(1 - p, 3), d.Button, isDouble));
        }
        return list;
    }
}

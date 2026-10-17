using System.Text.Json;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Cursor;

public sealed record ClickRippleState(
    FractionalPoint Position,
    double Progress,
    string Button,
    bool IsDoubleClick);

public sealed record CursorSampleState(
    FractionalPoint Position,
    double VelocityX,
    double VelocityY,
    double SpeedPxPerSec,
    double TiltDegrees,
    double StretchAlongVelocity,
    double PressSquashScale,
    double Opacity,
    string Style,
    IReadOnlyList<FractionalPoint> TrailPoints,
    IReadOnlyList<ClickRippleState> ActiveRipples);

/// <summary>
/// Pre-simulates cursor position (Catmull-Rom), velocity, direction-aware tilt with a 1 kHz critically-damped spring
/// (<c>ω = 18 rad/s</c>), squash &amp; stretch, auto-cursor style switching, idle fade, and click ripples (spec 03 §4).
/// </summary>
public sealed class CursorTrack
{
    readonly List<PointerMoveEvent> moves;
    readonly List<PointerDownEvent> downs;
    readonly List<PointerUpEvent> ups;
    readonly List<TargetResolvedEvent> resolvedTargets;
    readonly List<TextTypedEvent> textEvents;
    readonly List<DirectiveEvent> cursorDirectives;
    readonly float[] simulatedTiltDeg;
    readonly double duration;
    readonly int width;
    readonly int height;
    readonly string defaultStyle;
    readonly string tiltMode;
    readonly bool autoCursor;
    readonly double hideWhenIdleSeconds;

    public CursorTrack(
        IReadOnlyList<TakeEvent> events,
        int captureWidth,
        int captureHeight,
        double durationSeconds,
        string defaultStyle = "arrow-modern",
        string tiltMode = "natural",
        bool autoCursor = true,
        double hideWhenIdleSeconds = 0.0)
    {
        ArgumentNullException.ThrowIfNull(events);
        width = Math.Max(1, captureWidth);
        height = Math.Max(1, captureHeight);
        this.defaultStyle = defaultStyle;
        this.tiltMode = tiltMode;
        this.autoCursor = autoCursor;
        this.hideWhenIdleSeconds = hideWhenIdleSeconds;

        moves = [.. events.OfType<PointerMoveEvent>().OrderBy(e => e.T)];
        downs = [.. events.OfType<PointerDownEvent>().OrderBy(e => e.T)];
        ups = [.. events.OfType<PointerUpEvent>().OrderBy(e => e.T)];
        resolvedTargets = [.. events.OfType<TargetResolvedEvent>().OrderBy(e => e.T)];
        textEvents = [.. events.OfType<TextTypedEvent>().OrderBy(e => e.T)];
        cursorDirectives = [.. events.OfType<DirectiveEvent>().Where(d => d.Name.StartsWith("cursor", StringComparison.Ordinal)).OrderBy(d => d.T)];

        duration = Math.Max(durationSeconds, events.Count > 0 ? events.Max(e => e.T) + 0.5 : 1.0);
        simulatedTiltDeg = PreSimulateTiltSpring(duration, tiltMode);
    }

    public CursorSampleState SampleAt(double t, bool includeTrail = false)
    {
        var pos = InterpolateCatmullRom(t);
        var (vx, vy) = ComputeVelocity(t);
        var speed = Math.Sqrt(vx * vx + vy * vy);
        var w = SmoothStep(40.0, 900.0, speed);

        var style = ResolveStyleAt(t, pos, speed);
        var allowsRotation = !string.Equals(style, "ibeam", StringComparison.OrdinalIgnoreCase) &&
                             !string.Equals(style, "crosshair", StringComparison.OrdinalIgnoreCase) &&
                             !string.Equals(style, "dot", StringComparison.OrdinalIgnoreCase);

        var tilt = allowsRotation ? SampleSimulatedTilt(t) : 0.0;
        var stretch = 1.0 + 0.08 * w;
        var squash = ComputePressSquash(t);
        var opacity = ComputeOpacity(t);

        var trail = new List<FractionalPoint>();
        if (includeTrail && speed > 60.0)
        {
            for (var i = 1; i <= 7; i++)
            {
                var pastT = Math.Max(0.0, t - i * 0.010);
                trail.Add(InterpolateCatmullRom(pastT));
            }
        }

        var ripples = ComputeRipples(t);
        return new CursorSampleState(pos, vx, vy, speed, tilt, stretch, squash, opacity, style, trail, ripples);
    }

    public static double ComputeTargetTiltDegrees(double vx, double vy, string tiltMode = "natural")
    {
        if (string.Equals(tiltMode, "off", StringComparison.OrdinalIgnoreCase))
        {
            return 0.0;
        }

        var speed = Math.Sqrt(vx * vx + vy * vy);
        if (speed < 1e-3) return 0.0;

        var w = SmoothStep(40.0, 900.0, speed);
        if (w <= 0.0) return 0.0;

        if (string.Equals(tiltMode, "full", StringComparison.OrdinalIgnoreCase))
        {
            // Rest direction of an arrow cursor points up-left: (-1, -1) normalized
            const double restX = -0.7071067811865475;
            const double restY = -0.7071067811865475;
            var dirX = vx / speed;
            var dirY = vy / speed;

            var cross = restX * dirY - restY * dirX;
            var dot = restX * dirX + restY * dirY;
            var signedAngleDeg = Math.Atan2(cross, dot) * (180.0 / Math.PI);
            return Math.Clamp(signedAngleDeg * w, -180.0, 180.0);
        }

        // Direction-aware natural tilt: horizontal bank (±14 deg) + vertical pitch (±6 deg), clamped to ±18 deg
        var thetaX = Math.Clamp(vx / 600.0, -1.0, 1.0) * 14.0;
        var thetaY = Math.Clamp(vy / 800.0, -1.0, 1.0) * 6.0;
        return Math.Clamp((thetaX + thetaY) * w, -18.0, 18.0);
    }

    float[] PreSimulateTiltSpring(double totalSeconds, string mode)
    {
        var steps = Math.Max(2, (int)Math.Ceiling(totalSeconds * 1000.0) + 1);
        var result = new float[steps];
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }

        const double omega = 18.0; // rad/s critically damped spring (spec 03 §4.3)
        const double dt = 0.001;
        var theta = 0.0;
        var vel = 0.0;

        for (var i = 0; i < steps; i++)
        {
            var t = i * dt;
            var (vx, vy) = ComputeVelocity(t);
            var target = ComputeTargetTiltDegrees(vx, vy, mode);
            var accel = (omega * omega * (target - theta)) - (2.0 * omega * vel);
            vel += accel * dt;
            theta += vel * dt;
            result[i] = (float)theta;
        }

        return result;
    }

    double SampleSimulatedTilt(double t)
    {
        if (simulatedTiltDeg.Length == 0 || t <= 0) return 0.0;
        var idx = t * 1000.0;
        var i0 = Math.Clamp((int)Math.Floor(idx), 0, simulatedTiltDeg.Length - 1);
        var i1 = Math.Clamp(i0 + 1, 0, simulatedTiltDeg.Length - 1);
        var frac = idx - i0;
        return simulatedTiltDeg[i0] + (simulatedTiltDeg[i1] - simulatedTiltDeg[i0]) * frac;
    }

    (double Vx, double Vy) ComputeVelocity(double t)
    {
        const double delta = 0.008; // central difference over ±8 ms (spec 03 §4.3)
        var t0 = Math.Max(0.0, t - delta);
        var t1 = Math.Min(duration, t + delta);
        var dt = t1 - t0;
        if (dt <= 1e-6) return (0.0, 0.0);

        var p0 = InterpolateCatmullRom(t0);
        var p1 = InterpolateCatmullRom(t1);
        return ((p1.X - p0.X) / dt, (p1.Y - p0.Y) / dt);
    }

    FractionalPoint InterpolateCatmullRom(double t)
    {
        if (moves.Count == 0) return new FractionalPoint(width / 2.0, height / 2.0);
        if (t <= moves[0].T) return ClampToCapture(moves[0].X, moves[0].Y);
        if (t >= moves[^1].T) return ClampToCapture(moves[^1].X, moves[^1].Y);

        var lo = 0;
        var hi = moves.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var mt = moves[mid].T;
            if (mt < t) lo = mid + 1;
            else if (mt > t) hi = mid - 1;
            else return ClampToCapture(moves[mid].X, moves[mid].Y);
        }

        var i1 = Math.Max(0, lo - 1);
        var i2 = Math.Min(moves.Count - 1, lo);
        var i0 = Math.Max(0, i1 - 1);
        var i3 = Math.Min(moves.Count - 1, i2 + 1);

        var p0 = moves[i0];
        var p1 = moves[i1];
        var p2 = moves[i2];
        var p3 = moves[i3];

        var dt = p2.T - p1.T;
        if (dt <= 1e-9) return ClampToCapture(p2.X, p2.Y);
        var u = Math.Clamp((t - p1.T) / dt, 0.0, 1.0);
        var u2 = u * u;
        var u3 = u2 * u;

        var x = 0.5 * ((2.0 * p1.X) +
                       (-p0.X + p2.X) * u +
                       (2.0 * p0.X - 5.0 * p1.X + 4.0 * p2.X - p3.X) * u2 +
                       (-p0.X + 3.0 * p1.X - 3.0 * p2.X + p3.X) * u3);
        var y = 0.5 * ((2.0 * p1.Y) +
                       (-p0.Y + p2.Y) * u +
                       (2.0 * p0.Y - 5.0 * p1.Y + 4.0 * p2.Y - p3.Y) * u2 +
                       (-p0.Y + 3.0 * p1.Y - 3.0 * p2.Y + p3.Y) * u3);

        return ClampToCapture(x, y);
    }

    FractionalPoint ClampToCapture(double x, double y) =>
        new(Math.Clamp(x, 0.0, width), Math.Clamp(y, 0.0, height));

    double ComputePressSquash(double t)
    {
        foreach (var d in downs)
        {
            var elapsed = t - d.T;
            if (elapsed >= 0 && elapsed <= 0.090)
            {
                // Smooth press squash to 0.88 over 90 ms (spec 03 §4.3)
                var phase = Math.Sin((elapsed / 0.090) * Math.PI);
                return 1.0 - 0.12 * phase;
            }
        }
        return 1.0;
    }

    string ResolveStyleAt(double t, FractionalPoint pos, double speed)
    {
        var style = defaultStyle;
        foreach (var dir in cursorDirectives)
        {
            if (dir.T <= t && dir.Name == "cursor" &&
                dir.Args.TryGetValue("style", out var el) && el.ValueKind == JsonValueKind.String)
            {
                style = el.GetString() ?? style;
            }
        }

        if (!autoCursor) return style;

        // 1. Grabbing while a drag holds the button and moves (spec 03 §4.1)
        var lastDown = downs.LastOrDefault(d => d.T <= t);
        if (lastDown is not null)
        {
            var matchingUp = ups.FirstOrDefault(u => u.T >= lastDown.T);
            var isHeld = matchingUp is null || matchingUp.T > t;
            var totalHold = matchingUp is null ? double.PositiveInfinity : (matchingUp.T - lastDown.T);
            if (isHeld && totalHold >= 0.12 && (t - lastDown.T >= 0.06))
            {
                return "grabbing";
            }
        }

        // 2. IBeam while typing into an Edit control
        var activeType = textEvents.LastOrDefault(te => Math.Abs(t - te.T) <= 0.6);
        var lastResolved = resolvedTargets.LastOrDefault(r => r.T <= t + 0.05);
        if (activeType is not null &&
            string.Equals(lastResolved?.Element?.Type, "Edit", StringComparison.OrdinalIgnoreCase))
        {
            return "ibeam";
        }

        // 3. Hand when hovering a resolved Button or Hyperlink
        if (lastResolved is not null &&
            (string.Equals(lastResolved.Element?.Type, "Button", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(lastResolved.Element?.Type, "Hyperlink", StringComparison.OrdinalIgnoreCase)) &&
            lastResolved.Rect is { Count: >= 4 } rect)
        {
            var rx = rect[0];
            var ry = rect[1];
            var rw = rect[2];
            var rh = rect[3];
            if (pos.X >= rx && pos.X <= rx + rw && pos.Y >= ry && pos.Y <= ry + rh)
            {
                return "hand";
            }
        }

        return style;
    }

    double ComputeOpacity(double t)
    {
        // Check explicit cursor hide / cursor show directives
        var hideDir = cursorDirectives.LastOrDefault(d => d.T <= t && d.Name is "cursor hide" or "cursor show");
        if (hideDir is not null && hideDir.Name == "cursor hide")
        {
            var fadeDur = Math.Max(0.05, hideDir.Duration ?? 0.2);
            return Math.Clamp(1.0 - (t - hideDir.T) / fadeDur, 0.0, 1.0);
        }

        if (hideWhenIdleSeconds > 0 && moves.Count > 0)
        {
            // Find last actual motion before t
            var lastActiveTime = 0.0;
            for (var i = 1; i < moves.Count && moves[i].T <= t; i++)
            {
                var dx = moves[i].X - moves[i - 1].X;
                var dy = moves[i].Y - moves[i - 1].Y;
                if (dx * dx + dy * dy > 1.0)
                {
                    lastActiveTime = moves[i].T;
                }
            }
            var idle = t - lastActiveTime;
            if (idle > hideWhenIdleSeconds)
            {
                return Math.Clamp(1.0 - (idle - hideWhenIdleSeconds) / 0.25, 0.0, 1.0);
            }
        }

        return 1.0;
    }

    IReadOnlyList<ClickRippleState> ComputeRipples(double t)
    {
        const double rippleDuration = 0.380; // 380 ms (spec 03 §4.4)
        var list = new List<ClickRippleState>();
        for (var i = 0; i < downs.Count; i++)
        {
            var down = downs[i];
            var elapsed = t - down.T;
            if (elapsed >= 0 && elapsed <= rippleDuration)
            {
                var isDouble = i > 0 && (down.T - downs[i - 1].T) <= 0.35;
                var progress = elapsed / rippleDuration;
                var eased = 1.0 - Math.Pow(1.0 - progress, 3); // cubic ease-out
                list.Add(new ClickRippleState(new FractionalPoint(down.X, down.Y), eased, down.Button, isDouble));
            }
        }
        return list;
    }

    static double SmoothStep(double edge0, double edge1, double x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}

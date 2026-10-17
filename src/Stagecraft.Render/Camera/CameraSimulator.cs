using System.Text.Json;
using Stagecraft.Render.Cursor;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Camera;

public sealed record CameraSampleState(
    double CenterX,
    double CenterY,
    double Scale,
    double ShakeOffsetX,
    double ShakeOffsetY,
    double RadialBlurStrength);

/// <summary>
/// Pre-simulates camera pan and zoom in log-scale space using critically-damped springs (<c>ω = 4.6 / d</c>),
/// dead-zone cursor following, auto-zoom on click/typing clusters, dramatic anticipation/overshoot, edge clamping,
/// and camera shake (spec 03 §5).
/// </summary>
public sealed class CameraSimulator
{
    readonly CameraSampleState[] samples;
    readonly int width;
    readonly int height;

    public CameraSimulator(
        IReadOnlyList<TakeEvent> events,
        CursorTrack cursorTrack,
        int footageWidth,
        int footageHeight,
        double durationSeconds,
        bool autoZoom = false,
        bool dramatic = false)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(cursorTrack);
        width = Math.Max(1, footageWidth);
        height = Math.Max(1, footageHeight);
        var dur = Math.Max(durationSeconds, events.Count > 0 ? events.Max(e => e.T) + 0.5 : 1.0);
        samples = PreSimulate(events, cursorTrack, width, height, dur, autoZoom, dramatic);
    }

    public CameraSampleState SampleAt(double sourceTimeSeconds)
    {
        if (samples.Length == 0 || sourceTimeSeconds <= 0)
        {
            return samples.Length > 0 ? samples[0] : new CameraSampleState(width / 2.0, height / 2.0, 1.0, 0, 0, 0);
        }
        var idx = sourceTimeSeconds * 240.0;
        var i0 = Math.Clamp((int)Math.Floor(idx), 0, samples.Length - 1);
        var i1 = Math.Clamp(i0 + 1, 0, samples.Length - 1);
        var f = idx - i0;
        var a = samples[i0];
        var b = samples[i1];

        // Interpolate scale in log space so zoom feels linear to the eye (spec 03 §5)
        var logScale = Math.Log(a.Scale) + (Math.Log(b.Scale) - Math.Log(a.Scale)) * f;
        return new CameraSampleState(
            a.CenterX + (b.CenterX - a.CenterX) * f,
            a.CenterY + (b.CenterY - a.CenterY) * f,
            Math.Exp(logScale),
            a.ShakeOffsetX + (b.ShakeOffsetX - a.ShakeOffsetX) * f,
            a.ShakeOffsetY + (b.ShakeOffsetY - a.ShakeOffsetY) * f,
            a.RadialBlurStrength + (b.RadialBlurStrength - a.RadialBlurStrength) * f);
    }

    static CameraSampleState[] PreSimulate(
        IReadOnlyList<TakeEvent> events,
        CursorTrack cursorTrack,
        int w,
        int h,
        double duration,
        bool autoZoom,
        bool dramatic)
    {
        const double hz = 240.0;
        const double dt = 1.0 / hz;
        var totalSteps = Math.Max(2, (int)Math.Ceiling(duration * hz) + 1);
        var result = new CameraSampleState[totalSteps];

        var directives = events.OfType<DirectiveEvent>().OrderBy(d => d.T).ToList();
        var autoTargets = autoZoom ? BuildAutoZoomTargets(events, w, h) : [];

        var cx = w / 2.0;
        var cy = h / 2.0;
        var vx = 0.0;
        var vy = 0.0;

        var logZ = 0.0; // ln(1.0) = 0
        var vLogZ = 0.0;

        var targetX = w / 2.0;
        var targetY = h / 2.0;
        var targetScale = 1.0;
        var activeTransitionDur = 0.45;
        var followingCursor = false;
        var deadzoneFraction = 0.35;

        var dirIdx = 0;

        for (var step = 0; step < totalSteps; step++)
        {
            var t = step * dt;

            while (dirIdx < directives.Count && directives[dirIdx].T <= t + 1e-6)
            {
                var d = directives[dirIdx++];
                if (d.Name is "zoom to" or "zoom" or "zoom-in")
                {
                    activeTransitionDur = Math.Max(0.08, d.Duration ?? 0.5);
                    targetScale = Math.Max(1.0, TryDouble(d.Args, "scale") ?? TryDouble(d.Args, "zoom") ?? 1.8);
                    if (d.Rect is { Count: >= 4 })
                    {
                        targetX = d.Rect[0] + d.Rect[2] / 2.0;
                        targetY = d.Rect[1] + d.Rect[3] / 2.0;
                        if (!d.Args.ContainsKey("scale") && d.Rect[2] > 0 && d.Rect[3] > 0)
                        {
                            var fitScale = Math.Min((double)w / d.Rect[2], (double)h / d.Rect[3]) * 0.75;
                            targetScale = Math.Clamp(fitScale, 1.2, 3.0);
                        }
                    }
                    else if (d.Point is { Count: >= 2 })
                    {
                        targetX = d.Point[0];
                        targetY = d.Point[1];
                    }
                    else
                    {
                        var cur = cursorTrack.SampleAt(t).Position;
                        targetX = cur.X;
                        targetY = cur.Y;
                    }
                }
                else if (d.Name == "zoom by")
                {
                    activeTransitionDur = Math.Max(0.08, d.Duration ?? 0.4);
                    var mult = TryDouble(d.Args, "scale") ?? TryDouble(d.Args, "factor") ?? 1.25;
                    targetScale = Math.Clamp(targetScale * mult, 1.0, 4.0);
                }
                else if (d.Name is "zoom out" or "zoom reset" or "zoom-reset" or "camera reset")
                {
                    activeTransitionDur = Math.Max(0.08, d.Duration ?? 0.5);
                    targetScale = 1.0;
                    targetX = w / 2.0;
                    targetY = h / 2.0;
                    followingCursor = false;
                }
                else if (d.Name == "pan to")
                {
                    activeTransitionDur = Math.Max(0.08, d.Duration ?? 0.45);
                    if (d.Point is { Count: >= 2 })
                    {
                        targetX = d.Point[0];
                        targetY = d.Point[1];
                    }
                    else if (d.Rect is { Count: >= 4 })
                    {
                        targetX = d.Rect[0] + d.Rect[2] / 2.0;
                        targetY = d.Rect[1] + d.Rect[3] / 2.0;
                    }
                }
                else if (d.Name == "follow cursor")
                {
                    followingCursor = true;
                    if (TryDouble(d.Args, "deadzone") is { } dz && dz > 0)
                    {
                        deadzoneFraction = dz > 1.0 ? dz / 100.0 : dz;
                    }
                }
                else if (d.Name == "follow off")
                {
                    followingCursor = false;
                }
            }

            // Apply auto-zoom cluster if no explicit zoom directive is active
            if (autoZoom && targetScale <= 1.01 && ! directives.Any(d => d.Name.StartsWith("zoom", StringComparison.Ordinal)))
            {
                var autoCluster = autoTargets.FirstOrDefault(a => t >= a.StartT && t <= a.EndT);
                if (autoCluster != default)
                {
                    targetScale = 1.6;
                    targetX = autoCluster.CenterX;
                    targetY = autoCluster.CenterY;
                    activeTransitionDur = 0.45;
                }
                else
                {
                    targetScale = 1.0;
                    targetX = w / 2.0;
                    targetY = h / 2.0;
                }
            }

            // Dead-zone cursor following (spec 03 §5)
            if (followingCursor && Math.Exp(logZ) > 1.01)
            {
                var curPos = cursorTrack.SampleAt(t).Position;
                var curZ = Math.Exp(logZ);
                var visW = w / curZ;
                var visH = h / curZ;
                var dzHalfW = (visW * deadzoneFraction) * 0.5;
                var dzHalfH = (visH * deadzoneFraction) * 0.5;

                if (Math.Abs(curPos.X - targetX) > dzHalfW)
                {
                    targetX = curPos.X > targetX ? curPos.X - dzHalfW : curPos.X + dzHalfW;
                }
                if (Math.Abs(curPos.Y - targetY) > dzHalfH)
                {
                    targetY = curPos.Y > targetY ? curPos.Y - dzHalfH : curPos.Y + dzHalfH;
                }
            }

            // Critically damped spring chosen so 99% of move completes in authored duration: ω = 4.6 / d (spec 03 §5)
            var omega = 4.6 / Math.Max(0.08, activeTransitionDur);
            var dampingRatio = dramatic ? 0.82 : 1.0; // slight overshoot on dramatic preset

            var targetLogZ = Math.Log(Math.Max(1.0, targetScale));
            var aLogZ = (omega * omega * (targetLogZ - logZ)) - (2.0 * dampingRatio * omega * vLogZ);
            vLogZ += aLogZ * dt;
            logZ += vLogZ * dt;

            var scale = Math.Max(1.0, Math.Exp(logZ));
            var clampedTarget = ClampCenterToFootage(targetX, targetY, scale, w, h);

            var ax = (omega * omega * (clampedTarget.X - cx)) - (2.0 * dampingRatio * omega * vx);
            var ay = (omega * omega * (clampedTarget.Y - cy)) - (2.0 * dampingRatio * omega * vy);
            vx += ax * dt;
            vy += ay * dt;
            cx += vx * dt;
            cy += vy * dt;

            var clampedNow = ClampCenterToFootage(cx, cy, scale, w, h);
            cx = clampedNow.X;
            cy = clampedNow.Y;

            var (shakeX, shakeY) = ComputeShakeOffset(directives, t);
            var radialBlur = dramatic ? Math.Clamp(Math.Abs(vLogZ) * 0.25, 0.0, 1.0) : 0.0;

            result[step] = new CameraSampleState(cx, cy, scale, shakeX, shakeY, radialBlur);
        }

        return result;
    }

    public static (double X, double Y) ClampCenterToFootage(double centerX, double centerY, double scale, int width, int height)
    {
        if (scale <= 1.0001) return (width / 2.0, height / 2.0);
        var halfVisW = (width / scale) * 0.5;
        var halfVisH = (height / scale) * 0.5;
        var minX = halfVisW;
        var maxX = width - halfVisW;
        var minY = halfVisH;
        var maxY = height - halfVisH;
        return (Math.Clamp(centerX, minX, maxX), Math.Clamp(centerY, minY, maxY));
    }

    static List<(double StartT, double EndT, double CenterX, double CenterY)> BuildAutoZoomTargets(
        IReadOnlyList<TakeEvent> events,
        int w,
        int h)
    {
        // Click clusters within 1.5 s and 300 px -> zoom 1.6x centred on cluster, out after 1.2 s idle (spec 03 §5)
        var clicks = events.OfType<PointerDownEvent>().OrderBy(c => c.T).ToList();
        var clusters = new List<(double StartT, double EndT, double CenterX, double CenterY)>();
        var i = 0;
        while (i < clicks.Count)
        {
            var group = new List<PointerDownEvent> { clicks[i] };
            var j = i + 1;
            while (j < clicks.Count &&
                   (clicks[j].T - group[^1].T) <= 1.5 &&
                   Math.Sqrt(Math.Pow(clicks[j].X - group[0].X, 2) + Math.Pow(clicks[j].Y - group[0].Y, 2)) <= 300.0)
            {
                group.Add(clicks[j]);
                j++;
            }

            if (group.Count >= 2)
            {
                var avgX = Math.Clamp(group.Average(c => c.X), 0, w);
                var avgY = Math.Clamp(group.Average(c => c.Y), 0, h);
                clusters.Add(( Math.Max(0, group[0].T - 0.15), group[^1].T + 1.2, avgX, avgY));
            }
            i = j;
        }
        return clusters;
    }

    static (double X, double Y) ComputeShakeOffset(List<DirectiveEvent> directives, double t)
    {
        double ox = 0;
        double oy = 0;
        foreach (var d in directives)
        {
            if (d.Name is "shake" or "effect shake")
            {
                var dur = Math.Max(0.15, d.Duration ?? 0.4);
                var elapsed = t - d.T;
                if (elapsed >= 0 && elapsed <= dur)
                {
                    var decay = 1.0 - (elapsed / dur);
                    var amp = (TryDouble(d.Args, "strength") ?? 8.0) * decay;
                    ox += Math.Sin(elapsed * 75.0) * amp;
                    oy += Math.Cos(elapsed * 61.0) * amp * 0.75;
                }
            }
        }
        return (ox, oy);
    }

    static double? TryDouble(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v) ? v : null;
}

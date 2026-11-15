using Stagecraft.Render.Cursor;
using Stagecraft.Render.Directives;
using Stagecraft.Render.Themes;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Camera;

/// <summary>The camera at one instant: centre (footage px), scale (1 = whole footage), shake (canvas px) and zoom-blur strength.</summary>
public sealed record CameraSampleState(
    double CenterX,
    double CenterY,
    double Scale,
    double ShakeOffsetX,
    double ShakeOffsetY,
    double RadialBlurStrength);

/// <summary>
/// The camera over the whole take (spec 03 §5), pre-simulated at 240 Hz and sampled as a pure function of time.
/// <c>zoom to|by|out</c> and <c>pan</c> start <see cref="CameraMove"/>s on the centre and log-scale channels that land
/// exactly at their authored duration; <c>follow cursor</c> drives the centre with a dead zone and a lag spring;
/// auto-zoom adds moves around click/typing clusters; the visible area is softly, then hard, clamped to the footage.
/// </summary>
public sealed class CameraSimulator
{
    const double Hz = 240;
    const double MaxScale = 8;
    readonly double[] cx;
    readonly double[] cy;
    readonly double[] lz;
    readonly int width;
    readonly int height;
    readonly IReadOnlyList<ShakeDirective> shakes;
    readonly IReadOnlyList<(double T, double Duration, double Scale, double X, double Y)> pulses;
    readonly bool zoomBlur;

    /// <summary>Default bump of <c>effect click-pulse</c> when no scale is given.</summary>
    public const double ClickPulseScale = 1.05;

    /// <summary>Length of one <c>effect click-pulse</c> bump.</summary>
    public const double ClickPulseSeconds = 0.4;

    /// <summary>Compatibility constructor (Studio): reads directives from the events.</summary>
    public CameraSimulator(IReadOnlyList<TakeEvent> events, CursorTrack cursorTrack, int footageWidth, int footageHeight, double durationSeconds,
        bool autoZoom = false, bool dramatic = false)
        : this(new TakeIndex(events, durationSeconds), null, cursorTrack, new CameraSettings { AutoZoom = autoZoom, Dramatic = dramatic },
            footageWidth, footageHeight)
    {
    }

    public CameraSimulator(TakeIndex index, TakeDirectives? directives, CursorTrack cursor, CameraSettings settings, int footageWidth, int footageHeight)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(settings);
        directives ??= DirectiveReader.Read(index);
        width = Math.Max(1, footageWidth);
        height = Math.Max(1, footageHeight);
        shakes = directives.Shakes;
        zoomBlur = settings.ZoomBlur;

        (double, double) CursorAt(double t)
        {
            var p = cursor.SampleAt(t).Position;
            return (p.X, p.Y);
        }

        pulses = PlanPulses(index, directives, CursorAt);

        var auto = AutoZoomPlanner.Plan(index, directives, CursorAt, settings.AutoZoom, settings.AutoZoomScale, width, height);
        AutoMoves = auto;
        var all = directives.Camera.Select((d, i) => (d, Order: i)).Concat(auto.Select((d, i) => (d, Order: 100_000 + i)))
            .OrderBy(p => p.d.T).ThenBy(p => p.Order).Select(p => p.d).ToList();

        var steps = Math.Max(2, (int)Math.Ceiling((index.Duration + 1) * Hz) + 1);
        cx = new double[steps];
        cy = new double[steps];
        lz = new double[steps];
        Simulate(all, CursorAt, settings.Dramatic);
    }

    /// <summary>The camera directives auto-zoom generated (for the report and the Studio timeline).</summary>
    public IReadOnlyList<CameraDirective> AutoMoves { get; }

    void Simulate(List<CameraDirective> all, Func<double, (double X, double Y)> cursorAt, bool dramatic)
    {
        const double dt = 1 / Hz;
        double startX = 0, startY = 0, startZ = 0;
        CameraMove mx = new(width / 2.0, 0, width / 2.0, 1, null), my = new(height / 2.0, 0, height / 2.0, 1, null), mz = new(0, 0, 0, 1, null);
        double tx = width / 2.0, ty = height / 2.0, tz = 0; // targets in force
        var follow = false;
        double deadzone = 0.2, lag = 0.25, fx = 0, fy = 0, fvx = 0, fvy = 0, focusX = 0, focusY = 0;
        var next = 0;

        for (var i = 0; i < cx.Length; i++)
        {
            var t = i * dt;
            double Vel(double[] a) => i >= 2 ? (a[i - 1] - a[i - 2]) / dt : 0;
            while (next < all.Count && all[next].T <= t + 1e-9)
            {
                var d = all[next++];
                var curX = i > 0 ? cx[i - 1] : width / 2.0;
                var curY = i > 0 ? cy[i - 1] : height / 2.0;
                var curZ = i > 0 ? lz[i - 1] : 0;
                var ease = Easing.ByName(d.Ease);
                var moveCentre = true;
                switch (d.Kind)
                {
                    case CameraKind.ZoomTo:
                    {
                        var focus = d.Rect is { } r ? r.Inflate(r.W * 0.05, r.H * 0.05) : (Geometry.Box?)null;
                        var fit = focus is { } f ? Math.Min(width / Math.Max(1, f.W), height / Math.Max(1, f.H)) : MaxScale;
                        var scale = d.Fit ? fit : Math.Min(d.Scale ?? 2.0, fit);
                        tz = Math.Log(Math.Clamp(scale, 1, MaxScale));
                        var c = focus?.Center ?? d.Point ?? Point(cursorAt(t));
                        (tx, ty) = HardClamp(c.X, c.Y, Math.Exp(tz));
                        break;
                    }
                    case CameraKind.ZoomBy:
                    {
                        var k = d.Scale ?? 1;
                        var newZ = Math.Clamp(Math.Exp(tz) * k, 1, MaxScale);
                        var p = d.Point ?? new(tx, ty);
                        var applied = newZ / Math.Exp(tz);
                        (tx, ty) = HardClamp(p.X + (tx - p.X) / applied, p.Y + (ty - p.Y) / applied, newZ);
                        tz = Math.Log(newZ);
                        break;
                    }
                    case CameraKind.Pan:
                        (tx, ty) = HardClamp(d.Point!.Value.X, d.Point.Value.Y, Math.Exp(tz));
                        break;
                    case CameraKind.ZoomOut:
                        (tx, ty, tz) = (width / 2.0, height / 2.0, 0);
                        follow = false;
                        break;
                    case CameraKind.FollowCursor:
                        follow = true;
                        deadzone = Math.Clamp((d.DeadzonePercent ?? 20) / 100.0, 0, 0.9);
                        lag = Math.Max(0.02, d.LagSeconds ?? 0.25);
                        (fx, fy, fvx, fvy) = (curX, curY, Vel(cx), Vel(cy));
                        (focusX, focusY) = (curX, curY);
                        moveCentre = false;
                        if (d.Scale is { } fs)
                        {
                            tz = Math.Log(Math.Clamp(fs, 1, MaxScale));
                            mz = new CameraMove(curZ, Vel(lz), tz, 0.8, null);
                            startZ = t;
                        }
                        continue;
                    case CameraKind.FollowOff:
                        follow = false;
                        (tx, ty) = (curX, curY);
                        mx = new CameraMove(curX, 0, curX, 1e-3, null);
                        my = new CameraMove(curY, 0, curY, 1e-3, null);
                        startX = startY = t;
                        continue;
                }

                var zoomIn = tz > curZ + 0.05;
                var zEase = ease ?? (dramatic && zoomIn ? DramaticEase(tz - curZ) : null);
                mz = new CameraMove(curZ, Vel(lz), tz, d.Duration, zEase);
                startZ = t;
                if (moveCentre && !follow)
                {
                    mx = new CameraMove(curX, Vel(cx), tx, d.Duration, ease);
                    my = new CameraMove(curY, Vel(cy), ty, d.Duration, ease);
                    startX = startY = t;
                }
            }

            lz[i] = mz.At(t - startZ);
            if (follow)
            {
                // Dead zone: the focus only moves when the cursor leaves the central part of the visible area.
                var (px, py) = cursorAt(t);
                var z = Math.Exp(lz[i]);
                var halfW = width / z * deadzone / 2;
                var halfH = height / z * deadzone / 2;
                focusX = Math.Clamp(focusX, px - halfW, px + halfW);
                focusY = Math.Clamp(focusY, py - halfH, py + halfH);
                var omega = 2.5 / lag;
                fvx += (omega * omega * (focusX - fx) - 2 * omega * fvx) * dt;
                fvy += (omega * omega * (focusY - fy) - 2 * omega * fvy) * dt;
                fx += fvx * dt;
                fy += fvy * dt;
                (cx[i], cy[i]) = (fx, fy);
                (tx, ty) = (fx, fy);
            }
            else
            {
                cx[i] = mx.At(t - startX);
                cy[i] = my.At(t - startY);
            }
        }

        static global::Stagecraft.Timeline.FractionalPoint Point((double X, double Y) p) => new(p.X, p.Y);
    }

    /// <summary>Dramatic zoom-in: a 2 % dip before the zoom, then a 3 % back-out overshoot that settles by the end.</summary>
    static Func<double, double> DramaticEase(double delta)
    {
        var dip = Math.Log(0.98) / delta;
        var over = Math.Log(1.03) / delta;
        return u =>
        {
            var v = Math.Clamp((u - 0.14) / 0.86, 0, 1);
            var s = v < 0.5 ? 4 * v * v * v : 1 - Math.Pow(-2 * v + 2, 3) / 2;
            var a = u < 0.2 ? dip * Math.Sin(Math.PI * u / 0.2) : 0;
            var o = u > 0.55 ? over * Math.Sin(Math.PI * (u - 0.55) / 0.45) : 0;
            return s + a + o;
        };
    }

    (double X, double Y) HardClamp(double x, double y, double scale)
    {
        var hw = width / scale / 2;
        var hh = height / scale / 2;
        return (Math.Clamp(x, hw, width - hw), Math.Clamp(y, hh, height - hh));
    }

    /// <summary>Kept for callers that clamp a centre themselves.</summary>
    public static (double X, double Y) ClampCenterToFootage(double centerX, double centerY, double scale, int width, int height)
    {
        var s = Math.Max(1, scale);
        var hw = width / s / 2;
        var hh = height / s / 2;
        return (Math.Clamp(centerX, hw, width - hw), Math.Clamp(centerY, hh, height - hh));
    }

    public CameraSampleState SampleAt(double sourceTimeSeconds)
    {
        var idx = Math.Max(0, sourceTimeSeconds) * Hz;
        var i0 = Math.Clamp((int)idx, 0, cx.Length - 1);
        var i1 = Math.Min(cx.Length - 1, i0 + 1);
        var f = idx - i0;
        var logZ = lz[i0] + (lz[i1] - lz[i0]) * f; // log space: zoom feels linear to the eye
        var scale = Math.Max(1, Math.Exp(logZ));
        var x = cx[i0] + (cx[i1] - cx[i0]) * f;
        var y = cy[i0] + (cy[i1] - cy[i0]) * f;
        (x, y, scale) = ApplyPulses(sourceTimeSeconds, x, y, scale);
        // The visible area never leaves the footage. Targets are already clamped against their own scale and both
        // channels move on smooth curves, so the camera eases into an edge instead of hitting it.
        (x, y) = HardClamp(x, y, scale);
        var (sx, sy) = Shake(sourceTimeSeconds);
        var blur = zoomBlur ? Math.Clamp(Math.Abs(lz[i1] - lz[Math.Max(0, i0 - 1)]) * Hz / 2 * 0.35, 0, 1) : 0;
        return new CameraSampleState(x, y, scale, sx, sy, blur);
    }


    /// <summary>
    /// <c>zoom pulse</c> bumps plus one per click while <c>effect click-pulse</c> is on (drags excluded, like
    /// auto-zoom). Pulses without a point are pinned to where the cursor was when they started.
    /// </summary>
    static List<(double T, double Duration, double Scale, double X, double Y)> PlanPulses(
        TakeIndex index, TakeDirectives directives, Func<double, (double X, double Y)> cursorAt)
    {
        var list = new List<(double, double, double, double, double)>();
        foreach (var p in directives.Pulses)
        {
            var (x, y) = p.Point is { } pt ? (pt.X, pt.Y) : cursorAt(p.T);
            list.Add((p.T, p.Duration, p.Scale, x, y));
        }

        var switches = directives.Effects.Where(e => e.Name == "click-pulse").OrderBy(e => e.T).ToList();
        if (switches.Count == 0) return list;
        EffectDirective? Active(double t)
        {
            EffectDirective? on = null;
            foreach (var s in switches)
            {
                if (s.T > t + 1e-9) break;
                on = s.Off ? null : s;
            }
            return on is not null && t <= on.End + 1e-9 ? on : null;
        }
        foreach (var down in index.Downs)
        {
            if (Active(down.T) is not { } effect) continue;
            var up = index.Ups.FirstOrDefault(u => u.T >= down.T && u.Button == down.Button);
            if (up is not null && Math.Abs(up.X - down.X) + Math.Abs(up.Y - down.Y) > 12) continue; // a drag
            var scale = effect.Params.Count > 0 && double.TryParse(effect.Params[0].TrimEnd('x'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 1, 3) : ClickPulseScale;
            list.Add((down.T, ClickPulseSeconds, scale, down.X, down.Y));
        }
        return list;
    }

    /// <summary>Fast rise (first quarter, ease-out) and a smooth settle back to 1; 0 outside the pulse.</summary>
    internal static double PulseEnvelope(double u)
    {
        if (u <= 0 || u >= 1) return 0;
        if (u < 0.25)
        {
            var v = u / 0.25;
            return 1 - (1 - v) * (1 - v) * (1 - v);
        }
        var w = (u - 0.25) / 0.75;
        return 1 - w * w * (3 - 2 * w);
    }

    (double X, double Y, double Scale) ApplyPulses(double t, double x, double y, double scale)
    {
        foreach (var p in pulses)
        {
            var age = t - p.T;
            if (age <= 0 || age >= p.Duration) continue;
            var k = 1 + (p.Scale - 1) * PulseEnvelope(age / p.Duration);
            k = Math.Min(k, MaxScale / scale);
            if (k <= 1) continue;
            // Zooming by k about the pulse point keeps that point fixed on screen.
            x = p.X + (x - p.X) / k;
            y = p.Y + (y - p.Y) / k;
            scale *= k;
        }
        return (x, y, scale);
    }

    (double X, double Y) Shake(double t)
    {
        double x = 0, y = 0;
        foreach (var s in shakes)
        {
            var age = t - s.T;
            if (age < 0 || age > s.Duration) continue;
            var decay = Math.Pow(1 - age / s.Duration, 2);
            x += s.AmountPx * decay * (Math.Sin(age * 71.0) * 0.6 + Math.Sin(age * 113.0 + 1.3) * 0.4);
            y += s.AmountPx * decay * (Math.Cos(age * 83.0) * 0.6 + Math.Sin(age * 127.0 + 0.4) * 0.4);
        }
        return (x, y);
    }
}

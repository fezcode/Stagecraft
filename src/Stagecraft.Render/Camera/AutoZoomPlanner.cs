using Stagecraft.Render.Directives;
using Stagecraft.Render.Geometry;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Camera;

/// <summary>
/// Auto-zoom (spec 03 §5): clicks and typed keys that follow each other within 1.5 s and stay within 300 px form a
/// cluster; the camera zooms to the cluster (1.6× by default, less if the cluster would not fit), arriving at its first
/// event, and zooms out after 1.2 s without activity. Drags are not zoomed (the drop target would leave the view).
/// Explicit camera directives win: clusters that overlap an explicit span are dropped, other clusters still zoom.
/// </summary>
public static class AutoZoomPlanner
{
    public const double Gap = 1.5;
    public const double Radius = 300;
    public const double Idle = 1.2;
    public const double InSeconds = 0.55;
    public const double OutSeconds = 0.7;

    public sealed record Cluster(double Start, double End, Box Bounds);

    public static List<Cluster> Clusters(TakeIndex index, Func<double, (double X, double Y)> cursorAt)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(cursorAt);
        var activity = new List<(double T, double X, double Y)>();
        foreach (var d in index.Downs)
        {
            var up = index.Ups.FirstOrDefault(u => u.T >= d.T && u.Button == d.Button);
            if (up is not null && Math.Abs(up.X - d.X) + Math.Abs(up.Y - d.Y) > 12) continue; // a drag
            activity.Add((d.T, d.X, d.Y));
        }
        foreach (var k in index.KeyDowns)
        {
            var (x, y) = cursorAt(k.T);
            activity.Add((k.T, x, y));
        }
        activity.Sort((a, b) => a.T.CompareTo(b.T));

        var clusters = new List<Cluster>();
        var group = new List<(double T, double X, double Y)>();
        foreach (var e in activity)
        {
            if (group.Count > 0)
            {
                var cx = group.Average(g => g.X);
                var cy = group.Average(g => g.Y);
                var far = Math.Sqrt((e.X - cx) * (e.X - cx) + (e.Y - cy) * (e.Y - cy)) > Radius;
                if (e.T - group[^1].T > Gap || far)
                {
                    clusters.Add(Close(group));
                    group.Clear();
                }
            }
            group.Add(e);
        }
        if (group.Count > 0) clusters.Add(Close(group));
        return clusters;

        static Cluster Close(List<(double T, double X, double Y)> g)
        {
            var x0 = g.Min(e => e.X);
            var y0 = g.Min(e => e.Y);
            return new Cluster(g[0].T, g[^1].T, new Box(x0, y0, g.Max(e => e.X) - x0, g.Max(e => e.Y) - y0));
        }
    }

    /// <summary>Camera directives for the clusters, honouring explicit spans and the <c>effect auto-zoom on|off</c> switch.</summary>
    public static List<CameraDirective> Plan(
        TakeIndex index,
        TakeDirectives directives,
        Func<double, (double X, double Y)> cursorAt,
        bool enabledByDefault,
        double scale,
        int width,
        int height)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(directives);
        var switches = directives.Effects.Where(e => e.Name == "auto-zoom").OrderBy(e => e.T).ToList();
        bool Enabled(double t)
        {
            var on = enabledByDefault;
            foreach (var s in switches)
            {
                if (s.T <= t + 1e-9) on = !s.Off;
            }
            return on;
        }

        var spans = ExplicitSpans(directives.Camera, index.Duration);
        var plan = new List<CameraDirective>();
        var kept = Clusters(index, cursorAt)
            .Where(c => Enabled(c.Start))
            .Select(c => (c, In: Math.Max(0, c.Start - InSeconds), Out: c.End + Idle))
            .Where(c => !spans.Any(s => c.In < s.End && s.Start < c.Out + OutSeconds))
            .ToList();
        for (var i = 0; i < kept.Count; i++)
        {
            var (c, inAt, outAt) = kept[i];
            var focus = c.Bounds.Inflate(120, 90);
            var fit = Math.Min(width / Math.Max(1, focus.W), height / Math.Max(1, focus.H));
            var s = Math.Max(1.15, Math.Min(scale, fit));
            plan.Add(new CameraDirective(inAt, CameraKind.ZoomTo, Math.Min(InSeconds, Math.Max(0.25, c.Start - inAt + 0.05)))
            {
                Point = c.Bounds.Center,
                Scale = s,
            });
            var nextIn = i + 1 < kept.Count ? kept[i + 1].In : double.PositiveInfinity;
            if (nextIn > outAt + 0.3) plan.Add(new CameraDirective(Math.Min(outAt, index.Duration), CameraKind.ZoomOut, OutSeconds));
        }
        return plan;
    }

    /// <summary>From each explicit zoom/pan/follow until the camera is back at rest (the end of the next <c>zoom out</c>).</summary>
    static List<(double Start, double End)> ExplicitSpans(IReadOnlyList<CameraDirective> camera, double end)
    {
        var spans = new List<(double, double)>();
        double? open = null;
        foreach (var d in camera.OrderBy(c => c.T))
        {
            if (d.Kind == CameraKind.ZoomOut)
            {
                if (open is { } s) spans.Add((s, d.T + d.Duration));
                open = null;
            }
            else if (d.Kind != CameraKind.FollowOff)
            {
                open ??= d.T;
            }
        }
        if (open is { } o) spans.Add((o, end));
        return spans;
    }
}

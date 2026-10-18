using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;

namespace Stagecraft.Render.Timing;

/// <summary>
/// The take's events split by type and sorted by time once, so per-frame queries are binary searches instead of
/// scans of the whole log (spec 03 §13).
/// </summary>
public sealed class TakeIndex
{
    public TakeIndex(IReadOnlyList<TakeEvent> events, double manifestDuration = 0)
    {
        ArgumentNullException.ThrowIfNull(events);
        var sorted = events.Select((e, i) => (e, i)).OrderBy(p => p.e.T).ThenBy(p => p.i).Select(p => p.e).ToList();
        Events = sorted;
        var last = sorted.Count > 0 ? sorted[^1].T : 0;
        Duration = Math.Max(manifestDuration, last);
        if (Duration <= 0) Duration = 1;

        var moves = sorted.OfType<PointerMoveEvent>().ToList();
        MoveT = [.. moves.Select(m => m.T)];
        MoveX = [.. moves.Select(m => (double)m.X)];
        MoveY = [.. moves.Select(m => (double)m.Y)];
        Downs = [.. sorted.OfType<PointerDownEvent>()];
        Ups = [.. sorted.OfType<PointerUpEvent>()];
        KeyDowns = [.. sorted.OfType<KeyDownEvent>()];
        KeyUps = [.. sorted.OfType<KeyUpEvent>()];
        Typed = [.. sorted.OfType<TextTypedEvent>()];
        Resolved = [.. sorted.OfType<TargetResolvedEvent>()];
        // Non-blocking statements at the same instant are emitted from concurrent tasks, so their log order is not
        // their script order; step ids ("s12", "s12#2") are assigned in script order and break the tie.
        Directives = [.. sorted.OfType<DirectiveEvent>().Select((d, i) => (d, i))
            .OrderBy(p => p.d.T).ThenBy(p => StepOrdinal(p.d.Step)).ThenBy(p => p.i).Select(p => p.d)];
        TrackUpdates = [.. sorted.OfType<TrackRectEvent>()];
        Warnings = [.. sorted.OfType<WarningEvent>()];
        StepVerbs = sorted.OfType<StepBeginEvent>().Where(s => s.Step is not null)
            .GroupBy(s => s.Step!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Verb, StringComparer.Ordinal);
        Scenes = BuildScenes(sorted, Duration);
    }

    public IReadOnlyList<TakeEvent> Events { get; }
    public double Duration { get; }
    public double[] MoveT { get; }
    public double[] MoveX { get; }
    public double[] MoveY { get; }
    public IReadOnlyList<PointerDownEvent> Downs { get; }
    public IReadOnlyList<PointerUpEvent> Ups { get; }
    public IReadOnlyList<KeyDownEvent> KeyDowns { get; }
    public IReadOnlyList<KeyUpEvent> KeyUps { get; }
    public IReadOnlyList<TextTypedEvent> Typed { get; }
    public IReadOnlyList<TargetResolvedEvent> Resolved { get; }
    public IReadOnlyList<DirectiveEvent> Directives { get; }
    public IReadOnlyList<TrackRectEvent> TrackUpdates { get; }
    public IReadOnlyList<WarningEvent> Warnings { get; }
    public IReadOnlyDictionary<string, string> StepVerbs { get; }
    public IReadOnlyList<SceneSpan> Scenes { get; }

    /// <summary>The scene containing <paramref name="t"/> (the later one at a boundary), or null outside every scene.</summary>
    public SceneSpan? SceneAt(double t)
    {
        SceneSpan? found = null;
        foreach (var s in Scenes)
        {
            if (t >= s.Start - 1e-9 && t <= s.End + 1e-9) found = s;
        }
        return found;
    }

    /// <summary>Index of the last element with time &lt;= <paramref name="t"/>, or -1.</summary>
    public static int LastAtOrBefore<T>(IReadOnlyList<T> items, Func<T, double> time, double t)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(time);
        int lo = 0, hi = items.Count - 1, best = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            if (time(items[mid]) <= t)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return best;
    }

    /// <summary>Index of the last sample with time &lt;= <paramref name="t"/>, or -1.</summary>
    public static int LastAtOrBefore(double[] times, double t)
    {
        ArgumentNullException.ThrowIfNull(times);
        var i = Array.BinarySearch(times, t);
        if (i >= 0)
        {
            while (i + 1 < times.Length && times[i + 1] <= t) i++;
            return i;
        }
        return ~i - 1;
    }

    /// <summary>The plan position of a step id like <c>s12</c> (or <c>s12#2</c>); unknown shapes sort last.</summary>
    public static long StepOrdinal(string? step)
    {
        if (step is null || step.Length < 2 || step[0] != 's') return long.MaxValue;
        var end = step.IndexOf('#', StringComparison.Ordinal);
        var digits = end < 0 ? step[1..] : step[1..end];
        return long.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : long.MaxValue;
    }

    static List<SceneSpan> BuildScenes(IReadOnlyList<TakeEvent> all, double end)
    {
        var list = new List<SceneSpan>();
        SceneBeginEvent? current = null;
        foreach (var e in all)
        {
            if (e is SceneBeginEvent begin)
            {
                if (current is not null) list.Add(new SceneSpan(current.Name, current.Index, current.T, begin.T, current.Hidden));
                current = begin;
            }
            else if (e is SceneEndEvent stop && current is not null && current.Index == stop.Index)
            {
                list.Add(new SceneSpan(current.Name, current.Index, current.T, stop.T, current.Hidden));
                current = null;
            }
        }
        if (current is not null) list.Add(new SceneSpan(current.Name, current.Index, current.T, end, current.Hidden));
        return list;
    }
}

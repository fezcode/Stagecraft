using System.Text.Json;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Timeline.Queries;

public sealed record SceneSpan(string Name, int Index, double Start, double End, bool Hidden);

public sealed record DirectiveSlice(DirectiveEvent Event, double Start, double End);

/// <summary>Indexed timeline queries over a take's event log: <c>CursorAt(t)</c>, <c>ActiveDirectives(t)</c>, <c>Scenes()</c> (spec 02 §6.3).</summary>
public sealed class TakeTimeline
{
    readonly IReadOnlyList<TakeEvent> events;
    readonly List<PointerMoveEvent> moves;
    readonly List<SceneSpan> scenes;
    readonly List<DirectiveSlice> directives;
    readonly double takeEnd;

    public TakeTimeline(IEnumerable<TakeEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        this.events = [.. events.OrderBy(e => e.T)];
        moves = [.. this.events.OfType<PointerMoveEvent>()];
        takeEnd = this.events.LastOrDefault()?.T ?? 0.0;
        scenes = BuildScenes(this.events, takeEnd);
        directives = BuildDirectiveSlices(this.events, scenes, takeEnd);
    }

    public IReadOnlyList<TakeEvent> Events => events;

    public IReadOnlyList<SceneSpan> Scenes() => scenes;

    /// <summary>Returns the capture-space cursor position at <paramref name="t"/>, interpolating between samples.</summary>
    public FractionalPoint? CursorAt(double t)
    {
        if (moves.Count == 0) return null;
        if (t <= moves[0].T) return new FractionalPoint(moves[0].X, moves[0].Y);
        if (t >= moves[^1].T) return new FractionalPoint(moves[^1].X, moves[^1].Y);

        var lo = 0;
        var hi = moves.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var mt = moves[mid].T;
            if (mt < t) lo = mid + 1;
            else if (mt > t) hi = mid - 1;
            else return new FractionalPoint(moves[mid].X, moves[mid].Y);
        }

        var prev = moves[Math.Max(0, lo - 1)];
        var next = moves[Math.Min(moves.Count - 1, lo)];
        var dt = next.T - prev.T;
        if (dt <= 1e-9) return new FractionalPoint(next.X, next.Y);
        var u = Math.Clamp((t - prev.T) / dt, 0.0, 1.0);
        return new FractionalPoint(
            prev.X + (next.X - prev.X) * u,
            prev.Y + (next.Y - prev.Y) * u);
    }

    /// <summary>Returns all directives active at time <paramref name="t"/> (start &lt;= t &lt; end, or instant directives at exact t).</summary>
    public IReadOnlyList<DirectiveSlice> ActiveDirectives(double t)
    {
        var result = new List<DirectiveSlice>();
        foreach (var slice in directives)
        {
            if (slice.End > slice.Start)
            {
                if (t >= slice.Start && t < slice.End) result.Add(slice);
            }
            else if (Math.Abs(t - slice.Start) < 1e-9)
            {
                result.Add(slice);
            }
        }
        return result;
    }

    static List<SceneSpan> BuildScenes(IReadOnlyList<TakeEvent> all, double fallbackEnd)
    {
        var list = new List<SceneSpan>();
        SceneBeginEvent? current = null;
        foreach (var e in all)
        {
            if (e is SceneBeginEvent begin)
            {
                if (current is not null)
                {
                    list.Add(new SceneSpan(current.Name, current.Index, current.T, begin.T, current.Hidden));
                }
                current = begin;
            }
            else if (e is SceneEndEvent end && current is not null && current.Index == end.Index)
            {
                list.Add(new SceneSpan(current.Name, current.Index, current.T, end.T, current.Hidden));
                current = null;
            }
        }
        if (current is not null)
        {
            list.Add(new SceneSpan(current.Name, current.Index, current.T, fallbackEnd, current.Hidden));
        }
        return list;
    }

    static List<DirectiveSlice> BuildDirectiveSlices(IReadOnlyList<TakeEvent> all, List<SceneSpan> scenes, double takeEnd)
    {
        var raw = all.OfType<DirectiveEvent>().ToList();
        var slices = new List<DirectiveSlice>(raw.Count);
        var effectiveTakeEnd = Math.Max(takeEnd, raw.Count > 0 ? raw[^1].T + 1e-3 : 0);

        for (var i = 0; i < raw.Count; i++)
        {
            var d = raw[i];
            var scene = scenes.FirstOrDefault(s => d.T >= s.Start && d.T <= s.End);
            var sceneEnd = scene?.End ?? effectiveTakeEnd;

            // Toggle-off directives do not start an active slice of their own
            if (d.Name is "follow off" or "cursor show") continue;
            if (d.Name == "keycast" && TryBoolArg(d.Args, "enabled") == false) continue;

            double end;
            if (d.Duration is { } dur && dur > 0)
            {
                end = d.T + dur;
            }
            else if (TryDoubleArg(d.Args, "until") is { } untilSec)
            {
                var fromTake = TryBoolArg(d.Args, "untilFromTake") ?? false;
                end = fromTake ? untilSec : (scene?.Start ?? 0.0) + untilSec;
            }
            else if (TryStringArg(d.Args, "scope") is { } scope)
            {
                end = scope == "take" ? effectiveTakeEnd : sceneEnd;
            }
            else if (d.Name is "blur" or "redact")
            {
                end = sceneEnd;
            }
            else if (d.Name == "follow cursor")
            {
                var off = raw.Skip(i + 1).FirstOrDefault(x => x.Name == "follow off");
                end = off?.T ?? effectiveTakeEnd;
            }
            else if (d.Name == "keycast")
            {
                var next = raw.Skip(i + 1).FirstOrDefault(x => x.Name == "keycast");
                end = next?.T ?? effectiveTakeEnd;
            }
            else if (d.Name == "cursor hide")
            {
                var show = raw.Skip(i + 1).FirstOrDefault(x => x.Name is "cursor show" or "cursor");
                end = show?.T ?? effectiveTakeEnd;
            }
            else if (d.Name == "cursor")
            {
                var nextCursor = raw.Skip(i + 1).FirstOrDefault(x => x.Name == "cursor");
                end = nextCursor?.T ?? effectiveTakeEnd;
            }
            else
            {
                end = d.T;
            }

            slices.Add(new DirectiveSlice(d, d.T, end));
        }

        return slices;
    }

    static string? TryStringArg(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    static bool? TryBoolArg(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    static double? TryDoubleArg(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v) ? v : null;
}

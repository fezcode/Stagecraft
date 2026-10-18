using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Registry;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Queries;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Studio.Workspace;

public enum TimelineTrack { Scenes, Actions, Effects, Input }

/// <summary>A block (or, when Start == End, a mark) on one track; <see cref="Line"/> is its source line, 0 if none.</summary>
public sealed record TimelineBlock(TimelineTrack Track, string Title, double Start, double End, int Line);

/// <summary>
/// What the timeline shows: the plan's estimated schedule, replaced by real times when a take of the script exists
/// (step and scene events carry their source line, so blocks still lead back to the script).
/// </summary>
public sealed record TimelineModel(IReadOnlyList<TimelineBlock> Blocks, double Duration, bool Measured)
{
    public static TimelineModel Empty { get; } = new([], 0, false);

    public static TimelineModel FromPlan(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var blocks = new List<TimelineBlock>();
        foreach (var node in plan.Walk())
        {
            if (node.Statement is not { } s || node.Hidden) continue;
            var start = node.Start.Lo;
            var end = Math.Max(node.End.Lo, start);
            if (node.Kind == PlanNodeKind.Scene)
            {
                blocks.Add(new TimelineBlock(TimelineTrack.Scenes, s.Values.GetOrDefault<Stagecraft.Lang.Syntax.StringLiteral>("name")?.Display ?? "Scene", start, end, s.Span.Start.Line));
            }
            else if (node.Kind == PlanNodeKind.Action && s.Spec.Kind is StatementKind.Live or StatementKind.Render)
            {
                var track = s.Spec.Kind == StatementKind.Render ? TimelineTrack.Effects : TimelineTrack.Actions;
                blocks.Add(new TimelineBlock(track, s.Label ?? s.Verb, start, end, s.Span.Start.Line));
            }
        }
        return new TimelineModel(blocks, Math.Max(plan.Duration.Lo, blocks.Count == 0 ? 0 : blocks.Max(b => b.End)), false);
    }

    /// <summary>Real times from a take's event log. Unreadable logs fall back to the plan.</summary>
    public static TimelineModel FromTake(string eventsPath, Plan plan)
    {
        IReadOnlyList<TakeEvent> events;
        try
        {
            events = EventLogReader.ReadFile(eventsPath);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return FromPlan(plan);
        }
        return FromEvents(events);
    }

    public static TimelineModel FromEvents(IReadOnlyList<TakeEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var timeline = new TakeTimeline(events);
        var blocks = new List<TimelineBlock>();
        var sceneLines = events.OfType<SceneBeginEvent>().ToDictionary(e => e.Index, e => LineOf(e.Src));
        foreach (var scene in timeline.Scenes())
        {
            if (!scene.Hidden) blocks.Add(new TimelineBlock(TimelineTrack.Scenes, scene.Name, scene.Start, scene.End, sceneLines.GetValueOrDefault(scene.Index)));
        }
        var open = new Dictionary<string, StepBeginEvent>(StringComparer.Ordinal);
        foreach (var e in events)
        {
            switch (e)
            {
                case StepBeginEvent begin when begin.Step is { } id:
                    open[id] = begin;
                    break;
                case StepEndEvent end when end.Step is { } id && open.Remove(id, out var begin):
                    blocks.Add(new TimelineBlock(TimelineTrack.Actions, begin.Label ?? begin.Verb, begin.T, Math.Max(end.T, begin.T), LineOf(begin.Src)));
                    break;
                case DirectiveEvent d:
                    blocks.Add(new TimelineBlock(TimelineTrack.Effects, d.Name, d.T, d.T + (d.Duration ?? 0), LineOf(d.Src)));
                    break;
                case PointerDownEvent down:
                    blocks.Add(new TimelineBlock(TimelineTrack.Input, "click", down.T, down.T, LineOf(down.Src)));
                    break;
                case TextTypedEvent typed:
                    blocks.Add(new TimelineBlock(TimelineTrack.Input, "type", typed.T, typed.T, LineOf(typed.Src)));
                    break;
            }
        }
        var duration = events.OfType<TakeEndEvent>().Select(e => e.T).DefaultIfEmpty(blocks.Count == 0 ? 0 : blocks.Max(b => b.End)).Last();
        return new TimelineModel(blocks, duration, true);
    }

    /// <summary>The innermost block on a track that covers <paramref name="t"/>, else the nearest mark within <paramref name="slop"/>.</summary>
    public TimelineBlock? Hit(TimelineTrack track, double t, double slop)
    {
        var onTrack = Blocks.Where(b => b.Track == track).ToList();
        var covering = onTrack.Where(b => b.End > b.Start && t >= b.Start && t <= b.End).OrderBy(b => b.End - b.Start).FirstOrDefault();
        return covering ?? onTrack.Where(b => Math.Abs(b.Start - t) <= slop).OrderBy(b => Math.Abs(b.Start - t)).FirstOrDefault();
    }

    /// <summary>The action running at <paramref name="t"/> (used to follow the playhead in the script).</summary>
    public TimelineBlock? ActionAt(double t) =>
        Blocks.Where(b => b.Track == TimelineTrack.Actions && t >= b.Start && t <= Math.Max(b.End, b.Start + 0.05)).OrderBy(b => b.End - b.Start).FirstOrDefault();

    static int LineOf(string? src) =>
        src is not null && int.TryParse(src.AsSpan(0, src.IndexOf(':') is var i and >= 0 ? i : src.Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var line) ? line : 0;
}

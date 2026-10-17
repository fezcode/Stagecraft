using System.Text.Json;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Timeline;

public enum EdlSegmentKind
{
    LiveFootage,
    InsertedSlide,
}

public sealed record EdlSegment(
    EdlSegmentKind Kind,
    double OutputStart,
    double OutputEnd,
    double SourceStart,
    double SourceEnd,
    double SpeedMultiplier = 1.0,
    DirectiveEvent? SlideDirective = null,
    string? SceneName = null,
    string? TransitionInName = null,
    double TransitionInDuration = 0.0);

public sealed record ChapterMark(string Title, double OutputTimeSeconds);

public sealed record EdlSample(
    EdlSegment Segment,
    double SourceTimeSeconds,
    bool HideCursor,
    EdlSegment? IncomingTransitionFrom = null,
    string? TransitionKind = null,
    double TransitionProgress = 0.0);

/// <summary>
/// Edit Decision List (spec 03 §2): maps output render time <c>u</c> to source take time <c>t</c>,
/// applying <c>cut</c>, <c>speed-ramp</c>, inserted <c>slide</c> blocks (which freeze source time and hide the cursor),
/// scene transitions, and chapter marks.
/// </summary>
public sealed class EdlTimeline
{
    readonly List<EdlSegment> segments;
    readonly List<ChapterMark> chapters;

    public EdlTimeline(
        IReadOnlyList<TakeEvent> events,
        double rawTakeDuration,
        string defaultTransition = "fade",
        double defaultTransitionDuration = 0.0,
        string? onlySceneName = null,
        double? trimFrom = null,
        double? trimTo = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        (segments, chapters) = Build(events, Math.Max(0.1, rawTakeDuration), defaultTransition, defaultTransitionDuration, onlySceneName, trimFrom, trimTo);
        TotalOutputDuration = segments.Count > 0 ? segments[^1].OutputEnd : Math.Max(0.1, rawTakeDuration);
    }

    public IReadOnlyList<EdlSegment> Segments => segments;
    public IReadOnlyList<ChapterMark> Chapters => chapters;
    public double TotalOutputDuration { get; }

    public EdlSample SampleAtOutputTime(double outputTime)
    {
        if (segments.Count == 0)
        {
            var dummy = new EdlSegment(EdlSegmentKind.LiveFootage, 0, 1, 0, 1);
            return new EdlSample(dummy, Math.Max(0, outputTime), false);
        }

        var u = Math.Clamp(outputTime, 0.0, TotalOutputDuration);
        var idx = segments.FindIndex(s => u >= s.OutputStart && u <= s.OutputEnd + 1e-9);
        if (idx < 0) idx = segments.Count - 1;

        var seg = segments[idx];
        var segDur = Math.Max(1e-6, seg.OutputEnd - seg.OutputStart);
        var localP = Math.Clamp((u - seg.OutputStart) / segDur, 0.0, 1.0);
        var sourceT = seg.Kind == EdlSegmentKind.InsertedSlide
            ? seg.SourceStart
            : seg.SourceStart + (seg.SourceEnd - seg.SourceStart) * localP;

        if (idx > 0 &&
            seg.TransitionInDuration > 1e-3 &&
            !string.IsNullOrEmpty(seg.TransitionInName) &&
            !string.Equals(seg.TransitionInName, "cut", StringComparison.OrdinalIgnoreCase) &&
            (u - seg.OutputStart) < seg.TransitionInDuration)
        {
            var prev = segments[idx - 1];
            var tp = Math.Clamp((u - seg.OutputStart) / seg.TransitionInDuration, 0.0, 1.0);
            return new EdlSample(
                seg,
                sourceT,
                HideCursor: seg.Kind == EdlSegmentKind.InsertedSlide,
                IncomingTransitionFrom: prev,
                TransitionKind: seg.TransitionInName,
                TransitionProgress: tp);
        }

        return new EdlSample(
            seg,
            sourceT,
            HideCursor: seg.Kind == EdlSegmentKind.InsertedSlide);
    }

    static (List<EdlSegment> Segments, List<ChapterMark> Chapters) Build(
        IReadOnlyList<TakeEvent> events,
        double rawDuration,
        string defaultTransition,
        double defaultTransitionDuration,
        string? onlySceneName,
        double? trimFrom,
        double? trimTo)
    {
        var directives = events.OfType<DirectiveEvent>().OrderBy(d => d.T).ToList();
        var cuts = new List<(double Start, double End)>();
        var ramps = new List<(double Start, double End, double Speed)>();
        var insertedSlides = new List<(double AtSourceT, double Duration, DirectiveEvent Directive, string? Transition)>();
        var sceneTransitions = new Dictionary<double, (string Name, double Duration)>();

        foreach (var d in directives)
        {
            if (d.Name == "cut")
            {
                var cStart = TryDouble(d.Args, "from") ?? d.T;
                var cEnd = TryDouble(d.Args, "to") ?? (cStart + (d.Duration ?? TryDouble(d.Args, "duration") ?? 0.0));
                if (cEnd > cStart) cuts.Add((cStart, cEnd));
            }
            else if (d.Name == "speed-ramp")
            {
                var rStart = TryDouble(d.Args, "from") ?? d.T;
                var rEnd = TryDouble(d.Args, "to") ?? (rStart + (d.Duration ?? TryDouble(d.Args, "duration") ?? 1.0));
                var factor = TryDouble(d.Args, "speed") ?? TryDouble(d.Args, "factor") ?? 2.0;
                if (rEnd > rStart && factor > 0.05)
                {
                    ramps.Add((rStart, rEnd, factor));
                }
            }
            else if (d.Name == "slide")
            {
                var isOver = TryBool(d.Args, "over") ?? false;
                if (!isOver)
                {
                    var dur = Math.Max(0.5, d.Duration ?? 3.0);
                    var trans = TryString(d.Args, "transition");
                    insertedSlides.Add((d.T, dur, d, trans));
                }
            }
            else if (d.Name == "transition")
            {
                var kind = TryString(d.Args, "kind") ?? TryString(d.Args, "style") ?? defaultTransition;
                var dur = d.Duration ?? defaultTransitionDuration;
                sceneTransitions[Math.Round(d.T, 3)] = (kind, dur);
            }
        }

        var startT = trimFrom ?? 0.0;
        var endT = trimTo ?? rawDuration;

        // If --scene <name> is requested, restrict [startT, endT] to that scene
        if (!string.IsNullOrWhiteSpace(onlySceneName))
        {
            var begins = events.OfType<SceneBeginEvent>().ToList();
            var ends = events.OfType<SceneEndEvent>().ToList();
            var matchBegin = begins.FirstOrDefault(b => string.Equals(b.Name, onlySceneName, StringComparison.OrdinalIgnoreCase));
            if (matchBegin is not null)
            {
                startT = matchBegin.T;
                var matchEnd = ends.FirstOrDefault(e => e.Index == matchBegin.Index && e.T >= matchBegin.T);
                endT = matchEnd?.T ?? rawDuration;
            }
        }

        // Collect all split points in source time
        var splitPoints = new SortedSet<double> { startT, endT };
        foreach (var (cs, ce) in cuts)
        {
            if (cs > startT && cs < endT) splitPoints.Add(cs);
            if (ce > startT && ce < endT) splitPoints.Add(ce);
        }
        foreach (var (rs, re, _) in ramps)
        {
            if (rs > startT && rs < endT) splitPoints.Add(rs);
            if (re > startT && re < endT) splitPoints.Add(re);
        }
        foreach (var sb in events.OfType<SceneBeginEvent>())
        {
            if (sb.T > startT && sb.T < endT) splitPoints.Add(sb.T);
        }
        foreach (var sl in insertedSlides)
        {
            if (sl.AtSourceT >= startT && sl.AtSourceT <= endT) splitPoints.Add(sl.AtSourceT);
        }

        var orderedPoints = splitPoints.ToList();
        var segments = new List<EdlSegment>();
        var outCursor = 0.0;

        for (var i = 0; i < orderedPoints.Count - 1; i++)
        {
            var s0 = orderedPoints[i];
            var s1 = orderedPoints[i + 1];

            // Emit any inserted slides anchored at s0 before the live interval
            foreach (var sl in insertedSlides.Where(x => Math.Abs(x.AtSourceT - s0) < 1e-6))
            {
                segments.Add(new EdlSegment(
                    EdlSegmentKind.InsertedSlide,
                    outCursor,
                    outCursor + sl.Duration,
                    s0,
                    s0,
                    SpeedMultiplier: 1.0,
                    SlideDirective: sl.Directive,
                    TransitionInName: sl.Transition ?? defaultTransition,
                    TransitionInDuration: sl.Transition is not null ? 0.35 : defaultTransitionDuration));
                outCursor += sl.Duration;
            }

            if (s1 - s0 <= 1e-6) continue;

            var mid = (s0 + s1) * 0.5;
            if (cuts.Any(c => mid >= c.Start && mid <= c.End))
            {
                // Cut interval is skipped in output time
                continue;
            }

            var ramp = ramps.FirstOrDefault(r => mid >= r.Start && mid <= r.End);
            var speed = ramp.Speed > 0 ? ramp.Speed : 1.0;
            var outDur = (s1 - s0) / speed;

            string? transName = null;
            var transDur = 0.0;
            if (segments.Count > 0)
            {
                var matchingTrans = sceneTransitions.FirstOrDefault(kv => Math.Abs(kv.Key - s0) < 0.05);
                if (matchingTrans.Value.Name is not null)
                {
                    transName = matchingTrans.Value.Name;
                    transDur = matchingTrans.Value.Duration;
                }
                else if (events.OfType<SceneBeginEvent>().Any(sb => Math.Abs(sb.T - s0) < 1e-4) && defaultTransitionDuration > 0)
                {
                    transName = defaultTransition;
                    transDur = defaultTransitionDuration;
                }
            }

            segments.Add(new EdlSegment(
                EdlSegmentKind.LiveFootage,
                outCursor,
                outCursor + outDur,
                s0,
                s1,
                SpeedMultiplier: speed,
                TransitionInName: transName,
                TransitionInDuration: transDur));
            outCursor += outDur;
        }

        // Chapters from `chapter` directives or scene begins
        var chapters = new List<ChapterMark>();
        foreach (var d in directives.Where(d => d.Name == "chapter"))
        {
            var title = TryString(d.Args, "title") ?? TryString(d.Args, "text") ?? "Chapter";
            var mappedOut = MapSourceToOutputTime(segments, d.T);
            chapters.Add(new ChapterMark(title, mappedOut));
        }
        if (chapters.Count == 0)
        {
            foreach (var sb in events.OfType<SceneBeginEvent>().Where(s => !s.Hidden))
            {
                chapters.Add(new ChapterMark(sb.Name, MapSourceToOutputTime(segments, sb.T)));
            }
        }

        return (segments, chapters);
    }

    public static double MapSourceToOutputTime(IReadOnlyList<EdlSegment> segments, double sourceT)
    {
        foreach (var seg in segments)
        {
            if (seg.Kind == EdlSegmentKind.LiveFootage && sourceT >= seg.SourceStart - 1e-6 && sourceT <= seg.SourceEnd + 1e-6)
            {
                var span = Math.Max(1e-6, seg.SourceEnd - seg.SourceStart);
                var p = Math.Clamp((sourceT - seg.SourceStart) / span, 0.0, 1.0);
                return seg.OutputStart + (seg.OutputEnd - seg.OutputStart) * p;
            }
        }
        return segments.LastOrDefault()?.OutputEnd ?? sourceT;
    }

    static string? TryString(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    static double? TryDouble(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out var v) ? v : null;

    static bool? TryBool(IReadOnlyDictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;
}

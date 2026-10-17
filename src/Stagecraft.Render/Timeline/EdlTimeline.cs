using Stagecraft.Render.Directives;
using Stagecraft.Render.Timing;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Timeline;

public enum EdlSegmentKind
{
    LiveFootage,
    InsertedSlide,
}

/// <summary>A piece of the output: live footage (source range at a speed) or an inserted slide.</summary>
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
    double TransitionInDuration = 0.0)
{
    public int SceneIndex { get; init; } = -1;
    public string? TransitionInColor { get; init; }

    /// <summary>Source time shown at output time <paramref name="u"/> (live footage keeps playing past its end during an outgoing transition).</summary>
    public double SourceAt(double u) => Kind == EdlSegmentKind.InsertedSlide ? SourceStart : SourceStart + (u - OutputStart) * SpeedMultiplier;
}

/// <summary>What to draw at an output time: one segment, or two during a transition (the outgoing one still live).</summary>
public sealed record EdlSample(
    EdlSegment Segment,
    double SourceTimeSeconds,
    bool HideCursor,
    EdlSegment? IncomingTransitionFrom = null,
    string? TransitionKind = null,
    double TransitionProgress = 0.0)
{
    /// <summary>Source time of the outgoing segment during a transition.</summary>
    public double FromSourceTimeSeconds { get; init; }

    public string? TransitionColor { get; init; }
}

/// <summary>
/// Edit decision list (spec 03 §2, spec 01 §4): maps output time to source time. Hidden scenes, <c>cut</c>s and the idle
/// footage recorded while an inserted slide was shown are removed; <c>speed-ramp</c>s change the playback rate;
/// inserted slides become their own segments; transitions overlap two segments, the outgoing one still playing.
/// Chapters come from scenes (unless <c>chapter off</c>) and <c>chapter</c> directives, the first at 00:00.
/// </summary>
public sealed class EdlTimeline
{
    readonly List<EdlSegment> segments = [];
    readonly List<ChapterMark> chapters = [];

    public EdlTimeline(
        TakeIndex index,
        TakeDirectives directives,
        ScriptInfo? script,
        string defaultTransition,
        double defaultTransitionDuration,
        string? onlySceneName = null,
        double? trimFrom = null,
        double? trimTo = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(directives);
        script ??= ScriptInfo.Empty;
        Build(index, directives, script, defaultTransition, defaultTransitionDuration, onlySceneName, trimFrom, trimTo);
        TotalOutputDuration = segments.Count > 0 ? segments.Max(s => s.OutputEnd) : 0.1;
        BuildChapters(index, directives, script);
        PosterOutputTime = PickPoster(index, directives);
    }

    /// <summary>Compatibility constructor: reads directives from the events.</summary>
    public EdlTimeline(IReadOnlyList<TakeEvent> events, double rawTakeDuration, string defaultTransition = "fade", double defaultTransitionDuration = 0.0,
        string? onlySceneName = null, double? trimFrom = null, double? trimTo = null)
        : this(new TakeIndex(events, rawTakeDuration), DirectiveReader.Read(events), null, defaultTransition, defaultTransitionDuration, onlySceneName, trimFrom, trimTo)
    {
    }

    public IReadOnlyList<EdlSegment> Segments => segments;
    public IReadOnlyList<ChapterMark> Chapters => chapters;
    public double TotalOutputDuration { get; }

    /// <summary>The <c>beat "poster"</c> frame, or the middle of the first visible scene.</summary>
    public double PosterOutputTime { get; }

    void Build(TakeIndex index, TakeDirectives d, ScriptInfo script, string defTransition, double defSeconds, string? onlyScene, double? from, double? to)
    {
        var start = Math.Max(0, from ?? 0);
        var end = Math.Min(index.Duration, to ?? index.Duration);
        if (!string.IsNullOrWhiteSpace(onlyScene))
        {
            var scene = index.Scenes.FirstOrDefault(s => string.Equals(s.Name, onlyScene, StringComparison.OrdinalIgnoreCase))
                        ?? throw new RenderException(RenderErrorKind.Settings,
                            $"No scene named '{onlyScene}'. Scenes: {string.Join(", ", index.Scenes.Select(s => s.Name))}");
            start = Math.Max(start, scene.Start);
            end = Math.Min(end, scene.End);
        }
        if (end <= start) throw new RenderException(RenderErrorKind.Settings, $"Nothing to render between {start:0.###} s and {end:0.###} s");

        // 1. Removed source ranges: hidden scenes, cuts, and the wait while each inserted slide was on screen.
        var removed = new List<(double S, double E)>();
        removed.AddRange(index.Scenes.Where(s => s.Hidden).Select(s => (s.Start, s.End)));
        removed.AddRange(d.Cuts.Select(c => (c.T, c.T + c.Duration)));
        var inserted = d.Slides.Where(s => !s.Over && s.T >= start - 1e-9 && s.T <= end + 1e-9).ToList();
        removed.AddRange(inserted.Select(s => (s.T, s.T + s.Duration)));

        // 2. Split points: scene starts, slides, speed-ramp edges.
        var points = new SortedSet<double> { start, end };
        void Add(double p)
        {
            if (p > start + 1e-6 && p < end - 1e-6) points.Add(p);
        }
        foreach (var s in index.Scenes) Add(s.Start);
        foreach (var (s, e) in removed)
        {
            Add(s);
            Add(e);
        }
        foreach (var r in d.SpeedRamps)
        {
            Add(r.T);
            Add(r.T + r.Duration);
        }

        // 3. Pieces in order (live ranges and slides), each with the transition into it.
        var pieces = new List<(EdlSegment Seg, double Length)>();
        var list = points.ToList();
        var lastScene = -2;
        var slideQueue = new Queue<SlideDirective>(inserted.OrderBy(s => s.T));
        string? pendingOutName = null;
        double pendingOutSeconds = 0;
        string? pendingOutColor = null;
        for (var i = 0; i < list.Count; i++)
        {
            var s0 = list[i];
            while (slideQueue.Count > 0 && slideQueue.Peek().T <= s0 + 1e-6)
            {
                var slide = slideQueue.Dequeue();
                var (name, seconds, color) = Resolve(slide.Transition, defTransition, defSeconds);
                pieces.Add((new EdlSegment(EdlSegmentKind.InsertedSlide, 0, 0, slide.T, slide.T, 1, slide.Event, SceneAt(index, slide.T)?.Name, name, seconds)
                {
                    SceneIndex = SceneAt(index, slide.T)?.Index ?? -1,
                    TransitionInColor = color,
                }, slide.Duration));
                (pendingOutName, pendingOutSeconds, pendingOutColor) = (name, seconds, color);
            }
            if (i == list.Count - 1) break;
            var s1 = list[i + 1];
            var mid = (s0 + s1) / 2;
            if (s1 - s0 <= 1e-6 || removed.Any(r => mid > r.S && mid < r.E)) continue;

            var speed = d.SpeedRamps.LastOrDefault(r => mid > r.T && mid < r.T + r.Duration)?.Factor ?? 1.0;
            var scene = SceneAt(index, mid);
            var sceneIndex = scene?.Index ?? -1;
            string? inName = null;
            double inSeconds = 0;
            string? inColor = null;
            if (pendingOutName is not null)
            {
                (inName, inSeconds, inColor) = (pendingOutName, pendingOutSeconds, pendingOutColor);
                pendingOutName = null;
            }
            else if (sceneIndex != lastScene && pieces.Count > 0)
            {
                var explicitTransition = d.Transitions.FirstOrDefault(t => scene is not null && t.T >= scene.Start - 1e-6 && t.T <= scene.End)?.Value
                                         ?? script.Scenes.GetValueOrDefault(sceneIndex)?.Transition;
                (inName, inSeconds, inColor) = Resolve(explicitTransition, defTransition, defSeconds);
            }
            lastScene = sceneIndex;
            pieces.Add((new EdlSegment(EdlSegmentKind.LiveFootage, 0, 0, s0, s1, speed, null, scene?.Name, inName, inSeconds)
            {
                SceneIndex = sceneIndex,
                TransitionInColor = inColor,
            }, (s1 - s0) / speed));
        }

        // 4. Output times: a transition overlaps the end of the previous piece with the start of the next.
        var cursor = 0.0;
        for (var i = 0; i < pieces.Count; i++)
        {
            var (seg, length) = pieces[i];
            var overlap = 0.0;
            if (i > 0 && seg.TransitionInName is { } n && n != "cut" && seg.TransitionInDuration > 1e-3)
            {
                overlap = Math.Min(seg.TransitionInDuration, Math.Min(pieces[i - 1].Length, length) * 0.5);
            }
            var outStart = Math.Max(0, cursor - overlap);
            var placed = seg with
            {
                OutputStart = outStart,
                OutputEnd = outStart + length,
                TransitionInDuration = overlap,
                TransitionInName = overlap > 0 ? seg.TransitionInName : null,
            };
            if (placed.Kind == EdlSegmentKind.LiveFootage) placed = placed with { SourceEnd = seg.SourceEnd };
            segments.Add(placed);
            cursor = outStart + length;
        }
    }

    static (string? Name, double Seconds, string? Color) Resolve(TransitionValue? value, string defName, double defSeconds)
    {
        if (value is null) return (defName, defSeconds, null);
        return (value.Name, value.Seconds ?? (value.Name == "cut" ? 0 : Math.Max(defSeconds, 0.4)), value.Color);
    }

    static Stagecraft.Timeline.Queries.SceneSpan? SceneAt(TakeIndex index, double t) =>
        index.Scenes.LastOrDefault(s => t >= s.Start - 1e-9 && t < s.End + 1e-9);

    public EdlSample SampleAtOutputTime(double outputTime)
    {
        if (segments.Count == 0) return new EdlSample(new EdlSegment(EdlSegmentKind.LiveFootage, 0, 1, 0, 1), Math.Max(0, outputTime), false);
        var u = Math.Clamp(outputTime, 0, TotalOutputDuration - 1e-9);
        var idx = segments.FindLastIndex(s => u >= s.OutputStart - 1e-9);
        if (idx < 0) idx = 0;
        var seg = segments[idx];
        var sample = new EdlSample(seg, seg.SourceAt(u), seg.Kind == EdlSegmentKind.InsertedSlide);
        if (idx > 0 && seg.TransitionInName is { } name && u < seg.OutputStart + seg.TransitionInDuration)
        {
            var prev = segments[idx - 1];
            var p = Math.Clamp((u - seg.OutputStart) / seg.TransitionInDuration, 0, 1);
            return sample with
            {
                IncomingTransitionFrom = prev,
                TransitionKind = name,
                TransitionProgress = p,
                FromSourceTimeSeconds = prev.SourceAt(u),
                TransitionColor = seg.TransitionInColor,
            };
        }
        return sample;
    }

    /// <summary>Output time of a source time (the live segment that shows it), or null when it was cut.</summary>
    public double? SourceToOutput(double sourceT)
    {
        foreach (var s in segments)
        {
            if (s.Kind == EdlSegmentKind.LiveFootage && sourceT >= s.SourceStart - 1e-6 && sourceT <= s.SourceEnd + 1e-6)
            {
                return s.OutputStart + (sourceT - s.SourceStart) / s.SpeedMultiplier;
            }
        }
        return null;
    }

    /// <summary>Kept for compatibility: maps through the given segments (cut times map to the end).</summary>
    public static double MapSourceToOutputTime(IReadOnlyList<EdlSegment> segments, double sourceT)
    {
        ArgumentNullException.ThrowIfNull(segments);
        foreach (var s in segments)
        {
            if (s.Kind == EdlSegmentKind.LiveFootage && sourceT >= s.SourceStart - 1e-6 && sourceT <= s.SourceEnd + 1e-6)
            {
                return s.OutputStart + (sourceT - s.SourceStart) / s.SpeedMultiplier;
            }
        }
        return segments.LastOrDefault()?.OutputEnd ?? sourceT;
    }

    void BuildChapters(TakeIndex index, TakeDirectives d, ScriptInfo script)
    {
        var marks = new List<(double T, string Title, bool Explicit)>();
        foreach (var scene in index.Scenes.Where(s => !s.Hidden && script.Scenes.GetValueOrDefault(s.Index)?.Chapter != false))
        {
            var first = segments.FirstOrDefault(s => s.SceneIndex == scene.Index);
            if (first is not null) marks.Add((first.OutputStart + first.TransitionInDuration / 2, scene.Name, false));
        }
        foreach (var c in d.Chapters)
        {
            if (SourceToOutput(c.T) is { } at) marks.Add((at, c.Name, true));
        }
        marks.Sort((a, b) => a.T.CompareTo(b.T));
        foreach (var m in marks)
        {
            if (chapters.Count > 0 && Math.Abs(chapters[^1].OutputTimeSeconds - m.T) < 0.5)
            {
                if (m.Explicit) chapters[^1] = new ChapterMark(m.Title, chapters[^1].OutputTimeSeconds);
                continue;
            }
            chapters.Add(new ChapterMark(m.Title, Math.Round(m.T, 3)));
        }
        if (chapters.Count > 0 && chapters[0].OutputTimeSeconds > 0) chapters[0] = chapters[0] with { OutputTimeSeconds = 0 };
    }

    double PickPoster(TakeIndex index, TakeDirectives d)
    {
        foreach (var beat in d.Beats.Where(b => b.Name == "poster"))
        {
            if (SourceToOutput(beat.T) is { } at) return at;
        }
        var live = segments.FirstOrDefault(s => s.Kind == EdlSegmentKind.LiveFootage);
        if (live is null) return TotalOutputDuration / 2;
        var sceneSegs = segments.Where(s => s.Kind == EdlSegmentKind.LiveFootage && s.SceneIndex == live.SceneIndex).ToList();
        return (sceneSegs[0].OutputStart + sceneSegs[^1].OutputEnd) / 2;
    }
}

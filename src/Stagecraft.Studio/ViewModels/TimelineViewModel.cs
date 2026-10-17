using System.Globalization;
using System.Text.RegularExpressions;
using Stagecraft.Lang.Binding;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;
using Stagecraft.Lang.Registry;
using Stagecraft.Render.Camera;
using Stagecraft.Render.Cursor;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Studio.ViewModels;

public sealed record TimelineBlockItem(
    string Id,
    string Track,
    string Verb,
    string Label,
    double StartSeconds,
    double EndSeconds,
    int SourceLine,
    bool CanEditOnTimeline);

/// <summary>
/// Multi-track timeline view model (spec 05 §4.4):
/// derives tracks from the take's event log + bound script, supports write-back editing of render directives into the <c>.stage</c> script,
/// and detects when live actions in the script have drifted from the recorded take.
/// </summary>
public sealed partial class TimelineViewModel : ObservableObject
{
    readonly EditorViewModel editor;
    IReadOnlyList<TakeEvent> takeEvents = [];
    IReadOnlyList<string> recordedLiveSignatures = [];
    IReadOnlyList<TimelineBlockItem> blocks = [];
    IReadOnlyList<double> cursorSpeedSparkline = [];
    IReadOnlyList<double> cameraZoomCurve = [];
    double durationSeconds = 5.0;
    double playheadSeconds;
    bool hasLiveActionDrift;
    string liveActionDriftBanner = "";

    public TimelineViewModel(EditorViewModel editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        this.editor = editor;
        this.editor.TextChanged += (_, _) => RebuildFromEditorAndTake();
        RebuildFromEditorAndTake();
    }

    public IReadOnlyList<TimelineBlockItem> Blocks => blocks;
    public IReadOnlyList<double> CursorSpeedSparkline => cursorSpeedSparkline;
    public IReadOnlyList<double> CameraZoomCurve => cameraZoomCurve;

    public double DurationSeconds
    {
        get => durationSeconds;
        private set => SetProperty(ref durationSeconds, Math.Max(0.5, value));
    }

    public double PlayheadSeconds
    {
        get => playheadSeconds;
        set => SetProperty(ref playheadSeconds, Math.Clamp(value, 0.0, DurationSeconds));
    }

    public bool HasLiveActionDrift
    {
        get => hasLiveActionDrift;
        private set => SetProperty(ref hasLiveActionDrift, value);
    }

    public string LiveActionDriftBanner
    {
        get => liveActionDriftBanner;
        private set => SetProperty(ref liveActionDriftBanner, value);
    }

    public void LoadTakeEvents(IReadOnlyList<TakeEvent> events, double takeDurationSeconds)
    {
        ArgumentNullException.ThrowIfNull(events);
        takeEvents = events;
        recordedLiveSignatures = ExtractLiveSignaturesFromTake(events);
        DurationSeconds = Math.Max(0.5, takeDurationSeconds);
        RebuildFromEditorAndTake();
    }

    public void RebuildFromEditorAndTake()
    {
        var items = new List<TimelineBlockItem>();
        var plan = editor.LastPlan;
        if (plan is not null)
        {
            CollectPlanBlocks(plan.Root, items);
            if (takeEvents.Count == 0 && plan.Root.End.Hi > 0)
            {
                DurationSeconds = Math.Max(1.0, plan.Root.End.Hi);
            }
        }

        foreach (var kc in takeEvents.OfType<KeyDownEvent>().Where(k => !string.IsNullOrEmpty(k.Chord)))
        {
            items.Add(new TimelineBlockItem(
                $"kc-{kc.T:0.000}",
                "keycast",
                "keys",
                kc.Display,
                kc.T,
                kc.T + 1.4,
                0,
                CanEditOnTimeline: false));
        }

        blocks = items;

        // Build cursor speed sparkline and camera zoom curve (40 samples across duration)
        const int sampleCount = 40;
        var speeds = new double[sampleCount];
        var zooms = new double[sampleCount];
        if (takeEvents.Count > 0)
        {
            var curTrack = new CursorTrack(takeEvents, 1920, 1080, DurationSeconds);
            var camSim = new CameraSimulator(takeEvents, curTrack, 1920, 1080, DurationSeconds);
            for (var i = 0; i < sampleCount; i++)
            {
                var t = (i / (double)(sampleCount - 1)) * DurationSeconds;
                speeds[i] = Math.Round(curTrack.SampleAt(t).SpeedPxPerSec, 1);
                zooms[i] = Math.Round(camSim.SampleAt(t).Scale, 3);
            }
        }
        else
        {
            Array.Fill(zooms, 1.0);
        }
        cursorSpeedSparkline = speeds;
        cameraZoomCurve = zooms;

        // Check if live actions in the current script differ from the recorded take (spec 05 §4.4)
        if (recordedLiveSignatures.Count > 0 && editor.LastCheckResult is { } chk)
        {
            var scriptLive = ExtractLiveSignaturesFromScript(chk.Script);
            var drifted = !scriptLive.SequenceEqual(recordedLiveSignatures, StringComparer.Ordinal);
            HasLiveActionDrift = drifted;
            LiveActionDriftBanner = drifted
                ? "script changed since this take: live actions differ — re-record to apply"
                : "";
        }
        else
        {
            HasLiveActionDrift = false;
            LiveActionDriftBanner = "";
        }

        OnPropertyChanged(nameof(Blocks));
        OnPropertyChanged(nameof(CursorSpeedSparkline));
        OnPropertyChanged(nameof(CameraZoomCurve));
    }

    /// <summary>
    /// Resizes a render directive on the timeline and writes the updated duration back into the <c>.stage</c> script (spec 05 §4.4).
    /// Returns <see langword="false"/> if the block is a read-only live action.
    /// </summary>
    public bool ResizeRenderDirective(string blockId, double newDurationSeconds)
    {
        var block = blocks.FirstOrDefault(b => b.Id == blockId);
        if (block is null || !block.CanEditOnTimeline || block.SourceLine <= 0)
        {
            return false;
        }

        var lines = editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var idx = block.SourceLine - 1;
        if (idx < 0 || idx >= lines.Length) return false;

        var formattedDur = FormatDurationToken(Math.Max(0.1, newDurationSeconds));
        var line = lines[idx];
        var match = DurationTokenRegex().Match(line);
        if (match.Success)
        {
            lines[idx] = string.Concat(line.AsSpan(0, match.Index), formattedDur, line.AsSpan(match.Index + match.Length));
        }
        else
        {
            var braceIdx = line.IndexOf('{');
            if (braceIdx >= 0)
            {
                lines[idx] = line[..braceIdx].TrimEnd() + " " + formattedDur + " " + line[braceIdx..];
            }
            else
            {
                lines[idx] = line.TrimEnd() + " " + formattedDur;
            }
        }

        editor.Text = string.Join("\n", lines);
        return true;
    }

    /// <summary>
    /// Nudges/moves a render directive's start time on the timeline and writes <c>at &lt;time&gt;</c> back into the <c>.stage</c> script (spec 05 §4.4).
    /// Returns <see langword="false"/> if the block is a read-only live action.
    /// </summary>
    public bool MoveRenderDirective(string blockId, double newStartSeconds)
    {
        var block = blocks.FirstOrDefault(b => b.Id == blockId);
        if (block is null || !block.CanEditOnTimeline || block.SourceLine <= 0)
        {
            return false;
        }

        var lines = editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var idx = block.SourceLine - 1;
        if (idx < 0 || idx >= lines.Length) return false;

        var formattedTime = FormatDurationToken(Math.Max(0.0, newStartSeconds));
        var line = lines[idx];
        var atMatch = AtPinRegex().Match(line);
        if (atMatch.Success)
        {
            lines[idx] = string.Concat(line.AsSpan(0, atMatch.Index), $"at {formattedTime}", line.AsSpan(atMatch.Index + atMatch.Length));
        }
        else
        {
            var braceIdx = line.IndexOf('{');
            if (braceIdx >= 0)
            {
                lines[idx] = line[..braceIdx].TrimEnd() + $" at {formattedTime} " + line[braceIdx..];
            }
            else
            {
                lines[idx] = line.TrimEnd() + $" at {formattedTime}";
            }
        }

        editor.Text = string.Join("\n", lines);
        return true;
    }

    static void CollectPlanBlocks(PlanNode node, List<TimelineBlockItem> output)
    {
        if (node.Statement is { } stmt)
        {
            var track = ClassifyTrack(stmt);
            var canEdit = stmt.Spec.Kind == StatementKind.Render;
            output.Add(new TimelineBlockItem(
                node.Id,
                track,
                stmt.Verb,
                stmt.ToString(),
                node.Start.Lo,
                Math.Max(node.Start.Lo + 0.1, node.End.Hi),
                stmt.Span.Start.Line,
                CanEditOnTimeline: canEdit));
        }

        foreach (var child in node.Children)
        {
            CollectPlanBlocks(child, output);
        }
    }

    static string ClassifyTrack(BoundStatement stmt)
    {
        if (stmt.Verb == "scene") return "scenes";
        if (stmt.Spec.Kind == StatementKind.Live) return "actions";
        return stmt.Verb switch
        {
            "zoom to" or "zoom by" or "zoom out" or "pan to" or "follow cursor" or "follow off" or "camera shake" => "camera",
            "caption" or "callout" or "title-card" or "chapter" => "captions",
            "slide" => "slides",
            "cursor" or "cursor hide" or "cursor show" => "cursor",
            _ => "effects",
        };
    }

    static List<string> ExtractLiveSignaturesFromTake(IReadOnlyList<TakeEvent> events) =>
        events.OfType<StepBeginEvent>()
            .Where(s => IsLiveVerb(s.Verb))
            .Select(s => s.Verb)
            .ToList();

    static List<string> ExtractLiveSignaturesFromScript(BoundScript script)
    {
        var list = new List<string>();
        foreach (var scene in script.Scenes)
        {
            CollectLiveVerbs(scene.Children, list);
        }
        return list;
    }

    static void CollectLiveVerbs(IReadOnlyList<BoundStatement> statements, List<string> output)
    {
        foreach (var s in statements)
        {
            if (s.Spec.Kind == StatementKind.Live)
            {
                output.Add(s.Verb);
            }
            if (s.Children.Count > 0)
            {
                CollectLiveVerbs(s.Children, output);
            }
        }
    }

    static bool IsLiveVerb(string verb) =>
        verb is "click" or "double-click" or "right-click" or "middle-click" or "move" or "hover" or "drag" or "scroll" or "type" or "keys" or "hold-key" or "wait" or "wait until";

    static string FormatDurationToken(double seconds)
    {
        if (Math.Abs(seconds * 1000.0 - Math.Round(seconds * 1000.0)) < 1e-3 && seconds < 1.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Round(seconds * 1000.0)}ms");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{seconds:0.##}s");
    }

    [GeneratedRegex(@"\b\d+(?:\.\d+)?(?:ms|s)\b")]
    private static partial Regex DurationTokenRegex();

    [GeneratedRegex(@"\bat\s+(?:take\s+)?\d+(?:\.\d+)?(?:ms|s)\b")]
    private static partial Regex AtPinRegex();
}

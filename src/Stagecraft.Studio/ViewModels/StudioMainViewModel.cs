using Stagecraft.Runner.Picker;
using Stagecraft.Runner.Resolution;
using Stagecraft.Studio.Project;
using Stagecraft.Timeline;

namespace Stagecraft.Studio.ViewModels;

public sealed record UiaTreeNodeItem(
    string Name,
    string ControlType,
    string? AutomationId,
    PixelRect Bounds,
    IReadOnlyList<UiaTreeNodeItem> Children);

public sealed record RenderQueueJobItem(
    string Id,
    string TakePath,
    string Preset,
    string Format,
    string OutputPath,
    string Status,
    double ProgressPercent);

public sealed record CommandPaletteItem(
    string Id,
    string Title,
    string Shortcut,
    Action Execute);

/// <summary>
/// Picker &amp; UIA tree browser view model (spec 05 §4.2):
/// proposes shortest unique selectors via <see cref="SelectorProposer"/>, toggles coordinate point mode (<c>Alt</c>),
/// and saves markers to <c>&lt;script&gt;.markers.stage</c> via <see cref="MarkersFileEditor"/>.
/// </summary>
public sealed class PickerViewModel : ObservableObject
{
    readonly EditorViewModel editor;
    bool isPointMode;
    string hoveredSelector = "";
    PixelRect? hoveredRect;
    IReadOnlyList<UiaTreeNodeItem> uiaTree = [];

    public PickerViewModel(EditorViewModel editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        this.editor = editor;
    }

    public bool IsPointMode
    {
        get => isPointMode;
        set => SetProperty(ref isPointMode, value);
    }

    public string HoveredSelector
    {
        get => hoveredSelector;
        private set => SetProperty(ref hoveredSelector, value);
    }

    public PixelRect? HoveredRect
    {
        get => hoveredRect;
        private set => SetProperty(ref hoveredRect, value);
    }

    public IReadOnlyList<UiaTreeNodeItem> UiaTree
    {
        get => uiaTree;
        set
        {
            if (SetProperty(ref uiaTree, value))
            {
                var names = new List<string>();
                CollectNames(value, names);
                editor.RegisterKnownUiaNames(names);
            }
        }
    }

    public string HoverElement(UiaElementNode target, UiaElementNode windowRoot, PixelPoint windowRelPoint)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(windowRoot);
        HoveredRect = target.Bounds;
        HoveredSelector = isPointMode
            ? $"({windowRelPoint.X}, {windowRelPoint.Y})"
            : SelectorProposer.ProposeSelector(target, windowRoot);
        return HoveredSelector;
    }

    public void InsertHoveredAtCaret()
    {
        if (!string.IsNullOrEmpty(hoveredSelector))
        {
            editor.InsertAtCaret(hoveredSelector);
        }
    }

    public void SaveMarker(string markerName, string selectorOrPointExpression)
    {
        var updated = MarkersFileEditor.UpsertMarkerInContent(editor.SidecarMarkersText, markerName, selectorOrPointExpression);
        editor.SidecarMarkersText = updated;
    }

    static void CollectNames(IReadOnlyList<UiaTreeNodeItem> nodes, List<string> output)
    {
        foreach (var n in nodes)
        {
            if (!string.IsNullOrWhiteSpace(n.Name)) output.Add(n.Name);
            if (n.Children.Count > 0) CollectNames(n.Children, output);
        }
    }
}

/// <summary>
/// Run controls view model (spec 05 §4.3, §5):
/// manages Dry-run, Rehearse, and Record state, panic key display, active statement highlighting,
/// and the self-capture monitor guard ensuring the Studio window is never inside a monitor/region capture.
/// </summary>
public sealed class RunControlsViewModel : ObservableObject
{
    readonly EditorViewModel editor;
    readonly TimelineViewModel timeline;
    double rehearseSpeed = 1.0;
    bool isRunning;
    string currentRunMode = "Idle";
    string panicKeyDisplay = "Ctrl+Alt+Pause";
    bool studioWindowInsideCaptureWarning;

    public RunControlsViewModel(EditorViewModel editor, TimelineViewModel timeline)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(timeline);
        this.editor = editor;
        this.timeline = timeline;
    }

    public double RehearseSpeed
    {
        get => rehearseSpeed;
        set => SetProperty(ref rehearseSpeed, Math.Clamp(value, 0.25, 8.0));
    }

    public bool IsRunning
    {
        get => isRunning;
        private set => SetProperty(ref isRunning, value);
    }

    public string CurrentRunMode
    {
        get => currentRunMode;
        private set => SetProperty(ref currentRunMode, value);
    }

    public string PanicKeyDisplay
    {
        get => panicKeyDisplay;
        set => SetProperty(ref panicKeyDisplay, value);
    }

    public bool StudioWindowInsideCaptureWarning
    {
        get => studioWindowInsideCaptureWarning;
        private set => SetProperty(ref studioWindowInsideCaptureWarning, value);
    }

    /// <summary>
    /// Checks whether the Studio window bounds intersect a monitor/region capture rectangle (spec 05 §5).
    /// </summary>
    public bool CheckStudioWindowInCaptureBounds(PixelRect studioWindowBounds, PixelRect captureBounds, string captureKind)
    {
        if (string.Equals(captureKind, "window", StringComparison.OrdinalIgnoreCase))
        {
            StudioWindowInsideCaptureWarning = false;
            return false;
        }

        var intersects = studioWindowBounds.X < captureBounds.Right &&
                         studioWindowBounds.Right > captureBounds.X &&
                         studioWindowBounds.Y < captureBounds.Bottom &&
                         studioWindowBounds.Bottom > captureBounds.Y;
        StudioWindowInsideCaptureWarning = intersects;
        return intersects;
    }

    public void SimulateRunProgress(string mode, int sourceLine, double playheadSeconds)
    {
        IsRunning = true;
        CurrentRunMode = mode;
        editor.HighlightedRunLine = sourceLine;
        timeline.PlayheadSeconds = playheadSeconds;
    }

    public void StopRun()
    {
        IsRunning = false;
        CurrentRunMode = "Idle";
        editor.HighlightedRunLine = null;
    }
}

/// <summary>
/// Render queue view model (spec 05 §4.6).
/// </summary>
public sealed class RenderQueueViewModel : ObservableObject
{
    readonly List<RenderQueueJobItem> jobs = [];

    public IReadOnlyList<RenderQueueJobItem> Jobs => jobs;

    public RenderQueueJobItem EnqueueJob(string takePath, string preset, string format, string outputPath)
    {
        var job = new RenderQueueJobItem(
            $"job-{jobs.Count + 1}",
            takePath,
            preset,
            format,
            outputPath,
            "Queued",
            0.0);
        jobs.Add(job);
        OnPropertyChanged(nameof(Jobs));
        return job;
    }

    public void UpdateJobStatus(string jobId, string status, double progressPercent)
    {
        var idx = jobs.FindIndex(j => j.Id == jobId);
        if (idx < 0) return;
        jobs[idx] = jobs[idx] with { Status = status, ProgressPercent = Math.Clamp(progressPercent, 0.0, 100.0) };
        OnPropertyChanged(nameof(Jobs));
    }
}

/// <summary>
/// Top-level coordinator view model for Stagecraft Studio (spec 05 §3–§5).
/// </summary>
public sealed class StudioMainViewModel : ObservableObject
{
    StudioProject project;
    TakeSummaryItem? selectedTake;
    IReadOnlyList<TakeSummaryItem> takes = [];

    public StudioMainViewModel(StudioProject? initialProject = null)
    {
        project = initialProject ?? new StudioProject(Directory.GetCurrentDirectory(), new StudioProjectConfig());
        Editor = new EditorViewModel();
        Timeline = new TimelineViewModel(Editor);
        Preview = new PreviewViewModel();
        Picker = new PickerViewModel(Editor);
        RunControls = new RunControlsViewModel(Editor, Timeline);
        RenderQueue = new RenderQueueViewModel();

        CommandPalette =
        [
            new CommandPaletteItem("fmt", "Format Document", "Shift+Alt+F", () => Editor.FormatDocument()),
            new CommandPaletteItem("rehearse", "Rehearse Script", "F5", () => RunControls.SimulateRunProgress("Rehearse", 1, 0.0)),
            new CommandPaletteItem("record", "Record Take", "Ctrl+F5", () => RunControls.SimulateRunProgress("Record", 1, 0.0)),
            new CommandPaletteItem("stop", "Stop Active Run", "Ctrl+Alt+Pause", () => RunControls.StopRun()),
            new CommandPaletteItem("toggle-safe", "Preview: Toggle Safe Areas", "Ctrl+G", () => Preview.ShowSafeAreas = !Preview.ShowSafeAreas),
        ];

        RefreshProjectFiles();
    }

    public StudioProject Project => project;
    public EditorViewModel Editor { get; }
    public TimelineViewModel Timeline { get; }
    public PreviewViewModel Preview { get; }
    public PickerViewModel Picker { get; }
    public RunControlsViewModel RunControls { get; }
    public RenderQueueViewModel RenderQueue { get; }
    public IReadOnlyList<CommandPaletteItem> CommandPalette { get; }

    public IReadOnlyList<TakeSummaryItem> Takes
    {
        get => takes;
        private set => SetProperty(ref takes, value);
    }

    public TakeSummaryItem? SelectedTake
    {
        get => selectedTake;
        set => SetProperty(ref selectedTake, value);
    }

    public void OpenProject(StudioProject newProject)
    {
        ArgumentNullException.ThrowIfNull(newProject);
        project = newProject;
        OnPropertyChanged(nameof(Project));
        RefreshProjectFiles();
    }

    public void RefreshProjectFiles()
    {
        var scripts = project.DiscoverStageScripts();
        if (scripts.Count > 0 && File.Exists(scripts[0]))
        {
            Editor.LoadFromDisk(scripts[0]);
        }
        else if (string.IsNullOrEmpty(Editor.Text))
        {
            Editor.Text = StudioProject.GetTemplateText("feature-demo");
        }

        Takes = project.DiscoverTakes();
        SelectedTake = Takes.FirstOrDefault();
    }
}

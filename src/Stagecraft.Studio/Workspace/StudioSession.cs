namespace Stagecraft.Studio.Workspace;

/// <summary>
/// The Studio's state: settings, the open project, the open script and its latest analysis, and the project's
/// takes. Views subscribe to <see cref="Changed"/>; analysis and file work happen off the UI thread.
/// </summary>
public sealed class StudioSession
{
    readonly ScriptAnalysis analysis = new(TimeSpan.FromMilliseconds(150));

    public StudioSession(StudioSettings settings, string? settingsPath = null)
    {
        Settings = settings;
        SettingsPath = settingsPath ?? StudioSettings.DefaultPath;
        analysis.Completed += snapshot =>
        {
            if (Document is not null && snapshot.Path == Document.Path)
            {
                Analysis = snapshot;
                AnalysisChanged?.Invoke(snapshot);
            }
        };
    }

    public StudioSettings Settings { get; }
    public string SettingsPath { get; }
    public StudioProject? Project { get; private set; }
    public ScriptDocument? Document { get; private set; }
    public AnalysisSnapshot? Analysis { get; private set; }
    public TakeItem? CurrentTake { get; set; }

    /// <summary>Project, script or takes changed (rebuild navigation and lists).</summary>
    public event Action? Changed;

    /// <summary>A newer analysis of the open script is available (raised on a worker thread).</summary>
    public event Action<AnalysisSnapshot>? AnalysisChanged;

    public void OpenProject(string root)
    {
        Project = StudioProject.Open(root);
        Settings.Remember(Project.Root);
        TrySaveSettings();
        var scripts = Project.Scripts();
        var last = Settings.LastScript is { } s && scripts.Contains(s, StringComparer.OrdinalIgnoreCase) ? s : scripts.FirstOrDefault();
        Document = null;
        Analysis = null;
        CurrentTake = Project.Takes().FirstOrDefault(t => t.Status == Stagecraft.Timeline.TakeStatus.Complete);
        if (last is not null) OpenScript(last);
        Changed?.Invoke();
    }

    public void CreateProject(string root, ScriptTemplate template, string scriptName)
    {
        StudioProject.CreateNew(root, template, scriptName);
        OpenProject(root);
    }

    public void OpenScript(string path)
    {
        Document = ScriptDocument.Load(path);
        Document.Changed += () => analysis.Request(Document.Path, Document.Text);
        Settings.LastScript = Document.Path;
        TrySaveSettings();
        Analysis = ScriptAnalysis.Analyze(Document.Path, Document.Text);
        AnalysisChanged?.Invoke(Analysis);
        Changed?.Invoke();
    }

    public void Save()
    {
        Document?.Save();
        Changed?.Invoke();
    }

    public IReadOnlyList<TakeItem> Takes() => Project?.Takes() ?? [];

    /// <summary>Takes recorded from the open script, newest first.</summary>
    public IReadOnlyList<TakeItem> TakesOfScript() =>
        Document is null ? [] : [.. Takes().Where(t => string.Equals(Path.GetFileName(t.ScriptPath), Document.FileName, StringComparison.OrdinalIgnoreCase))];

    public void NotifyTakesChanged() => Changed?.Invoke();

    void TrySaveSettings()
    {
        try { Settings.Save(SettingsPath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

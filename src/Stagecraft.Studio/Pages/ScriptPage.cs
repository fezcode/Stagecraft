using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Lang.Formatting;
using Stagecraft.Lang.Syntax;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Editor;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Pages;

/// <summary>
/// The workbench: the script editor, the preview of the current take, problems with quick fixes, and the timeline.
/// Runs start here and the editor follows the line being executed.
/// </summary>
internal sealed class ScriptPage : IStudioPage
{
    readonly MainWindow window;
    readonly StageEditor editor = new();
    readonly TimelineView timeline = new();
    readonly Image frame = new() { Stretch = Stretch.Uniform };
    readonly ContentControl previewEmpty = new();
    readonly TextBlock previewCaption = Ui.Muted("", 11);
    readonly ComboBox takePicker = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly StackPanel problems = Ui.Stack(2);
    readonly TextBlock problemsTitle = Ui.Text("Problems", 13, p => p.TextBright, FontWeight.SemiBold);
    readonly TextBlock timelineCaption = Ui.Muted("", 11);
    readonly TextBlock playheadLabel = Ui.Text("0.0 s", 12, p => p.TextButton);
    readonly StackPanel runLog = Ui.Stack(3);
    readonly ScrollViewer runLogScroll;
    readonly Border runCard;
    readonly ContentControl actions = new();
    readonly Grid view;
    ScriptDocument? loadedDocument;
    string? modelTake;
    TakeItem? previewTake;
    bool updatingPicker;
    bool minimizedForRun;
    bool takeShown;

    public ScriptPage(MainWindow window)
    {
        this.window = window;
        editor.TextChanged += text =>
        {
            if (window.Session.Document is { } doc) doc.Text = text;
            window.Notice(window.Session.Document?.IsDirty == true ? "Edited" : "");
        };
        editor.CaretMoved += (line, _) => timeline.SelectLine(line);
        timeline.Scrubbed += t => ShowFrameAt(t);
        timeline.BlockActivated += block => editor.GoTo(block.Line);
        takePicker.SelectionChanged += (_, _) =>
        {
            if (updatingPicker || takePicker.SelectedItem is not ComboBoxItem { Tag: TakeItem take }) return;
            window.Session.CurrentTake = take;
            ShowTake();
        };

        // Preview: a 16:9 stage the frame letterboxes into.
        var stage = new Grid();
        stage.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = new Border { Width = 1600, Height = 900, Child = frame } });
        stage.Children.Add(previewEmpty);
        var previewSurface = new Border
        {
            Background = Tokens.Brush(p => p.Stage),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = stage,
        };
        var previewCard = Ui.Card(Ui.Stack(12, Ui.Text("Preview", 13, p => p.TextBright, FontWeight.SemiBold), takePicker, previewSurface, previewCaption), 14);

        var problemsCard = Ui.Card(Ui.Stack(10, problemsTitle, new ScrollViewer { Content = problems, MaxHeight = 260 }), 14);

        runLogScroll = new ScrollViewer { Content = runLog, MaxHeight = 220 };
        runCard = Ui.Card(Ui.Stack(10, Ui.Text("Run", 13, p => p.TextBright, FontWeight.SemiBold), runLogScroll), 14);
        runCard.IsVisible = false;

        var side = Ui.Stack(14, previewCard, runCard, problemsCard);
        side.Margin = new Thickness(0, 18, 22, 18);
        var sideScroll = new ScrollViewer { Content = side, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var editorFrame = new Border
        {
            Child = editor,
            Margin = new Thickness(22, 18, 0, 18),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Tokens.Brush(p => p.Line),
            Background = Tokens.Brush(p => p.Window),
            ClipToBounds = true,
        };

        var upper = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,440") };
        upper.Children.Add(editorFrame);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        upper.Children.Add(splitter);
        Grid.SetColumn(sideScroll, 2);
        upper.Children.Add(sideScroll);

        var timelineHeader = Ui.Between(Ui.Row(12, Ui.Text("Timeline", 13, p => p.TextBright, FontWeight.SemiBold), timelineCaption), playheadLabel);
        timelineHeader.Margin = new Thickness(16, 10, 18, 4);
        var timelinePanel = new Border
        {
            Child = Ui.Stack(0, timelineHeader, timeline),
            BorderBrush = Tokens.Brush(p => p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = Tokens.Brush(p => p.Window),
        };

        view = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        view.Children.Add(upper);
        Grid.SetRow(timelinePanel, 1);
        view.Children.Add(timelinePanel);

        window.Runs.Message += m => Dispatcher.UIThread.Post(() => OnRunMessage(m));
        window.Runs.Exited += code => Dispatcher.UIThread.Post(() => OnRunExited(code));
    }

    public Control View => view;

    public Control? HeaderActions => actions;

    internal StageEditor Editor => editor;

    internal TimelineView Timeline => timeline;

    public void Refresh()
    {
        var doc = window.Session.Document;
        if (doc is not null && doc != loadedDocument)
        {
            // A new document (opened, or reloaded after an outside change): the editor shows exactly its text.
            editor.Load(doc.Text);
            loadedDocument = doc;
            modelTake = null;
        }
        else if (doc is not null && !doc.IsDirty && !window.Runs.IsRunning && doc.ChangedOnDisk())
        {
            try
            {
                window.Session.OpenScript(doc.Path);
                window.Notice($"Reloaded {doc.FileName}: it changed outside the Studio.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                window.Notice($"Could not reload {doc.FileName}: {ex.Message}", problem: true);
            }
            return;
        }
        RefreshTakes();
        AnalysisChanged();
        BuildActions();
    }

    public void GoTo(int line) => editor.GoTo(line);

    public void AnalysisChanged()
    {
        var analysis = window.Session.Analysis;
        if (analysis is null || analysis.Path != window.Session.Document?.Path) return;
        // Positions in an analysis of older text would land in the wrong place.
        var current = analysis.Text == editor.Text;
        editor.ShowProblems(current ? analysis.Diagnostics : []);
        RenderProblems(analysis, current);
        if (previewTake is null)
        {
            timeline.Model = TimelineModel.FromPlan(analysis.Plan);
            timelineCaption.Text = analysis.Plan.Duration.IsExact ? "Estimated from the script" : "Estimated from the script (waits make the length a range)";
        }
        else if (modelTake != previewTake.Directory)
        {
            modelTake = previewTake.Directory;
            timeline.Model = TimelineModel.FromTake(previewTake.Events, analysis.Plan);
            timelineCaption.Text = $"Times from {previewTake.Name}";
        }
    }

    void RenderProblems(AnalysisSnapshot analysis, bool current)
    {
        problems.Children.Clear();
        var shown = analysis.Diagnostics.Where(d => d.Severity != Severity.Info).ToList();
        problemsTitle.Text = shown.Count == 0 ? "Problems" : $"Problems ({shown.Count})";
        if (shown.Count == 0)
        {
            problems.Children.Add(Ui.Row(8, Ui.Glyph(Glyphs.Check, 13, 1.6).Also(g => g.Stroke = Tokens.Brush(p => p.Ok)), Ui.Muted("The script checks clean.", 12)));
            return;
        }
        foreach (var d in shown.Take(200))
        {
            var isError = d.Severity == Severity.Error;
            var icon = Ui.Glyph(isError ? Glyphs.Error : Glyphs.Warning, 13, 1.4);
            icon.Stroke = Tokens.Brush(isError ? p => p.Error : p => p.Warn);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 2, 0, 0);
            var message = new TextBlock { Text = d.Message, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Tokens.Brush(p => p.Text) };
            var where = Ui.Muted($"{d.Code}   line {d.Span.Start.Line}" + (Path.GetFileName(d.Path) is { Length: > 0 } f && !string.Equals(d.Path, analysis.Path, StringComparison.OrdinalIgnoreCase) ? $" in {f}" : ""), 11);
            var text = Ui.Stack(3, message, where);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
            row.Children.Add(icon);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            if (current && d.Fixes.Count > 0 && string.Equals(d.Path, analysis.Path, StringComparison.OrdinalIgnoreCase))
            {
                var fix = d.Fixes[0];
                var apply = Ui.Button(FixLabel(fix), () => ApplyFix(fix), "ghost");
                apply.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(apply, 2);
                row.Children.Add(apply);
            }
            var button = Ui.Button("", () => editor.GoTo(d.Span.Start.Line, d.Span.Start.Column), "row");
            button.Content = row;
            button.Padding = new Thickness(10, 8);
            problems.Children.Add(button);
        }
    }

    static string FixLabel(TextEdit fix) =>
        fix.NewText.Length is > 0 and <= 18 && !fix.NewText.Contains('\n', StringComparison.Ordinal) ? $"Use {fix.NewText.Trim()}" : "Fix";

    void ApplyFix(TextEdit fix)
    {
        if (window.Session.Analysis is not { } a || a.Text != editor.Text) return;
        editor.Replace(fix.Span.Start.Offset, fix.Span.End.Offset - fix.Span.Start.Offset, fix.NewText);
        window.Notice("Fix applied.");
    }

    void Format()
    {
        var doc = window.Session.Document;
        if (doc is null) return;
        var parsed = StageParser.Parse(editor.Text, doc.Path);
        try
        {
            var formatted = StageFormatter.Format(parsed).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (formatted == editor.Text) { window.Notice("Already formatted."); return; }
            editor.ReplaceAll(formatted);
            window.Notice("Formatted.");
        }
        catch (InvalidOperationException ex)
        {
            window.Notice(parsed.HasErrors ? "Fix the syntax errors before formatting." : ex.Message, problem: true);
        }
    }

    void BuildActions()
    {
        var running = window.Runs.IsRunning;
        var hasErrors = window.Session.Analysis is { Errors: > 0 };
        var row = Ui.Row(8);
        if (running)
        {
            var mode = window.Runs.Mode switch { RunMode.Record => "Recording", RunMode.Rehearse => "Rehearsing", _ => "Dry run" };
            row.Children.Add(Ui.Row(8, Ui.Dot(window.Runs.Mode == RunMode.Record ? p => p.Tally : p => p.Accent, 8), Ui.Text(mode, 12, p => p.TextButton)));
            row.Children.Add(Ui.IconButton(Glyphs.Stop, "Stop", StopRun, "record"));
        }
        else
        {
            row.Children.Add(Ui.IconButton(Glyphs.Format, "Format", Format, "ghost"));
            row.Children.Add(Ui.IconButton(Glyphs.Save, "Save", () => _ = window.SaveAsync(), "ghost"));
            row.Children.Add(new Border { Width = 1, Height = 22, Background = Tokens.Brush(p => p.Line), Margin = new Thickness(6, 0) });
            foreach (var (mode, glyph, label, style) in new[]
            {
                (RunMode.DryRun, Glyphs.Target, "Dry run", ""),
                (RunMode.Rehearse, Glyphs.Play, "Rehearse", ""),
                (RunMode.Record, Glyphs.Record, "Record", "record"),
            })
            {
                var b = Ui.IconButton(glyph, label, () => _ = StartRunAsync(mode), style);
                b.IsEnabled = !hasErrors && window.Session.Document is not null;
                if (hasErrors) ToolTip.SetTip(b, "Fix the errors in the script first.");
                row.Children.Add(b);
            }
        }
        actions.Content = row;
    }

    void RefreshTakes()
    {
        var takes = window.Session.TakesOfScript();
        var chosen = window.Session.CurrentTake is { } c && takes.Any(t => t.Directory == c.Directory)
            ? takes.First(t => t.Directory == c.Directory)
            : takes.FirstOrDefault(t => t.Status == Stagecraft.Timeline.TakeStatus.Complete);
        updatingPicker = true;
        takePicker.Items.Clear();
        foreach (var take in takes)
        {
            var item = new ComboBoxItem { Content = $"{take.Name}  ({take.Status.ToString().ToLowerInvariant()})", Tag = take };
            takePicker.Items.Add(item);
            if (take.Directory == chosen?.Directory) takePicker.SelectedItem = item;
        }
        takePicker.IsVisible = takes.Count > 0;
        updatingPicker = false;
        if (!takeShown || chosen?.Directory != previewTake?.Directory)
        {
            takeShown = true;
            window.Session.CurrentTake = chosen;
            ShowTake();
        }
    }

    void ShowTake()
    {
        previewTake = window.Session.CurrentTake;
        modelTake = null;
        frame.Source = null;
        if (previewTake is null)
        {
            previewEmpty.Content = EmptyPreview("No take yet", "Record the script to preview it here. Rendering adds the zooms, cursor and captions on top of the take.");
            previewCaption.Text = "";
        }
        else if (Tools.FindFfmpeg(window.Session.Settings.FfmpegPath) is null)
        {
            previewEmpty.Content = EmptyPreview("FFmpeg is needed for previews", "Set its location in Settings, or put ffmpeg.exe on PATH.");
        }
        else
        {
            previewEmpty.Content = null;
            ShowFrameAt(timeline.Playhead);
        }
        AnalysisChanged();
    }

    static Control EmptyPreview(string title, string detail)
    {
        var stack = Ui.Stack(6,
            new TextBlock { Text = title, FontSize = 15, FontFamily = Ui.Display, FontWeight = FontWeight.SemiBold, Foreground = Tokens.Brush(p => p.TextButton), HorizontalAlignment = HorizontalAlignment.Center },
            new TextBlock { Text = detail, FontSize = 12, LineHeight = 18, Foreground = Tokens.Brush(p => p.Muted), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Center });
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Margin = new Thickness(20);
        return stack;
    }

    async void ShowFrameAt(double t)
    {
        playheadLabel.Text = Ui.Seconds(t);
        if (timeline.Model.ActionAt(t) is { Line: > 0 } action) editor.ShowRunLine(window.Runs.IsRunning ? null : action.Line);
        if (previewTake is not { } take) return;
        try
        {
            var png = await window.Preview.FrameAtAsync(take.RawVideo, t);
            if (png is null || previewTake?.Directory != take.Directory) return;
            using var stream = new MemoryStream(png);
            var old = frame.Source as IDisposable;
            frame.Source = new Bitmap(stream);
            old?.Dispose();
            previewCaption.Text = $"Raw take at {Ui.Seconds(t)}. Effects appear in the render.";
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            previewCaption.Text = $"No preview frame: {ex.Message}";
        }
    }

    // ---- Runs -------------------------------------------------------------------------------------------------

    async Task StartRunAsync(RunMode mode)
    {
        var doc = window.Session.Document;
        if (doc is null || window.Runs.IsRunning) return;
        var cli = Tools.FindStagecraft();
        if (cli is null)
        {
            window.Notice("stagecraft.exe was not found next to the Studio. Build the CLI or reinstall.", problem: true);
            return;
        }
        if (mode != RunMode.DryRun)
        {
            var verb = mode == RunMode.Record ? "Record" : "Rehearse";
            var body = Ui.Stack(10,
                Ui.Text(mode == RunMode.Record
                    ? "The script will drive the app with the real mouse and keyboard while Stagecraft records its window."
                    : "The script will drive the app with the real mouse and keyboard. Nothing is recorded.", 13),
                Ui.Muted("Keep your hands off the mouse and keyboard until it finishes. The Studio minimizes itself so it stays out of the way. Ctrl+Alt+Pause stops at once.", 12));
            var answer = await window.Dialogs.ShowAsync($"{verb} {doc.FileName}?", body,
                new DialogChoice("cancel", "Cancel", "ghost", IsCancel: true),
                new DialogChoice("go", verb, mode == RunMode.Record ? "record" : "primary"));
            if (answer != "go") return;
        }
        if (doc.IsDirty || doc.ChangedOnDisk())
        {
            if (!await window.SaveAsync()) return;
            doc = window.Session.Document!;
        }
        runLog.Children.Clear();
        runCard.IsVisible = true;
        Log($"{RunService.Arguments(mode, doc.FileName, window.Session.Settings.RehearseSpeed)[0]} {doc.FileName}", p => p.Muted);
        try
        {
            window.Runs.Start(cli, mode, doc.Path, Path.GetDirectoryName(doc.Path)!, window.Session.Settings.RehearseSpeed, window.Session.Project?.TakesDirectory);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log(ex.Message, p => p.Error);
            return;
        }
        BuildActions();
        window.RefreshHeader();
        if (mode != RunMode.DryRun) Minimize();
    }

    void StopRun()
    {
        window.Runs.Abort();
        Log("Stopping: held keys and buttons are released, then the take is closed.", p => p.Muted);
    }

    void OnRunMessage(RunMessage m)
    {
        switch (m.Kind)
        {
            case "step":
                if (m.String("state") == "begin") editor.ShowRunLine(m.Int("line"));
                else if (m.String("status") == "failed") Log($"Line {m.Int("line")}: {m.String("verb")} failed", p => p.Error);
                if (m.Number("t") is { } t) playheadLabel.Text = Ui.Seconds(t);
                break;
            case "phase":
                Log(Capitalise(m.String("phase") ?? ""), p => p.TextButton);
                break;
            case "preflight":
                _ = AskPreflightAsync(m.String("path"));
                break;
            case "paused":
                _ = AskResumeAsync(m.String("reason") ?? "The run paused.");
                break;
            case "event" when m.Object("event") is { Kind: "warning" or "error" } e:
                Log($"{e.String("code")}  {e.String("message")}".Trim(), e.Kind == "error" ? p => p.Error : p => p.Warn);
                break;
            case "done":
                OnRunDone(m);
                break;
            case "output":
                // Human text from the CLI (stderr), as it would print on a console.
                Log(m.String("text") ?? "", p => p.Muted);
                break;
        }
    }

    async Task AskPreflightAsync(string? path)
    {
        Restore();
        Control picture = Ui.Muted("No preflight frame was written.", 12);
        if (path is not null && File.Exists(path))
        {
            try
            {
                picture = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    ClipToBounds = true,
                    Background = Tokens.Brush(p => p.Stage),
                    Child = new Image { Source = new Bitmap(path), Stretch = Stretch.Uniform, MaxHeight = 300 },
                };
            }
            catch (Exception ex) when (ex is IOException or ArgumentException)
            {
                // Shown as text below.
            }
        }
        var body = Ui.Stack(12, Ui.Muted("This is exactly what will be recorded. Check that nothing private is on screen.", 12), picture);
        var answer = await window.Dialogs.ShowAsync("Record this?", body,
            new DialogChoice("no", "Cancel", "ghost", IsCancel: true),
            new DialogChoice("yes", "Start recording", "record"));
        if (!window.Runs.IsRunning) return;
        if (answer == "yes")
        {
            Minimize();
            // Let the window finish minimizing before the first frame is taken.
            await Task.Delay(350);
            window.Runs.ApprovePreflight();
        }
        else
        {
            window.Runs.DeclinePreflight();
        }
    }

    async Task AskResumeAsync(string reason)
    {
        Restore();
        var answer = await window.Dialogs.ShowAsync("The run is paused", Ui.Text(reason, 13),
            new DialogChoice("abort", "Stop the run", "ghost", IsCancel: true),
            new DialogChoice("resume", "Resume", "primary"));
        if (!window.Runs.IsRunning) return;
        if (answer == "resume")
        {
            Minimize();
            await Task.Delay(350);
            window.Runs.Resume();
        }
        else
        {
            window.Runs.Abort();
        }
    }

    void OnRunDone(RunMessage m)
    {
        var status = m.String("status") ?? "done";
        var take = m.String("take");
        var message = m.String("message");
        Func<Palette, string> colour = status == "complete" ? p => p.Ok : status == "aborted" ? p => p.Warn : p => p.Error;
        Log(message is null ? Capitalise(status) : $"{Capitalise(status)}: {message}", colour);
        if (take is not null)
        {
            window.Session.NotifyTakesChanged();
            var item = window.Session.TakesOfScript().FirstOrDefault(t => string.Equals(t.Directory, Path.GetFullPath(take), StringComparison.OrdinalIgnoreCase) || t.Name == Path.GetFileName(take));
            if (item is not null && item.Status == Stagecraft.Timeline.TakeStatus.Complete)
            {
                window.Session.CurrentTake = item;
                ShowTake();
            }
        }
    }

    void OnRunExited(int code)
    {
        if (window.Dialogs.IsOpen) window.Dialogs.Answer(null);
        editor.ShowRunLine(null);
        Restore();
        window.Notice(code switch
        {
            0 => "Run finished.",
            1 => "The script has errors; nothing ran.",
            3 => "Run stopped.",
            4 => "The run could not start here (FFmpeg, capture or the window); see the run log.",
            _ => "The run failed; see the run log.",
        }, problem: code is not 0 and not 3);
        window.Session.NotifyTakesChanged();
        BuildActions();
        window.RefreshHeader();
    }

    void Log(string text, Func<Palette, string> colour)
    {
        if (text.Length == 0) return;
        runLog.Children.Add(new TextBlock { Text = text, FontSize = 11.5, FontFamily = Ui.Code, TextWrapping = TextWrapping.Wrap, Foreground = Tokens.Brush(colour) });
        while (runLog.Children.Count > 400) runLog.Children.RemoveAt(0);
        runLogScroll.ScrollToEnd();
    }

    void Minimize()
    {
        if (window.WindowState == WindowState.Minimized) return;
        minimizedForRun = true;
        window.WindowState = WindowState.Minimized;
    }

    void Restore()
    {
        if (!minimizedForRun) return;
        minimizedForRun = false;
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].Replace('-', ' ');

    public void KeyDown(KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (ctrl && shift && e.Key == Key.F) { Format(); e.Handled = true; }
        else if (e.Key == Key.F5 && !window.Runs.IsRunning) { _ = StartRunAsync(shift ? RunMode.DryRun : RunMode.Rehearse); e.Handled = true; }
    }

    public bool CanClose()
    {
        if (!window.Runs.IsRunning) return true;
        window.Notice("A run is in progress. Stop it first.", problem: true);
        return false;
    }
}

internal static class ControlExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}

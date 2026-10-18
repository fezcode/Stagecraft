using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Pages;

/// <summary>Make a video from a take: choose a look and a format, follow the queue, and open the finished files.</summary>
internal sealed class RendersPage : IStudioPage
{
    static readonly string[] Presets = ["screen-studio", "minimal", "presentation", "docs-gif", "cinematic"];
    static readonly string[] Formats = ["mp4", "webm", "gif"];

    readonly MainWindow window;
    readonly ContentControl view = new();
    readonly StackPanel queue = Ui.Stack(8);
    readonly ComboBox takeBox = new() { MinWidth = 300 };
    readonly ComboBox presetBox = new() { MinWidth = 170 };
    readonly ComboBox formatBox = new() { MinWidth = 100 };

    public RendersPage(MainWindow window)
    {
        this.window = window;
        foreach (var p in Presets) presetBox.Items.Add(p);
        foreach (var f in Formats) formatBox.Items.Add(f);
        formatBox.SelectedIndex = 0;
        window.Renders.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            RenderQueueRows();
            if (window.Renders.Jobs.Any(j => j.State == RenderJobState.Done)) RefreshFilesSoon();
        });
    }

    public Control View => view;

    public Control? HeaderActions => window.Session.Project is { } project
        ? Ui.IconButton(Glyphs.Folder, "Open output folder", () => { Directory.CreateDirectory(project.OutputDirectory); Tools.Reveal(project.OutputDirectory); }, "ghost")
        : null;

    public void Refresh()
    {
        takeBox.Items.Clear();
        foreach (var take in window.Session.Takes().Where(t => t.Status == Stagecraft.Timeline.TakeStatus.Complete))
        {
            var item = new ComboBoxItem { Content = take.Name, Tag = take };
            takeBox.Items.Add(item);
            if (take.Directory == window.Session.CurrentTake?.Directory) takeBox.SelectedItem = item;
        }
        if (takeBox.SelectedItem is null && takeBox.Items.Count > 0) takeBox.SelectedIndex = 0;
        presetBox.SelectedItem = Presets.Contains(window.Session.Settings.DefaultPreset) ? window.Session.Settings.DefaultPreset : Presets[0];

        var start = Ui.IconButton(Glyphs.Renders, "Render", Enqueue, "primary");
        start.IsEnabled = takeBox.Items.Count > 0;
        var form = Ui.Row(12, Field("Take", takeBox), Field("Look", presetBox), Field("Format", formatBox));
        form.VerticalAlignment = VerticalAlignment.Bottom;
        var newRender = Ui.Card(Ui.Stack(14,
            Ui.Text("New render", 14, p => p.TextBright, FontWeight.SemiBold),
            takeBox.Items.Count == 0 ? Ui.Muted("Record a take first; renders are made from takes.", 12) : Ui.Between(form, start)), 20);

        RenderQueueRows();
        var body = Ui.Stack(18,
            Ui.Stack(6, Ui.Heading("Renders", 26), Ui.Muted("The look decides the cursor, zooms, background and captions. You can render the same take as many times as you like.", 12)),
            newRender,
            queue,
            Files());
        body.Margin = new Thickness(44, 32, 44, 40);
        body.MaxWidth = 1040;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        view.Content = new ScrollViewer { Content = body };
    }

    static Control Field(string label, Control input) => Ui.Stack(6, Ui.Muted(label, 11), input);

    void Enqueue()
    {
        if (window.Session.Project is not { } project || takeBox.SelectedItem is not ComboBoxItem { Tag: TakeItem take }) return;
        var preset = presetBox.SelectedItem as string ?? Presets[0];
        var format = formatBox.SelectedItem as string ?? "mp4";
        window.Renders.Enqueue(take, preset, format, RenderQueue.OutputPathFor(project, take, preset, format));
    }

    void RenderQueueRows()
    {
        queue.Children.Clear();
        var jobs = window.Renders.Jobs;
        if (jobs.Count == 0) return;
        queue.Children.Add(Ui.Between(Ui.Text("Queue", 14, p => p.TextBright, FontWeight.SemiBold),
            Ui.Button("Clear finished", () => window.Renders.ClearFinished(), "ghost")));
        foreach (var job in jobs.Reverse())
        {
            var state = job.State switch
            {
                RenderJobState.Queued => "Waiting",
                RenderJobState.Running => $"Rendering {job.Progress:P0}",
                RenderJobState.Done => "Done",
                RenderJobState.Cancelled => "Cancelled",
                _ => "Failed",
            };
            var info = Ui.Stack(4,
                Ui.Text(Path.GetFileName(job.Output), 13, p => p.TextBright, FontWeight.Medium),
                Ui.Muted($"{job.Take.Name}    {job.Preset}    {state}", 11));
            if (job.Message is { } message) info.Children.Add(Ui.Text(message, 11, job.State == RenderJobState.Failed ? p => p.Error : p => p.Muted));
            if (job.State == RenderJobState.Running) info.Children.Add(new ProgressBar { Value = job.Progress * 100, Height = 4, MinHeight = 4, Margin = new Thickness(0, 6, 0, 0) });
            var buttons = Ui.Row(6);
            if (job.State is RenderJobState.Queued or RenderJobState.Running) buttons.Children.Add(Ui.Button("Cancel", () => window.Renders.Cancel(job), "ghost"));
            if (job.State == RenderJobState.Done)
            {
                buttons.Children.Add(Ui.Button("Play", () => Tools.OpenWithShell(job.Output), "ghost"));
                buttons.Children.Add(Ui.Button("Show in folder", () => Tools.Reveal(job.Output), "ghost"));
            }
            queue.Children.Add(Ui.Card(Ui.Between(info, buttons), 14));
        }
    }

    Control Files()
    {
        var renders = window.Session.Project?.Renders() ?? [];
        var list = Ui.Stack(2);
        if (renders.Count == 0) list.Children.Add(Ui.Muted("Finished videos appear here.", 12));
        foreach (var r in renders)
        {
            var row = Ui.Button("", () => Tools.OpenWithShell(r.Path), "row");
            row.Content = Ui.Between(Ui.Text(r.Name, 13, p => p.Text), Ui.Muted($"{r.Bytes / 1048576.0:0.0} MB    {r.ModifiedUtc.ToLocalTime():d MMM, HH:mm}", 11));
            ToolTip.SetTip(row, "Play");
            list.Children.Add(row);
        }
        return Ui.Stack(10, Ui.Text("Output folder", 14, p => p.TextBright, FontWeight.SemiBold), Ui.Card(list, 8));
    }

    bool refreshQueued;

    void RefreshFilesSoon()
    {
        if (refreshQueued || window.CurrentPage != StudioPage.Renders) return;
        refreshQueued = true;
        DispatcherTimer.RunOnce(() => { refreshQueued = false; Refresh(); }, TimeSpan.FromMilliseconds(300));
    }
}

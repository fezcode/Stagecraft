using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;
using Stagecraft.Timeline;

namespace Stagecraft.Studio.Pages;

/// <summary>Every take in the project: pick the one to preview and render, open its folder, or delete it.</summary>
internal sealed class TakesPage(MainWindow window) : IStudioPage
{
    readonly ContentControl view = new();

    public Control View => view;

    public Control? HeaderActions => window.Session.Project is { } project
        ? Ui.IconButton(Glyphs.Folder, "Open takes folder", () => Tools.Reveal(project.TakesDirectory), "ghost")
        : null;

    public void Refresh()
    {
        var takes = window.Session.Takes();
        var list = Ui.Stack(8);
        if (takes.Count == 0)
        {
            list.Children.Add(Ui.Card(Ui.Stack(6,
                Ui.Text("No takes yet", 15, p => p.TextBright, FontWeight.SemiBold),
                Ui.Muted("A take is one recording of a script: the raw window video plus a log of every input and directive. Press Record on the Script page to make one.", 12)), 22));
        }
        foreach (var take in takes) list.Children.Add(Row(take));
        var body = Ui.Stack(18,
            Ui.Stack(6, Ui.Heading("Takes", 26), Ui.Muted("Renders are made from a take, so changing zooms or captions never needs a new recording.", 12)),
            list);
        body.Margin = new Thickness(44, 32, 44, 40);
        body.MaxWidth = 1040;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        view.Content = new ScrollViewer { Content = body };
    }

    Control Row(TakeItem take)
    {
        var isCurrent = window.Session.CurrentTake?.Directory == take.Directory;
        Func<Palette, string> statusColour = take.Status switch
        {
            TakeStatus.Complete => p => p.Ok,
            TakeStatus.Recording => p => p.Tally,
            TakeStatus.Aborted => p => p.Warn,
            _ => p => p.Error,
        };
        var title = Ui.Row(10,
            Ui.Dot(statusColour, 8),
            Ui.Text(take.Name, 13, p => p.TextBright, FontWeight.Medium),
            isCurrent ? Ui.Chip("Previewing", p => p.AccentOn, p => p.Accent) : new Panel());
        var detail = Ui.Muted($"{Path.GetFileName(take.ScriptPath)}    {Ui.Seconds(take.DurationSeconds)}    {take.Frames} frames    {take.CreatedUtc.ToLocalTime():d MMM yyyy, HH:mm}    {take.Status.ToString().ToLowerInvariant()}", 11);
        var buttons = Ui.Row(6);
        if (take.Status == TakeStatus.Complete)
        {
            buttons.Children.Add(Ui.Button("Preview", () => Use(take), "ghost"));
            buttons.Children.Add(Ui.Button("Render", () => Render(take), "ghost"));
        }
        buttons.Children.Add(Ui.IconButton(Glyphs.Folder, "", () => Tools.Reveal(take.Directory), "ghost").Also(b => ToolTip.SetTip(b, "Open folder")));
        var delete = Ui.IconButton(Glyphs.Trash, "", () => _ = DeleteAsync(take), "ghost");
        ToolTip.SetTip(delete, "Delete take");
        Avalonia.Automation.AutomationProperties.SetName(delete, "Delete " + take.Name);
        buttons.Children.Add(delete);
        return Ui.Card(Ui.Between(Ui.Stack(5, title, detail), buttons), 16, isCurrent ? p => p.Active : null);
    }

    void Use(TakeItem take)
    {
        window.Session.CurrentTake = take;
        window.Navigate(StudioPage.Script);
    }

    void Render(TakeItem take)
    {
        if (window.Session.Project is not { } project) return;
        var preset = window.Session.Settings.DefaultPreset;
        window.Renders.Enqueue(take, preset, "mp4", RenderQueue.OutputPathFor(project, take, preset, "mp4"));
        window.Navigate(StudioPage.Renders);
    }

    /// <summary>Why the take cannot be deleted right now, or null.</summary>
    string? Busy(TakeItem take)
    {
        if (take.Status == TakeStatus.Recording || window.Runs.IsRunning) return "A run is in progress.";
        if (window.Renders.Jobs.Any(j => j.State is RenderJobState.Queued or RenderJobState.Running
                && string.Equals(j.Take.Directory, take.Directory, StringComparison.OrdinalIgnoreCase)))
        {
            return "A render of this take is queued or running.";
        }
        return null;
    }

    async Task DeleteAsync(TakeItem take)
    {
        if (Busy(take) is { } before)
        {
            window.Notice($"{take.Name} was not deleted. {before}", problem: true);
            return;
        }
        var answer = await window.Dialogs.ShowAsync($"Delete {take.Name}?",
            Ui.Muted("The take's folder (video, event log and the copy of the script) is deleted. Renders made from it are kept.", 12),
            new DialogChoice("cancel", "Cancel", "ghost", IsCancel: true),
            new DialogChoice("delete", "Delete take", "record"));
        if (answer != "delete") return;
        if (Busy(take) is { } after)
        {
            window.Notice($"{take.Name} was not deleted. {after}", problem: true);
            return;
        }
        // Only folders inside this project's takes folder that hold a take manifest are ever deleted.
        var takesRoot = Path.GetFullPath(window.Session.Project!.TakesDirectory) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(take.Directory);
        if (!target.StartsWith(takesRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(target, "take.json")))
        {
            window.Notice("That folder is not a take of this project, so it was left alone.", problem: true);
            return;
        }
        try
        {
            Directory.Delete(target, recursive: true);
            if (window.Session.CurrentTake?.Directory == take.Directory) window.Session.CurrentTake = null;
            window.Notice($"Deleted {take.Name}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.Notice($"Could not delete {take.Name}: {ex.Message}", problem: true);
        }
        window.Session.NotifyTakesChanged();
    }
}

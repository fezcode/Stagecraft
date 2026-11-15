using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Stagecraft.Studio.Pages;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(StudioTestApp))]

public static class StudioTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Stagecraft.Studio.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public sealed class StudioWindowTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "stagecraft-studio-ui-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { }
    }

    StudioSession NewSession() => new(new StudioSettings(), Path.Combine(root, "settings", "studio.json"));

    MainWindow Show(StudioSession session, string? folder = null)
    {
        var window = new MainWindow(session, folder);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();

    static Button ButtonNamed(Visual root, string name) =>
        All<Button>(root).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public void Without_a_project_the_welcome_page_shows_and_project_pages_are_disabled()
    {
        var window = Show(NewSession());

        Assert.Equal(StudioPage.Welcome, window.CurrentPage);
        Assert.False(ButtonNamed(window, "Script").IsEnabled);
        Assert.True(ButtonNamed(window, "Settings").IsEnabled);
        Assert.Contains(All<TextBlock>(window), t => t.Text == "Make a demo video");
        window.Navigate(StudioPage.Takes);
        Assert.Equal(StudioPage.Welcome, window.CurrentPage);
    }

    [AvaloniaFact]
    public void Every_caption_button_draws_its_glyph_including_the_flat_minimize_line()
    {
        var window = Show(NewSession());
        foreach (var name in new[] { "Minimize", "Maximize", "Close" })
        {
            var glyph = (Avalonia.Controls.Shapes.Path)ButtonNamed(window, name).Content!;
            var bounds = glyph.RenderedGeometry?.Bounds ?? default;
            Assert.True(bounds.Width > 0 && double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height),
                $"{name} glyph renders nothing: {bounds}");
            Assert.True(bounds.Right <= glyph.Bounds.Width + 0.5, $"{name} glyph spills out of its box: {bounds}");
        }
    }

    [AvaloniaFact]
    public void The_key_cards_template_is_offered()
    {
        Assert.Contains(ScriptTemplates.All, t => t.Id == "key-cards");
    }

    [AvaloniaFact]
    public void Creating_a_project_from_a_template_opens_its_script_in_the_editor()
    {
        var window = Show(NewSession());
        var welcome = (WelcomePage)window.Page(StudioPage.Welcome);

        welcome.Create(root, ScriptTemplates.FeatureDemo);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(StudioPage.Script, window.CurrentPage);
        var script = (ScriptPage)window.Page(StudioPage.Script);
        Assert.Equal(ScriptTemplates.FeatureDemo.Text, script.Editor.Text);
        Assert.Contains(All<TextBlock>(window), t => t.Text == "The script checks clean.");
        Assert.Equal([Path.GetFullPath(root)], window.Session.Settings.RecentProjects);
    }

    [AvaloniaFact]
    public void A_folder_with_scripts_is_opened_rather_than_overwritten()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "mine.stage"), "wait 1s\n");
        var window = Show(NewSession());

        ((WelcomePage)window.Page(StudioPage.Welcome)).Create(root, ScriptTemplates.FeatureDemo);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("wait 1s\n", File.ReadAllText(Path.Combine(root, "mine.stage")));
        Assert.False(File.Exists(Path.Combine(root, "demo.stage")));
        Assert.Equal("mine.stage", window.Session.Document?.FileName);
    }

    [AvaloniaFact]
    public async Task Editing_marks_the_script_dirty_shows_problems_and_disables_recording()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var window = Show(NewSession(), root);
        var script = (ScriptPage)window.Page(StudioPage.Script);

        script.Editor.Inner.Document.Insert(0, "wiat 1s\n");
        Assert.True(window.Session.Document!.IsDirty);
        await WaitForAsync(() => window.Session.Analysis is { Errors: > 0 } a && a.Text == script.Editor.Text);
        window.Navigate(StudioPage.Script);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(All<TextBlock>(window), t => t.Text?.StartsWith("Problems (", StringComparison.Ordinal) == true);
        Assert.False(ButtonNamed(window, "Record").IsEnabled);

        window.Session.Save();
        Assert.StartsWith("wiat 1s", File.ReadAllText(Path.Combine(root, "demo.stage")), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Record_asks_first_and_cancelling_starts_nothing()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var window = Show(NewSession(), root);

        ButtonNamed(window, "Record").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.True(window.Dialogs.IsOpen);
        Assert.Equal("Record demo.stage?", window.Dialogs.OpenTitle);
        window.Dialogs.Answer("cancel");
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.Runs.IsRunning);
        Assert.False(window.Dialogs.IsOpen);
    }

    [AvaloniaFact]
    public void The_scene_outline_lists_scenes_and_jumps_to_their_line()
    {
        StudioProject.CreateNew(root, ScriptTemplates.BeforeAfter, "demo.stage");
        var window = Show(NewSession(), root);
        var scene = window.Session.Analysis!.Outline[0];

        var row = All<Button>(window).First(b => ToolTip.GetTip(b) as string == $"Line {scene.Line}");
        row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(scene.Line, ((ScriptPage)window.Page(StudioPage.Script)).Editor.Inner.TextArea.Caret.Line);
    }

    [AvaloniaFact]
    public void Takes_page_lists_takes_and_refuses_to_delete_outside_the_project()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var take = Path.Combine(root, "takes", "2026-10-18_09-00-00_demo");
        Directory.CreateDirectory(take);
        File.WriteAllText(Path.Combine(take, "take.json"), """
            {"format":"stagecraft.take/1","stagecraftVersion":"0.1.0","createdUtc":"2026-10-18T09:00:00Z","status":"complete",
             "script":{"path":"demo.stage","sha256":"x","copy":"script.stage"},"clock":{"kind":"qpc","frequency":10000000,"t0Qpc":0},
             "duration":4,"seed":42,"warnings":[]}
            """);
        var window = Show(NewSession(), root);
        window.Navigate(StudioPage.Takes);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(All<TextBlock>(window), t => t.Text == "2026-10-18_09-00-00_demo");

        ButtonNamed(window, "Delete 2026-10-18_09-00-00_demo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Delete 2026-10-18_09-00-00_demo?", window.Dialogs.OpenTitle);
        window.Dialogs.Answer("delete");
        Dispatcher.UIThread.RunJobs();
        Assert.False(Directory.Exists(take));
        Assert.True(File.Exists(Path.Combine(root, "demo.stage")));
    }

    [AvaloniaFact]
    public void Escape_answers_a_dialog_with_its_cancel_choice()
    {
        var window = Show(NewSession());
        var answer = window.Dialogs.ShowAsync("Sure?", new TextBlock(), new DialogChoice("no", "No", IsCancel: true), new DialogChoice("yes", "Yes"));
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(answer.IsCompleted);
        Assert.Equal("no", answer.Result);
    }

    [AvaloniaFact]
    public void A_script_changed_outside_the_studio_is_reloaded_into_the_editor()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var window = Show(NewSession(), root);
        var script = (ScriptPage)window.Page(StudioPage.Script);
        var path = Path.Combine(root, "demo.stage");

        File.WriteAllText(path, "wait 5s\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        window.Navigate(StudioPage.Script);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("wait 5s\n", script.Editor.Text);
        Assert.Equal("wait 5s\n", window.Session.Document!.Text);
        Assert.False(window.Session.Document.IsDirty);
    }

    [AvaloniaFact]
    public void Unsaved_edits_to_a_script_also_changed_outside_ask_before_anything_is_overwritten()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var window = Show(NewSession(), root);
        var script = (ScriptPage)window.Page(StudioPage.Script);
        var path = Path.Combine(root, "demo.stage");
        script.Editor.Inner.Document.Insert(0, "# mine\n");
        File.WriteAllText(path, "wait 5s\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));

        Assert.False(window.ConfirmDiscard());
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("demo.stage changed outside the Studio", window.Dialogs.OpenTitle);
        Assert.Equal("wait 5s\n", File.ReadAllText(path));

        window.Dialogs.Answer("overwrite");
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("# mine", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_script_that_cannot_be_saved_reports_it_and_keeps_the_edits()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var window = Show(NewSession(), root);
        var script = (ScriptPage)window.Page(StudioPage.Script);
        var path = Path.Combine(root, "demo.stage");
        script.Editor.Inner.Document.Insert(0, "# mine\n");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.False(window.ConfirmDiscard());
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.Session.Document!.IsDirty);
            Assert.Contains(All<TextBlock>(window), t => t.Text?.StartsWith("Could not save demo.stage", StringComparison.Ordinal) == true);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [AvaloniaFact]
    public void A_take_that_is_still_recording_is_not_deleted()
    {
        StudioProject.CreateNew(root, ScriptTemplates.ReadmeGif, "demo.stage");
        var take = Path.Combine(root, "takes", "2026-10-18_09-00-00_demo");
        Directory.CreateDirectory(take);
        File.WriteAllText(Path.Combine(take, "take.json"), """
            {"format":"stagecraft.take/1","stagecraftVersion":"0.1.0","createdUtc":"2026-10-18T09:00:00Z","status":"recording",
             "script":{"path":"demo.stage","sha256":"x","copy":"script.stage"},"clock":{"kind":"qpc","frequency":10000000,"t0Qpc":0},
             "duration":4,"seed":42,"warnings":[]}
            """);
        var window = Show(NewSession(), root);
        window.Navigate(StudioPage.Takes);
        Dispatcher.UIThread.RunJobs();

        ButtonNamed(window, "Delete 2026-10-18_09-00-00_demo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.False(window.Dialogs.IsOpen);
        Assert.True(Directory.Exists(take));
        Assert.Contains(All<TextBlock>(window), t => t.Text?.Contains("was not deleted", StringComparison.Ordinal) == true);
    }

    static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition was not met in time.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Dispatcher.UIThread.RunJobs();
    }
}

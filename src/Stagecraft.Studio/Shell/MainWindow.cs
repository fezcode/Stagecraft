using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Pages;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Shell;

public enum StudioPage { Welcome, Script, Takes, Renders, Settings }

/// <summary>
/// The Studio window: custom frame, a sidebar with the project, navigation and the scene outline, a header with
/// breadcrumbs and page actions, the page body, and a status line.
/// </summary>
public sealed class MainWindow : Window
{
    readonly StudioSession session;
    readonly ContentControl sidebarHost = new();
    readonly ContentControl body = new();
    readonly ContentControl headerActions = new();
    readonly TextBlock breadcrumb = Ui.Muted("", 12);
    readonly TextBlock status = Ui.Muted("", 11);
    readonly TextBlock statusRight = Ui.Muted("", 11);
    readonly Dictionary<StudioPage, Button> nav = [];
    readonly Dictionary<StudioPage, IStudioPage> pages = [];
    readonly DialogHost dialogs;
    StudioPage page = StudioPage.Welcome;

    public MainWindow(StudioSession session, string? startupFolder = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.session = session;
        Title = "Stagecraft Studio";
        Width = 1440;
        Height = 920;
        MinWidth = 1080;
        MinHeight = 680;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        using (var icon = AssetLoader.Open(new Uri("avares://Stagecraft.Studio/Assets/stagecraft.ico"))) Icon = new WindowIcon(icon);
        Chrome.Extend(this);

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("236,*") };
        root.Children.Add(sidebarHost);
        var main = new Grid { RowDefinitions = new RowDefinitions($"{Chrome.Height},58,*,32") };
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        main.Children.Add(Chrome.TitleBar(this));

        var header = Ui.Between(breadcrumb, headerActions);
        header.Margin = new Thickness(28, 0, 24, 0);
        var headerBar = new Border { Child = header, BorderBrush = Tokens.Brush(p => p.Line), BorderThickness = new Thickness(0, 0, 0, 1) };
        Chrome.Draggable(headerBar);
        Grid.SetRow(headerBar, 1);
        main.Children.Add(headerBar);

        Grid.SetRow(body, 2);
        main.Children.Add(body);

        var statusBar = new Border
        {
            Child = Ui.Between(status, statusRight),
            Padding = new Thickness(28, 0, 24, 0),
            BorderBrush = Tokens.Brush(p => p.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        Grid.SetRow(statusBar, 3);
        main.Children.Add(statusBar);
        dialogs = new DialogHost(root);
        Content = dialogs;
        Chrome.KeepInsideScreen(this, dialogs);
        Renders = new RenderQueue(() => Tools.FindStagecraft(), () => Tools.FindFfmpeg(session.Settings.FfmpegPath));
        Preview = new FramePreview(() => Tools.FindFfmpeg(session.Settings.FfmpegPath));

        session.Changed += () => Dispatcher.UIThread.Post(Refresh);
        session.AnalysisChanged += _ => Dispatcher.UIThread.Post(RefreshStatus);
        KeyDown += OnKeyDown;
        Closing += OnClosing;

        var folder = startupFolder ?? session.Settings.RecentProjects.FirstOrDefault(Directory.Exists);
        if (folder is not null)
        {
            try
            {
                session.OpenProject(folder);
                page = StudioPage.Script;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Notice($"Could not open {folder}: {ex.Message}", problem: true);
            }
        }
        Refresh();
    }

    public StudioSession Session => session;

    public RunService Runs { get; } = new();

    public RenderQueue Renders { get; }

    public FramePreview Preview { get; }

    internal DialogHost Dialogs => dialogs;

    public StudioPage CurrentPage => page;

    public void Navigate(StudioPage target)
    {
        if (target != StudioPage.Welcome && target != StudioPage.Settings && session.Project is null) target = StudioPage.Welcome;
        page = target;
        Refresh();
    }

    /// <summary>A message in the status line; problems stay visible (in red) until the next message.</summary>
    public void Notice(string message, bool problem = false) => Dispatcher.UIThread.Post(() =>
    {
        status.Text = message;
        status.Foreground = Tokens.Brush(problem ? p => p.Error : p => p.Muted);
    });

    /// <summary>Re-reads the current page's header actions (a run started or ended).</summary>
    public void RefreshHeader()
    {
        headerActions.Content = Page(page).HeaderActions;
        breadcrumb.Text = Breadcrumb();
    }

    internal IStudioPage Page(StudioPage which)
    {
        if (!pages.TryGetValue(which, out var p))
        {
            p = which switch
            {
                StudioPage.Script => new ScriptPage(this),
                StudioPage.Takes => new TakesPage(this),
                StudioPage.Renders => new RendersPage(this),
                StudioPage.Settings => new SettingsPage(this),
                _ => new WelcomePage(this),
            };
            pages[which] = p;
        }
        return p;
    }

    void Refresh()
    {
        if (page != StudioPage.Welcome && page != StudioPage.Settings && session.Project is null) page = StudioPage.Welcome;
        sidebarHost.Content = BuildSidebar();
        var current = Page(page);
        current.Refresh();
        body.Content = current.View;
        headerActions.Content = current.HeaderActions;
        breadcrumb.Text = Breadcrumb();
        RefreshStatus();
    }

    string Breadcrumb()
    {
        var parts = new List<string>();
        if (session.Project is { } project) parts.Add(project.Name);
        if (page == StudioPage.Script && session.Document is { } doc) parts.Add(doc.FileName + (doc.IsDirty ? "  •" : ""));
        else if (page is not (StudioPage.Welcome or StudioPage.Script)) parts.Add(page.ToString());
        if (parts.Count == 0) parts.Add("Stagecraft Studio");
        return string.Join("   ›   ", parts);
    }

    void RefreshStatus()
    {
        breadcrumb.Text = Breadcrumb();
        if (session.Analysis is { } a && page == StudioPage.Script)
        {
            var problems = a.Errors + a.Warnings;
            var duration = a.Plan.Duration;
            var length = duration.IsExact ? Ui.Seconds(duration.Lo) : $"{Ui.Seconds(duration.Lo)} (up to {Ui.Seconds(duration.Hi)})";
            statusRight.Text = $"{(problems == 0 ? "No problems" : $"{problems} problem{(problems == 1 ? "" : "s")}")}    {length}    {a.Check.Script.Header.Fps:0} fps";
        }
        else
        {
            statusRight.Text = "Ctrl+Alt+Pause stops a run";
        }
        if (pages.TryGetValue(page, out var p)) p.AnalysisChanged();
    }

    Control BuildSidebar()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 14) };

        var mark = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Stagecraft.Studio/Assets/stagecraft.png"))), Width = 38, Height = 38 };
        var brand = Ui.Row(12, mark, Ui.Stack(1, Ui.Text("stagecraft", 24, p => p.TextBright, FontWeight.Bold), Ui.Muted("Studio", 11)));
        var top = Ui.Stack(22, brand, ProjectCard());
        var caption = new Border { Background = Brushes.Transparent, Padding = new Thickness(16, 22, 16, 0), Child = top };
        Chrome.Draggable(caption);
        grid.Children.Add(caption);

        var navigation = Ui.Stack(4);
        navigation.Margin = new Thickness(16, 22, 16, 10);
        foreach (var (target, glyph, name) in new[] { (StudioPage.Script, Glyphs.Script, "Script"), (StudioPage.Takes, Glyphs.Takes, "Takes"), (StudioPage.Renders, Glyphs.Renders, "Renders") })
        {
            var button = NavButton(glyph, name, target, enabled: session.Project is not null);
            if (target == StudioPage.Takes && session.Project is not null)
            {
                var count = session.TakesOfScript().Count;
                if (count > 0) ((StackPanel)button.Content!).Children.Add(Ui.Chip(count.ToString(System.Globalization.CultureInfo.InvariantCulture), p => p.Muted, p => p.Raised));
            }
            navigation.Children.Add(button);
        }
        if (session.Analysis is { Outline.Count: > 0 } analysis)
        {
            var label = Ui.Muted("Scenes", 11);
            label.Margin = new Thickness(12, 22, 0, 6);
            navigation.Children.Add(label);
            foreach (var scene in analysis.Outline)
            {
                var row = Ui.Button("", () => ShowScene(scene.Line), "row");
                var count = Ui.Muted(scene.Children.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 11);
                row.Content = Ui.Between(new TextBlock { Text = scene.Title, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Tokens.Brush(p => p.Text) }, count);
                ToolTip.SetTip(row, $"Line {scene.Line}");
                navigation.Children.Add(row);
            }
        }
        var scroll = new ScrollViewer { Content = navigation, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);

        var footer = Ui.Stack(10, Ui.Separator(), NavButton(Glyphs.Settings, "Settings", StudioPage.Settings, enabled: true), SafetyCard());
        footer.Margin = new Thickness(16, 0, 16, 0);
        Grid.SetRow(footer, 2);
        grid.Children.Add(footer);

        return new Border
        {
            Child = grid,
            Background = Tokens.Brush(p => p.Sidebar),
            BorderBrush = Tokens.Brush(p => p.Line),
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
    }

    void ShowScene(int line)
    {
        Navigate(StudioPage.Script);
        ((ScriptPage)Page(StudioPage.Script)).GoTo(line);
    }

    Button NavButton(string glyph, string name, StudioPage target, bool enabled)
    {
        var button = Ui.Button("", () => Navigate(target), "nav");
        button.IsEnabled = enabled;
        if (page == target) button.Classes.Add("active");
        var icon = Ui.Glyph(glyph, 17, 1.4);
        icon.Bind(Shape.StrokeProperty, new Avalonia.Data.Binding("Foreground") { Source = button });
        button.Content = Ui.Row(12, icon, new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        nav[target] = button;
        return button;
    }

    Control ProjectCard()
    {
        if (session.Project is not { } project)
        {
            return Ui.Card(Ui.Stack(4, Ui.Text("No project open", 12), Ui.Muted("Create or open one to begin.", 11)), 13);
        }
        var scripts = project.Scripts();
        var card = Ui.Button("", () => { }, "row");
        card.Padding = new Thickness(13, 11);
        card.Content = Ui.Stack(4,
            new TextBlock { Text = project.Name, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Tokens.Brush(p => p.TextBright), TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = session.Document?.FileName ?? "No script", FontSize = 11, Foreground = Tokens.Brush(p => p.Muted), TextTrimming = TextTrimming.CharacterEllipsis });
        var flyout = new MenuFlyout();
        foreach (var script in scripts)
        {
            var item = new MenuItem { Header = System.IO.Path.GetFileName(script) };
            item.Click += (_, _) => OpenScript(script);
            flyout.Items.Add(item);
        }
        flyout.Items.Add(new Separator());
        var other = new MenuItem { Header = "Open another project…" };
        other.Click += async (_, _) => await ((WelcomePage)Page(StudioPage.Welcome)).PickAndOpenAsync();
        flyout.Items.Add(other);
        card.Flyout = flyout;
        ToolTip.SetTip(card, project.Root);
        return new Border
        {
            Child = card,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Tokens.Brush(p => p.Line),
            Background = Tokens.Brush(p => p.Card),
        };
    }

    void OpenScript(string path)
    {
        if (Runs.IsRunning)
        {
            Notice("A run is in progress. Stop it before switching scripts.", problem: true);
            return;
        }
        if (!ConfirmDiscard()) return;
        try
        {
            session.OpenScript(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice($"Could not open {System.IO.Path.GetFileName(path)}: {ex.Message}", problem: true);
            return;
        }
        Navigate(StudioPage.Script);
    }

    static Control SafetyCard()
    {
        var keys = Ui.Row(4, Ui.Chip("Ctrl", p => p.TextButton, p => p.Raised), Ui.Chip("Alt", p => p.TextButton, p => p.Raised), Ui.Chip("Pause", p => p.TextButton, p => p.Raised));
        return Ui.Card(Ui.Stack(8, keys, Ui.Muted("Stops a run at once and releases every held key and button.", 10)), 12);
    }

    /// <summary>
    /// Saves unsaved edits before something replaces the script (switching, closing). False when they could not be
    /// saved; the caller must then stay put so nothing is lost.
    /// </summary>
    internal bool ConfirmDiscard()
    {
        if (session.Document is not { IsDirty: true } doc) return true;
        if (doc.ChangedOnDisk())
        {
            // Both sides changed: never pick a winner silently.
            _ = SaveAsync();
            return false;
        }
        return TrySave();
    }

    /// <summary>
    /// Saves the script. When the file also changed outside the Studio, asks whether to overwrite it or reload it.
    /// </summary>
    internal async Task<bool> SaveAsync()
    {
        if (session.Document is not { } doc) return true;
        if (doc.ChangedOnDisk())
        {
            var answer = await dialogs.ShowAsync($"{doc.FileName} changed outside the Studio",
                Ui.Muted(doc.IsDirty
                    ? "Keep the edits made here and overwrite the file, or reload the file and lose them."
                    : "Reload the file to see the other program's changes, or overwrite them with the text shown here.", 12),
                new DialogChoice("cancel", "Cancel", "ghost", IsCancel: true),
                new DialogChoice("reload", "Reload", "ghost"),
                new DialogChoice("overwrite", "Overwrite", "primary"));
            if (answer == "reload")
            {
                try
                {
                    session.OpenScript(doc.Path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Notice($"Could not reload {doc.FileName}: {ex.Message}", problem: true);
                    return false;
                }
                Notice($"Reloaded {doc.FileName}.");
                return true;
            }
            if (answer != "overwrite") return false;
        }
        return TrySave();
    }

    bool TrySave()
    {
        if (session.Document is not { } doc) return true;
        try
        {
            session.Save();
            Notice($"Saved {doc.FileName}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice($"Could not save {doc.FileName}: {ex.Message}", problem: true);
            return false;
        }
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (dialogs.IsOpen) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.S && session.Document is not null)
        {
            _ = SaveAsync();
            e.Handled = true;
        }
        else if (pages.TryGetValue(page, out var p))
        {
            p.KeyDown(e);
        }
    }

    void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        foreach (var p in pages.Values)
        {
            if (!p.CanClose())
            {
                e.Cancel = true;
                return;
            }
        }
        if (!ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }
        Runs.Dispose();
    }
}

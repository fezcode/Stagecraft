using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Pages;

/// <summary>Start here: make a project from a template, open a folder, or pick up a recent project.</summary>
internal sealed class WelcomePage(MainWindow window) : IStudioPage
{
    readonly ContentControl view = new();

    public Control View => view;

    public Control? HeaderActions => Ui.IconButton(Glyphs.Folder, "Open folder", () => _ = PickAndOpenAsync(), "ghost");

    public void Refresh()
    {
        var intro = Ui.Stack(8,
            Ui.Heading("Make a demo video", 30),
            Ui.Muted("A script drives the real app while Stagecraft records the window. Zooms, the cursor, captions and slides are added when you render, so you can change them without recording again.", 13));
        intro.MaxWidth = 640;
        intro.HorizontalAlignment = HorizontalAlignment.Left;
        ((TextBlock)intro.Children[1]).LineHeight = 20;

        var templates = new UniformGrid { Columns = 3, ColumnSpacing = 14 };
        foreach (var template in ScriptTemplates.All) templates.Children.Add(TemplateCard(template));

        var recent = Ui.Stack(2);
        var known = window.Session.Settings.RecentProjects.Where(Directory.Exists).ToList();
        if (known.Count == 0)
        {
            recent.Children.Add(Ui.Muted("Projects you open appear here.", 12));
        }
        foreach (var folder in known)
        {
            var row = Ui.Button("", () => Open(folder), "row");
            row.Content = Ui.Between(
                Ui.Stack(2, Ui.Text(Path.GetFileName(folder.TrimEnd('\\', '/')), 13, p => p.TextBright, FontWeight.Medium), Ui.Muted(folder, 11)),
                Ui.Muted(Directory.GetFiles(folder, "*.stage").Length switch { 0 => "no scripts", 1 => "1 script", var n => $"{n} scripts" }, 11));
            recent.Children.Add(row);
        }

        var body = Ui.Stack(34,
            intro,
            Ui.Stack(12, Ui.Text("Start from a template", 14, p => p.TextBright, FontWeight.SemiBold), templates),
            Ui.Stack(10, Ui.Text("Recent projects", 14, p => p.TextBright, FontWeight.SemiBold), Ui.Card(recent, 8)));
        body.Margin = new Thickness(44, 36, 44, 40);
        body.MaxWidth = 1040;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        view.Content = new ScrollViewer { Content = body };
    }

    Control TemplateCard(ScriptTemplate template)
    {
        var button = Ui.Button("", () => _ = CreateAsync(template), "row");
        button.Padding = new Thickness(18, 16);
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Top;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var preview = new TextBlock
        {
            Text = string.Join('\n', template.Text.Split('\n').Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).Take(5)),
            FontFamily = Ui.Code,
            FontSize = 10.5,
            LineHeight = 16,
            Foreground = Tokens.Brush(p => p.Faint),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var code = new Border { Child = preview, Background = Tokens.Brush(p => p.Window), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10), ClipToBounds = true };
        button.Content = Ui.Stack(12,
            code,
            Ui.Stack(4, Ui.Text(template.Name, 14, p => p.TextBright, FontWeight.SemiBold), Ui.Muted(template.Description, 12)));
        Avalonia.Automation.AutomationProperties.SetName(button, "New project: " + template.Name);
        return new Border
        {
            Child = button,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Tokens.Brush(p => p.Line),
            Background = Tokens.Brush(p => p.Card),
        };
    }

    public async Task PickAndOpenAsync()
    {
        var folder = await PickFolderAsync("Open a Stagecraft project folder");
        if (folder is not null) Open(folder);
    }

    async Task CreateAsync(ScriptTemplate template)
    {
        if (window.Runs.IsRunning || !window.ConfirmDiscard()) return;
        var folder = await PickFolderAsync($"Choose an empty folder for the {template.Name} project");
        if (folder is null) return;
        Create(folder, template);
    }

    /// <summary>Creates the project in <paramref name="folder"/>; a folder that already has scripts is opened instead.</summary>
    internal void Create(string folder, ScriptTemplate template)
    {
        try
        {
            if (Directory.Exists(folder) && Directory.GetFiles(folder, "*.stage").Length > 0)
            {
                window.Notice("That folder already has scripts, so it was opened rather than overwritten.");
                Open(folder);
                return;
            }
            window.Session.CreateProject(folder, template, "demo.stage");
            window.Navigate(StudioPage.Script);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.Notice($"Could not create the project: {ex.Message}", problem: true);
        }
    }

    internal void Open(string folder)
    {
        if (window.Runs.IsRunning)
        {
            window.Notice("A run is in progress. Stop it before opening another project.", problem: true);
            return;
        }
        if (!window.ConfirmDiscard()) return;
        try
        {
            window.Session.OpenProject(folder);
            window.Navigate(StudioPage.Script);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.Notice($"Could not open {folder}: {ex.Message}", problem: true);
        }
    }

    async Task<string?> PickFolderAsync(string title)
    {
        var picked = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return picked.Count == 0 ? null : picked[0].TryGetLocalPath();
    }
}

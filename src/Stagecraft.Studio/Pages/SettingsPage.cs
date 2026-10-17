using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Pages;

/// <summary>Where FFmpeg and the CLI are, the default look for renders, and the rehearsal speed.</summary>
internal sealed class SettingsPage(MainWindow window) : IStudioPage
{
    readonly ContentControl view = new();
    readonly TextBlock ffmpegStatus = Ui.Muted("", 11);

    public Control View => view;

    public Control? HeaderActions => null;

    public void Refresh()
    {
        var settings = window.Session.Settings;

        var ffmpegPath = new TextBox { Text = settings.FfmpegPath ?? "", PlaceholderText = "ffmpeg.exe on PATH", MinWidth = 460 };
        ffmpegPath.LostFocus += (_, _) => SetFfmpeg(ffmpegPath.Text);
        var browse = Ui.Button("Browse…", () => _ = BrowseAsync(ffmpegPath), "ghost");
        _ = ProbeAsync();

        var cli = Tools.FindStagecraft();
        var cliRow = Ui.Row(8, Ui.Dot(cli is null ? p => p.Error : p => p.Ok), Ui.Muted(cli ?? "Not found. Runs and renders need stagecraft.exe next to the Studio.", 11));

        var preset = new ComboBox { MinWidth = 220 };
        foreach (var p in new[] { "screen-studio", "minimal", "presentation", "docs-gif", "cinematic" }) preset.Items.Add(p);
        preset.SelectedItem = settings.DefaultPreset;
        preset.SelectionChanged += (_, _) =>
        {
            if (preset.SelectedItem is string s) { settings.DefaultPreset = s; Save(); }
        };

        var speedLabel = Ui.Text($"{settings.RehearseSpeed:0.##}×", 12, p => p.TextButton);
        var speed = new Slider { Minimum = 0.25, Maximum = 4, Value = settings.RehearseSpeed, Width = 260, TickFrequency = 0.25, IsSnapToTickEnabled = true };
        speed.ValueChanged += (_, e) =>
        {
            settings.RehearseSpeed = e.NewValue;
            speedLabel.Text = $"{e.NewValue:0.##}×";
            Save();
        };

        var body = Ui.Stack(18,
            Ui.Heading("Settings", 26),
            Section("FFmpeg", "Records and renders are encoded with FFmpeg 6 or newer. The Studio also uses it to show preview frames.",
                Ui.Stack(8, Ui.Row(8, ffmpegPath, browse), ffmpegStatus)),
            Section("Stagecraft CLI", "The Studio runs scripts and renders through the command-line tool, which owns the panic key and the capture.", cliRow),
            Section("Default look", "Used when you render from the Takes page.", preset),
            Section("Rehearsal speed", "Rehearsals can run slower to watch each step, or faster to check timing.", Ui.Row(12, speed, speedLabel)),
            Section("About", "Stagecraft Studio " + Program.Version, Ui.Muted(window.Session.SettingsPath, 11)));
        body.Margin = new Thickness(44, 32, 44, 40);
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        view.Content = new ScrollViewer { Content = body };
    }

    static Control Section(string title, string detail, Control content) =>
        Ui.Card(Ui.Stack(12, Ui.Stack(4, Ui.Text(title, 14, p => p.TextBright, FontWeight.SemiBold), Ui.Muted(detail, 12)), content), 20);

    void SetFfmpeg(string? path)
    {
        window.Session.Settings.FfmpegPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim().Trim('"');
        Save();
        _ = ProbeAsync();
    }

    async Task BrowseAsync(TextBox box)
    {
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Locate ffmpeg.exe",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("ffmpeg.exe") { Patterns = ["ffmpeg.exe"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        box.Text = path;
        SetFfmpeg(path);
    }

    async Task ProbeAsync()
    {
        ffmpegStatus.Text = "Checking…";
        var path = Tools.FindFfmpeg(window.Session.Settings.FfmpegPath);
        var version = path is null ? null : await Tools.FfmpegVersionAsync(path);
        Dispatcher.UIThread.Post(() =>
        {
            ffmpegStatus.Text = path is null ? "FFmpeg was not found. Set the path above or add it to PATH."
                : version is null ? $"{path} did not run."
                : $"{version}  ({path})";
            ffmpegStatus.Foreground = Tokens.Brush(version is null ? p => p.Error : p => p.Ok);
        });
    }

    void Save()
    {
        try { window.Session.Settings.Save(window.Session.SettingsPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { window.Notice($"Settings were not saved: {ex.Message}", problem: true); }
    }
}

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Shell;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Styles resolve their colours dynamically, so the palette must exist before any control is styled.
        Tokens.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            // --settings <file> keeps a separate settings file (demos, screenshots, tests).
            var at = Array.IndexOf(args, "--settings");
            var settingsPath = at >= 0 && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : StudioSettings.DefaultPath;
            var settings = StudioSettings.Load(settingsPath);
            var startupFolder = args.Where((a, i) => i != at + 1 || at < 0).FirstOrDefault(Directory.Exists);
            desktop.MainWindow = new MainWindow(new StudioSession(settings, settingsPath), startupFolder);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace Stagecraft.TargetApp;

public sealed class App : Application
{
    public static bool SlowReadyMode { get; set; }

    public static TimeSpan? ReadyDelay { get; set; }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(SlowReadyMode, ReadyDelay);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

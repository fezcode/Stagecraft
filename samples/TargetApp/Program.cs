using Avalonia;

namespace Stagecraft.TargetApp;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        App.SlowReadyMode = args.Any(a => string.Equals(a, "--slow-ready", StringComparison.OrdinalIgnoreCase));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseWin32()
            .UseSkia()
            .LogToTrace();
}

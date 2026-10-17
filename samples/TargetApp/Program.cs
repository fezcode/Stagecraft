using System.Globalization;
using Avalonia;

namespace Stagecraft.TargetApp;

public static class Program
{
    /// <summary><c>--slow-ready</c> shows the content after 2 s; <c>--ready-delay &lt;ms&gt;</c> changes the delay.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        App.SlowReadyMode = args.Any(a => string.Equals(a, "--slow-ready", StringComparison.OrdinalIgnoreCase));
        var delayIndex = Array.FindIndex(args, a => string.Equals(a, "--ready-delay", StringComparison.OrdinalIgnoreCase));
        if (delayIndex >= 0 && delayIndex + 1 < args.Length
            && int.TryParse(args[delayIndex + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms >= 0)
        {
            App.ReadyDelay = TimeSpan.FromMilliseconds(ms);
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseWin32()
            .UseSkia()
            .LogToTrace();
}

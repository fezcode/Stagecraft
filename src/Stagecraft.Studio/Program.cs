using Avalonia;

namespace Stagecraft.Studio;

public static class Program
{
    public static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    [STAThread]
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Contains("--version") || args.Contains("-v"))
        {
            Console.WriteLine($"Stagecraft Studio {Version}");
            return 0;
        }
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine("""
                Stagecraft Studio: write, rehearse, record and render .stage demo videos.

                Usage: Stagecraft.Studio [<project folder>] [--settings <file>]

                  <project folder>   open this project (default: the most recent one)
                  --settings <file>  use this settings file instead of %APPDATA%\fezcode\Stagecraft\studio.json
                  -h, --help         show this help
                  -v, --version      show the version

                The command-line tool is stagecraft; see stagecraft --help.
                """);
            return 0;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

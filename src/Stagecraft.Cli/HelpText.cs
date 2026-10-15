namespace Stagecraft.Cli;

static class HelpText
{
    public const string Root = """
        Stagecraft — scripted demo videos for Windows applications.

        Usage: stagecraft <command> [options]

        Commands:
          (none yet)

        Options:
          -h, --help       Show help (also: stagecraft <command> --help)
          -v, --version    Show the version

        """;

    public static string? For(string command) => command switch { _ => null };
}

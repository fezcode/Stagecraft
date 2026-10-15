namespace Stagecraft.Cli;

static class ExitCodes
{
    public const int Ok = 0, ScriptError = 1, RuntimeFailure = 2, Aborted = 3, Environment = 4;
}

public static class CliApp
{
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            stdout.Write(HelpText.Root);
            return ExitCodes.Ok;
        }
        if (args[0] is "-v" or "--version")
        {
            stdout.WriteLine($"stagecraft {AppVersion.Text}");
            return ExitCodes.Ok;
        }
        stderr.WriteLine($"stagecraft: unknown command '{args[0]}'. Run 'stagecraft --help' for the list of commands.");
        return ExitCodes.ScriptError;
    }
}

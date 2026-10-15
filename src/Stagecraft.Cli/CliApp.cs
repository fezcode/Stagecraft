using Stagecraft.Cli.Commands;

namespace Stagecraft.Cli;

static class ExitCodes
{
    public const int Ok = 0, ScriptError = 1, RuntimeFailure = 2, Aborted = 3, Environment = 4;
}

/// <summary>Parsed arguments of one command: the script path and the flags given.</summary>
sealed record CommandArgs(string Script, IReadOnlySet<string> Flags)
{
    public bool Has(string flag) => Flags.Contains(flag);
}

public static class CliApp
{
    sealed record Command(string Name, IReadOnlyList<string> Flags, Func<CommandArgs, TextWriter, TextWriter, IScriptFiles, int> Run);

    static readonly Command[] Commands =
    [
        new("check", ["--json"], CheckCommand.Run),
        new("fmt", ["--check"], FmtCommand.Run),
        new("plan", ["--json"], PlanCommand.Run),
    ];

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, IScriptFiles files)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentNullException.ThrowIfNull(files);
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
        var command = Commands.FirstOrDefault(c => c.Name == args[0]);
        if (command is null)
        {
            stderr.WriteLine($"stagecraft: unknown command '{args[0]}'. Run 'stagecraft --help' for the list of commands.");
            return ExitCodes.ScriptError;
        }
        if (args.Skip(1).Any(a => a is "-h" or "--help"))
        {
            stdout.Write(HelpText.For(command.Name));
            return ExitCodes.Ok;
        }

        string? script = null;
        var flags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var arg in args.Skip(1))
        {
            if (arg.StartsWith('-'))
            {
                if (!command.Flags.Contains(arg))
                {
                    stderr.WriteLine($"stagecraft {command.Name}: unknown option '{arg}'. Run 'stagecraft {command.Name} --help'.");
                    return ExitCodes.ScriptError;
                }
                flags.Add(arg);
            }
            else if (script is null)
            {
                script = arg;
            }
            else
            {
                stderr.WriteLine($"stagecraft {command.Name}: expected one script, got '{script}' and '{arg}'.");
                return ExitCodes.ScriptError;
            }
        }
        if (script is null)
        {
            stderr.WriteLine($"stagecraft {command.Name}: missing <script>. Run 'stagecraft {command.Name} --help'.");
            return ExitCodes.ScriptError;
        }
        try
        {
            if (!files.FileExists(script))
            {
                stderr.WriteLine($"stagecraft: file not found: {script}");
                return ExitCodes.ScriptError;
            }
            return command.Run(new CommandArgs(script, flags), stdout, stderr, files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine($"stagecraft {command.Name}: {ex.Message}");
            return ExitCodes.Environment;
        }
#pragma warning disable CA1031 // last-resort handler: report instead of crashing with a stack trace
        catch (Exception ex)
#pragma warning restore CA1031
        {
            stderr.WriteLine($"stagecraft {command.Name}: internal error ({ex.GetType().Name}: {ex.Message}). Please report this with the script that caused it.");
            return ExitCodes.RuntimeFailure;
        }
    }
}

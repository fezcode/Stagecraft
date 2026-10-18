using Stagecraft.Cli.Commands;

namespace Stagecraft.Cli;

static class ExitCodes
{
    public const int Ok = 0, ScriptError = 1, RuntimeFailure = 2, Aborted = 3, Environment = 4;
}

/// <summary>Parsed arguments of one command: the script path, boolean flags, and valued options.</summary>
sealed record CommandArgs(
    string Script,
    IReadOnlySet<string> Flags,
    IReadOnlyDictionary<string, string>? Options = null)
{
    public bool Has(string flag) => Flags.Contains(flag);

    public bool TryGetOption(string name, out string value)
    {
        if (Options is not null && Options.TryGetValue(name, out var v))
        {
            value = v;
            return true;
        }
        value = "";
        return false;
    }
}

public static class CliApp
{
    sealed record Command(
        string Name,
        IReadOnlyList<string> Flags,
        IReadOnlyList<string> ValueOptions,
        Func<CommandArgs, TextWriter, TextWriter, IScriptFiles, IRunnerCliServices?, int> Run,
        bool RequireScriptFile = true)
    {
        /// <summary>Options that may stand alone or take a value; the value is taken only when it ends with one of the extensions.</summary>
        public IReadOnlyDictionary<string, string[]> OptionalValues { get; init; } = new Dictionary<string, string[]>();
    }

    static readonly Command[] Commands =
    [
        new("check", ["--json"], [], (a, o, e, f, _) => CheckCommand.Run(a, o, e, f)),
        new("fmt", ["--check"], [], (a, o, e, f, _) => FmtCommand.Run(a, o, e, f)),
        new("plan", ["--json"], [], (a, o, e, f, _) => PlanCommand.Run(a, o, e, f)),
        new("dry-run", ["--highlight", "--yes", "--ipc"], [], (a, o, e, f, s) => RunWithServices(s, svc => DryRunCommand.Run(a, o, e, f, svc))),
        new("rehearse", ["--yes", "--ipc"],["--speed", "--from"], (a, o, e, f, s) => RunWithServices(s, svc => RehearseCommand.Run(a, o, e, f, svc))),
        new("run", ["--yes", "--preflight", "--frame-index", "--ipc"], ["--out", "--from", "--seed", "--fps", "--encoder", "--ffmpeg", "--label"], (a, o, e, f, s) => RunWithServices(s, svc => RunCommand.Run(a, o, e, f, svc))),
        new("pick", [], ["--target", "--script"], (a, o, e, f, s) => RunWithServices(s, svc => PickCommand.Run(a, o, e, f, svc)), RequireScriptFile: false),
        new("takes", ["--json"], [], (a, o, e, _, _) => TakesCommand.Run(a, o, e), RequireScriptFile: false),
        new("render", ["--plain", "--draft", "--report"],
            ["--preset", "--theme", "--out", "--format", "--codec", "--size", "--fps", "--from", "--to", "--scene", "--ffmpeg", "--progress"],
            (a, o, e, _, s) => RunWithServices(s, svc => RenderCommand.Run(a, o, e, svc)), RequireScriptFile: false)
        {
            OptionalValues = new Dictionary<string, string[]> { ["--report"] = [".json"] },
        },
        new("slides", ["--png", "--pdf"], ["--out", "--theme", "--size", "--steps"], (a, o, e, f, _) => SlidesCommand.Run(a, o, e, f)),
    ];

    static int RunWithServices(IRunnerCliServices? provided, Func<IRunnerCliServices, int> action)
    {
        if (provided is not null)
        {
            return action(provided);
        }
        using var owned = new WindowsRunnerCliServices();
        return action(owned);
    }

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, IScriptFiles files, IRunnerCliServices? runnerServices = null)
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
        var options = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith('-'))
            {
                if (command.OptionalValues.TryGetValue(arg, out var extensions) && i + 1 < args.Length && !args[i + 1].StartsWith('-') &&
                    extensions.Any(x => args[i + 1].EndsWith(x, StringComparison.OrdinalIgnoreCase)))
                {
                    flags.Add(arg);
                    options[arg] = args[++i];
                }
                else if (command.Flags.Contains(arg))
                {
                    flags.Add(arg);
                }
                else if (command.ValueOptions.Contains(arg))
                {
                    if (i + 1 >= args.Length)
                    {
                        stderr.WriteLine($"stagecraft {command.Name}: option '{arg}' requires a value.");
                        return ExitCodes.ScriptError;
                    }
                    options[arg] = args[++i];
                }
                else
                {
                    stderr.WriteLine($"stagecraft {command.Name}: unknown option '{arg}'. Run 'stagecraft {command.Name} --help'.");
                    return ExitCodes.ScriptError;
                }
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
        if (command.RequireScriptFile && script is null)
        {
            stderr.WriteLine($"stagecraft {command.Name}: missing <script>. Run 'stagecraft {command.Name} --help'.");
            return ExitCodes.ScriptError;
        }
        try
        {
            if (command.RequireScriptFile && !files.FileExists(script!))
            {
                stderr.WriteLine($"stagecraft: file not found: {script}");
                return ExitCodes.ScriptError;
            }
            return command.Run(new CommandArgs(script ?? "", flags, options), stdout, stderr, files, runnerServices);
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

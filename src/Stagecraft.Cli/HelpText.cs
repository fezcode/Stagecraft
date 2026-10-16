namespace Stagecraft.Cli;

static class HelpText
{
    public const string Root = """
        Stagecraft — scripted demo videos for Windows applications.

        Usage: stagecraft <command> [options]

        Commands:
          check <script> [--json]               Parse and validate a script; exit 1 on errors
          fmt <script> [--check]                Format a script in place, or verify its formatting
          plan <script> [--json]                Print the timed plan: scenes, statements, estimated times
          dry-run <script> [--highlight]        Launch/attach targets and resolve every target without input
          rehearse <script> [--speed <n>]       Run live with input and no capture; logs step timings

        Options:
          -h, --help       Show help (also: stagecraft <command> --help)
          -v, --version    Show the version

        Exit codes: 0 ok, 1 script or validation error, 2 runtime failure, 3 aborted, 4 environment error.

        """;

    public static string For(string command) => command switch
    {
        "check" => """
            Usage: stagecraft check <script> [--json]

            Parses and validates a .stage script (imports and <script>.markers.stage included) and prints
            every problem as `path:line:col  severity code  message`, with suggested fixes.

            Options:
              --json       Machine-readable output
              -h, --help   Show this help

            Exit code 1 when there are errors; warnings alone exit 0.

            """,
        "fmt" => """
            Usage: stagecraft fmt <script> [--check]

            Rewrites the script in the canonical layout: 2-space indentation, one statement per line, at most
            one blank line. Comments, term order, line endings and a UTF-8 BOM are kept. A script with syntax
            errors is never rewritten.

            Options:
              --check      Do not write; exit 1 if the file would change
              -h, --help   Show this help

            """,
        "plan" => """
            Usage: stagecraft plan <script> [--json]

            Checks the script and prints its timed plan: every scene and statement with its estimated start
            and end. `~` marks ranges (auto-timed motion, waits for conditions).

            Options:
              --json       Machine-readable output
              -h, --help   Show this help

            """,
        "dry-run" => """
            Usage: stagecraft dry-run <script> [--highlight] [--yes]

            Launches or attaches declared targets and resolves every selector, coordinate, marker and rectangle
            in script order WITHOUT injecting mouse or keyboard input.

            Options:
              --highlight  Flash a topmost click-through border around each resolved element
              --yes        Skip the pre-run confirmation prompt
              -h, --help   Show this help

            """,
        "rehearse" => """
            Usage: stagecraft rehearse <script> [--speed <n>] [--from <checkpoint>] [--yes]

            Runs the script against the target application with real mouse and keyboard input, without video
            capture, and prints the actual step timings. Press Ctrl+Alt+Pause at any time to abort.

            Options:
              --speed <n>          Multiplier for authored durations (e.g. --speed 2)
              --from <checkpoint>  Skip live actions before `checkpoint "<name>"`
              --yes                Skip the pre-run confirmation prompt
              -h, --help           Show this help

            """,
        _ => Root,
    };
}

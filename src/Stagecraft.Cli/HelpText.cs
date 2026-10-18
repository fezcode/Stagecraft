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
          run <script> [--out <dir>]            Drive the target application and record a take
          pick [--target <win>] [--script <s>]  Interactive marker and UIA selector picker
          takes [<dir>] [--json]                List recorded takes with status, duration and script
          render <take> [--plain] [--out <f>]   Render a take into a produced video (MP4/WebM/GIF)
          slides <script> [--png] [--pdf]       Export hero slides from a script to PNG and/or handout PDF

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
            Usage: stagecraft dry-run <script> [--highlight] [--yes] [--ipc]

            Launches or attaches declared targets and resolves every selector, coordinate, marker and rectangle
            in script order WITHOUT injecting mouse or keyboard input. `ready when` is waited for first.

            Options:
              --highlight  Flash a topmost click-through border around each resolved element
              --yes        Skip the pre-run confirmation prompt
              --ipc        Speak the JSON-lines protocol on stdin/stdout (docs/ipc-protocol.md)
              -h, --help   Show this help

            """,
        "rehearse" => """
            Usage: stagecraft rehearse <script> [--speed <n>] [--from <checkpoint>] [--yes] [--ipc]

            Runs the script against the target application with real mouse and keyboard input, without video
            capture, and prints the actual step timings. Press Ctrl+Alt+Pause at any time to abort.

            Options:
              --speed <n>          Multiplier for authored durations (e.g. --speed 2)
              --from <checkpoint>  Skip live actions before `checkpoint "<name>"` (unknown names: exit 1)
              --yes                Skip the pre-run confirmation prompt
              --ipc                Speak the JSON-lines protocol on stdin/stdout (docs/ipc-protocol.md);
                                   implies the confirmation was given, the panic key stays armed
              -h, --help           Show this help

            """,
        "run" => """
            Usage: stagecraft run <script> [options]

            Drives the target application through the script and records a take (`raw.mkv`, `events.jsonl`,
            `take.json`, `resolved.json`, `script.stage`, `run.log`). Press Ctrl+Alt+Pause to abort.

            Options:
              --out <dir>                    Output directory for takes (default: takes/ next to script)
              --from <checkpoint>            Skip live actions before `checkpoint "<name>"` (unknown names: exit 1)
              --seed <n>                     Random seed for human path jitter
              --fps <n>                      Override capture frame rate (default: 60)
              --encoder <auto|nvenc|amf|qsv|x264>  H.264 encoder (auto: first that passes a test encode)
              --ffmpeg <path>                Explicit path to ffmpeg.exe (>= 6.0)
              --label <text>                 Optional label suffix on the take folder
              --preflight                    Save preflight.png before recording window captures
              --frame-index                  Write per-frame QPC index (frames.bin)
              --yes                          Skip confirmation prompts
              --ipc                          Speak the JSON-lines protocol on stdin/stdout (docs/ipc-protocol.md);
                                             the preflight is approved over the protocol
              -h, --help                     Show this help

            """,
        "pick" => """
            Usage: stagecraft pick [--target <window>] [--script <script>]

            Interactive marker and UIA selector picker. F8, F9 and Esc are global hotkeys while picking,
            so the target app can keep the focus; a crosshair and the hovered element's frame are drawn
            on a click-through overlay (nothing is recorded).
            Hover over a point and press F8 to capture window-relative coordinates, F9 to capture the UIA
            element under the cursor as the shortest unique selector, or Esc to finish. Points and
            elements outside the target window are refused (STG2110).
            Saves named markers into `<script>.markers.stage`: only that marker line is written; comments
            and other lines are kept, and new markers are inserted in sorted order.

            Options:
              --target <window>  Target window name or title
              --script <script>  Script whose `<script>.markers.stage` sidecar is updated
              -h, --help         Show this help

            """,
        "takes" => """
            Usage: stagecraft takes [<dir>] [--json]

            Lists recorded takes in <dir> (default: takes/) with their status, duration, frame count, and
            script path.

            Options:
              --json       Machine-readable JSON output
              -h, --help   Show this help

            """,
        "render" => """
            Usage: stagecraft render <take> [--plain] [--preset <name>] [--out <file>] [options]

            Renders a recorded take folder (`take.json`, `raw.mkv`, `events.jsonl`) into a produced video.
            With `--plain`, draws a simple 2x vector arrow cursor and red click indicator onto the raw video.

            Options:
              --plain                        Minimal burn-in cursor render for take verification
              --preset <name|file.json>      Render preset (screen-studio, minimal, presentation, docs-gif, cinematic,
                                             or one in the project's presets/ folder; default: the script's `use preset`)
              --theme <name|file.json>       Theme (midnight, daylight, mono, sakura, phosphor; default: the script's)
              --out <file>                   Output file path (default: <take>/render.<ext> or plain.mp4)
              --format <mp4|webm|gif|apng|png-seq>  Output format (default: from --out's extension, else mp4)
              --codec <auto|x264|nvenc|vp9|av1>  Encoder (MP4: NVENC when it works, else x264; WebM: VP9 or AV1)
              --size <WxH>                   Output canvas size (default: the script's canvas, else the take's
                                             size grown so the window stays 1:1 inside the frame padding)
              --fps <n>                      Output frame rate (GIF: at most 15)
              --from <time>                  Start at this take time (e.g. 2.5s)
              --to <time>                    End at this take time
              --scene <name>                 Render only a single named scene
              --draft                        Half-resolution fast preview encode
              --report [file.json]           Write the render report (default: <take>/render-report.json)
              --progress json                Machine-readable progress: stdout carries only JSON lines
                                             (start, progress, done or error); text goes to stderr; closing
                                             stdin cancels the render
              --ffmpeg <path>                Explicit path to ffmpeg.exe (>= 6.0)
              -h, --help                     Show this help

            Writes <name>.poster.png and <name>.chapters.txt (YouTube format) next to the output. Exit codes:
            0 done, 1 bad settings, 3 cancelled, 4 missing or undecodable input / FFmpeg failure.

            """,
        "slides" => """
            Usage: stagecraft slides <script> [--png] [--pdf] [--steps <fps>] [--theme <name>] [--size <WxH>] [--out <dir>]

            Exports every `slide` block in a .stage script (and `deck` imports) to PNG images of each
            slide's settled final state and/or a multi-page handout PDF. Layout and asset problems
            (auto-shrunk or truncated text, missing logos/images/icons, unknown words) are printed
            as warnings.

            Options:
              --png          Export settled PNG images (default when --pdf is not specified)
              --pdf          Export multi-page handout PDF (slides-handout.pdf)
              --steps <fps>  Also export every animation step at <fps> frames per second
              --theme <name> Theme override (midnight, daylight, mono, sakura, phosphor, or a theme .json)
              --size <WxH>   Canvas size override (default: 1920x1080)
              --out <dir>    Output directory (default: slides-out/ next to script)
              -h, --help     Show this help

            """,
        _ => Root,
    };
}

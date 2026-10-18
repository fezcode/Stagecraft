using System.Diagnostics;
using System.Globalization;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Render;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Plain;
using Stagecraft.Render.Timing;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Cli.Commands;

/// <summary>
/// <c>stagecraft render &lt;take&gt;</c>: the produced video (or <c>--plain</c>). With <c>--progress json</c>, stdout carries
/// only JSON lines (start, progress at most 10/s, done or error) for the Studio, human text goes to stderr, and closing
/// stdin cancels. Ctrl+C cancels too; a cancelled render kills FFmpeg and deletes the partial output.
/// </summary>
static class RenderCommand
{
    // Render error codes (runtime range).
    const string CodeSettings = "STG2601", CodeInput = "STG2602", CodeEncoder = "STG2603", CodeCancelled = "STG2604";

    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IRunnerCliServices services)
    {
        var json = false;
        if (args.TryGetOption("--progress", out var mode))
        {
            if (mode != "json")
            {
                stderr.WriteLine($"stagecraft render: --progress takes `json`, not `{mode}`.");
                return ExitCodes.ScriptError;
            }
            json = true;
        }
        var log = json ? stderr : stdout;
        var events = new JsonLines(stdout, json);
        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler onCtrlC = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += onCtrlC;
        if (json) WatchStdin(services.Stdin, cts);

        string? outPath = null;
        var created = false;
        var clock = Stopwatch.StartNew();
        try
        {
            return Render(args, log, events, services, cts.Token, out outPath, out created, clock);
        }
        catch (OperationCanceledException)
        {
            DeletePartial(outPath, created);
            stderr.WriteLine("stagecraft render: cancelled; the partial output was deleted.");
            events.Error(ExitCodes.Aborted, CodeCancelled, "Render cancelled");
            return ExitCodes.Aborted;
        }
        catch (RenderException ex)
        {
            DeletePartial(outPath, created);
            var (exit, code) = ex.Kind switch
            {
                RenderErrorKind.Settings => (ExitCodes.ScriptError, CodeSettings),
                RenderErrorKind.Input => (ExitCodes.Environment, CodeInput),
                _ => (ExitCodes.Environment, CodeEncoder),
            };
            stderr.WriteLine($"stagecraft render: error {code}: {ex.Message}");
            events.Error(exit, code, ex.Message);
            return exit;
        }
        catch (RunnerException ex) when (ex.Code.StartsWith("STG24", StringComparison.Ordinal))
        {
            stderr.WriteLine($"stagecraft render: error {ex.Code}: {ex.Message}");
            events.Error(ExitCodes.Environment, ex.Code, ex.Message);
            return ExitCodes.Environment;
        }
        finally
        {
            Console.CancelKeyPress -= onCtrlC;
        }
    }

    static int Render(CommandArgs args, TextWriter log, JsonLines events, IRunnerCliServices services, CancellationToken ct,
        out string? outPath, out bool created, Stopwatch clock)
    {
        outPath = null;
        created = false;
        var takeDir = Path.GetFullPath(string.IsNullOrEmpty(args.Script) ? "." : args.Script);
        var manifestPath = Path.Combine(takeDir, "take.json");
        var eventsPath = Path.Combine(takeDir, "events.jsonl");
        if (!File.Exists(manifestPath) || !File.Exists(eventsPath))
        {
            throw new RenderException(RenderErrorKind.Input, $"take.json or events.jsonl not found in '{takeDir}'");
        }
        TakeManifest manifest;
        IReadOnlyList<Timeline.Events.TakeEvent> takeEvents;
        try
        {
            manifest = TakeIo.ReadManifest(manifestPath);
            takeEvents = EventLogReader.ReadFile(eventsPath);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new RenderException(RenderErrorKind.Input, $"The take in '{takeDir}' is damaged: {ex.Message}", ex);
        }

        args.TryGetOption("--ffmpeg", out var explicitFfmpeg);
        var ffmpeg = services.LocateFfmpeg(string.IsNullOrWhiteSpace(explicitFfmpeg) ? null : explicitFfmpeg);

        var plain = args.Has("--plain");
        var format = FormatOf(args);
        outPath = args.TryGetOption("--out", out var outOpt)
            ? Path.GetFullPath(outOpt)
            : Path.Combine(takeDir, plain ? "plain.mp4" : format switch { "png-seq" => "frames", _ => "render." + format });
        created = format == "png-seq" ? !Directory.Exists(outPath) : !File.Exists(outPath);

        var srcWidth = manifest.Video?.Width ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[2] : 1600);
        var srcHeight = manifest.Video?.Height ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[3] : 960);
        var srcFps = manifest.Video?.Fps ?? 60.0;
        double? fps = null;
        if (args.TryGetOption("--fps", out var fpsStr))
        {
            if (!double.TryParse(fpsStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) || f <= 0 || f > 240)
            {
                throw new RenderException(RenderErrorKind.Settings, $"--fps must be a number between 0 and 240, not `{fpsStr}`");
            }
            fps = f;
        }

        var rawVideoPath = Path.Combine(takeDir, manifest.Video?.File ?? "raw.mkv");
        using var source = services.CreateRenderFrameSource(ffmpeg, rawVideoPath, srcWidth, srcHeight, srcFps, manifest.Video?.Frames ?? 0);
        var sink = services.CreateRenderVideoSink(ffmpeg, format, args.Has("--draft"));
        var completed = false;
        try
        {
            var progress = new Throttled(events, clock);
            if (plain)
            {
                events.Start(source.FrameCount, srcFps, outPath, format);
                var frames = PlainTakeRenderer.RenderTakeAsync(manifest, takeEvents, source, sink, outPath, ct, progress).GetAwaiter().GetResult();
                completed = true;
                log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Rendered {frames} frames ({srcWidth}x{srcHeight} @ {srcFps:0.##} fps) -> {outPath}"));
                events.Done(outPath, clock.Elapsed.TotalSeconds, []);
                return ExitCodes.Ok;
            }

            int? canvasW = null, canvasH = null;
            if (args.TryGetOption("--size", out var sizeOpt))
            {
                if (!TryParseSize(sizeOpt, out var sw, out var sh)) throw new RenderException(RenderErrorKind.Settings, $"--size must look like 1920x1080, not `{sizeOpt}`");
                (canvasW, canvasH) = (sw, sh);
            }
            var settings = new RenderSettings
            {
                PresetName = args.TryGetOption("--preset", out var presetOpt) ? presetOpt : null,
                ThemeOverride = args.TryGetOption("--theme", out var themeOpt) ? themeOpt : null,
                CanvasWidthOverride = canvasW,
                CanvasHeightOverride = canvasH,
                FpsOverride = fps,
                FromTimeSeconds = args.TryGetOption("--from", out var fromOpt) ? ParseTime(fromOpt, "--from") : null,
                ToTimeSeconds = args.TryGetOption("--to", out var toOpt) ? ParseTime(toOpt, "--to") : null,
                OnlySceneName = args.TryGetOption("--scene", out var sceneOpt) ? sceneOpt : null,
                Draft = args.Has("--draft"),
                Format = format,
                Codec = args.TryGetOption("--codec", out var codec) ? codec : "auto",
                KeepFootageScale = true,
                Script = ScriptInfo.Load(takeDir, manifest),
                SlideRenderer = Stagecraft.Slides.Rendering.SlideCompositor.RenderSlideDirective,
            };

            var compositor = new FrameCompositor(manifest, takeEvents, source, settings);
            events.Start(compositor.TotalFrames, compositor.Fps, outPath, format);
            var report = compositor.RenderFullVideoAsync(sink, takeDir, outPath, writePosterAndChapters: true, ct, progress).GetAwaiter().GetResult();
            completed = true;

            if (args.TryGetOption("--report", out var reportPath)) report.SaveJson(Path.GetFullPath(reportPath));
            else if (args.Has("--report")) report.SaveJson(Path.Combine(takeDir, "render-report.json"));

            foreach (var w in report.Warnings) log.WriteLine($"warning: {w}");
            log.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Rendered {report.FramesRendered} frames ({compositor.CanvasWidth}x{compositor.CanvasHeight} @ {compositor.Fps:0.##} fps, preset={compositor.Preset.Name}, {report.RenderFramesPerSecond:0.#} frames/s on {report.Workers} workers) -> {outPath}"));
            events.Done(outPath, clock.Elapsed.TotalSeconds, report.Warnings);
            return ExitCodes.Ok;
        }
        finally
        {
            if (!completed) sink.Abort();
            sink.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>--format, else the --out extension, else mp4.</summary>
    static string FormatOf(CommandArgs args)
    {
        if (args.TryGetOption("--format", out var f))
        {
            var lower = f.ToLowerInvariant();
            if (lower == "frames") return "png-seq";
            return EncoderArgs.Formats.Contains(lower)
                ? lower
                : throw new RenderException(RenderErrorKind.Settings, $"Unknown --format `{f}` (use {string.Join(", ", EncoderArgs.Formats)})");
        }
        if (args.TryGetOption("--out", out var o))
        {
            switch (Path.GetExtension(o).ToLowerInvariant())
            {
                case ".webm": return "webm";
                case ".gif": return "gif";
                case ".apng": return "apng";
                case "": return Directory.Exists(o) ? "png-seq" : "mp4";
            }
        }
        return "mp4";
    }

    static void WatchStdin(TextReader stdin, CancellationTokenSource cts)
    {
        var thread = new Thread(() =>
        {
            try
            {
                while (stdin.Read() >= 0)
                {
                    // keep reading until the parent closes the pipe
                }
            }
            catch (IOException)
            {
                // a broken pipe also means the parent is gone
            }
            catch (ObjectDisposedException)
            {
                // same
            }
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // the render already finished
            }
        })
        {
            IsBackground = true,
            Name = "render stdin watch",
        };
        thread.Start();
    }

    static void DeletePartial(string? path, bool created)
    {
        if (path is null || !created) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
        catch (UnauthorizedAccessException)
        {
            // best effort
        }
    }

    static bool TryParseSize(string text, out int w, out int h)
    {
        w = 0;
        h = 0;
        var parts = text.Split('x', 'X');
        return parts.Length == 2 &&
               int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out w) &&
               int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out h) &&
               w is >= 16 and <= 8192 && h is >= 16 and <= 8192;
    }

    static double ParseTime(string text, string option)
    {
        var s = text.Trim();
        double v;
        var ok = s.EndsWith("ms", StringComparison.OrdinalIgnoreCase)
            ? double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out v) && (v /= 1000) >= 0
            : s.EndsWith('s')
                ? double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        return ok && v >= 0 ? v : throw new RenderException(RenderErrorKind.Settings, $"{option} must be a time like 2.5s or 1500ms, not `{text}`");
    }

    /// <summary>Progress at most ten times a second (plus the last frame).</summary>
    sealed class Throttled(JsonLines events, Stopwatch clock) : IProgress<RenderProgress>
    {
        double last = -1;

        public void Report(RenderProgress value)
        {
            var now = clock.Elapsed.TotalSeconds;
            if (value.Frame < value.Frames && now - last < 0.1) return;
            last = now;
            events.Progress(value);
        }
    }
}

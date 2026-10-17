using System.Globalization;
using Stagecraft.Capture.Ffmpeg;
using Stagecraft.Render.Compositor;
using Stagecraft.Render.Plain;
using Stagecraft.Render.VideoIo;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Cli.Commands;

static class RenderCommand
{
    public static int Run(CommandArgs args, TextWriter stdout, TextWriter stderr, IRunnerCliServices services)
    {
        var takeDir = Path.GetFullPath(args.Script);
        var manifestPath = Path.Combine(takeDir, "take.json");
        var eventsPath = Path.Combine(takeDir, "events.jsonl");

        if (!File.Exists(manifestPath) || !File.Exists(eventsPath))
        {
            stderr.WriteLine($"stagecraft render: take manifest or events.jsonl not found in '{takeDir}'.");
            return ExitCodes.ScriptError;
        }

        var manifest = TakeIo.ReadManifest(manifestPath);
        var events = EventLogReader.ReadFile(eventsPath);

        args.TryGetOption("--ffmpeg", out var explicitFfmpeg);
        FfmpegInfo ffmpegInfo;
        try
        {
            ffmpegInfo = services.LocateFfmpeg(string.IsNullOrWhiteSpace(explicitFfmpeg) ? null : explicitFfmpeg);
        }
        catch (RunnerException ex) when (ex.Code.StartsWith("STG24", StringComparison.Ordinal))
        {
            stderr.WriteLine($"stagecraft render: error {ex.Code}: {ex.Message}");
            return ExitCodes.Environment;
        }

        var format = args.TryGetOption("--format", out var fmtOpt) ? fmtOpt.ToLowerInvariant() : "mp4";
        var defaultOutName = format switch
        {
            "webm" => "render.webm",
            "gif" => "render.gif",
            "png-seq" => "frames",
            _ => args.Has("--plain") ? "plain.mp4" : "render.mp4",
        };
        var outPath = args.TryGetOption("--out", out var outOpt)
            ? Path.GetFullPath(outOpt)
            : Path.Combine(takeDir, defaultOutName);

        var srcWidth = manifest.Video?.Width ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[2] : 1600);
        var srcHeight = manifest.Video?.Height ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[3] : 960);
        var fps = manifest.Video?.Fps ?? 60.0;
        if (args.TryGetOption("--fps", out var fpsStr) &&
            double.TryParse(fpsStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps) &&
            parsedFps > 0)
        {
            fps = parsedFps;
        }

        var rawVideoPath = Path.Combine(takeDir, manifest.Video?.File ?? "raw.mkv");
        using var frameSource = services.CreateRenderFrameSource(ffmpegInfo, rawVideoPath, srcWidth, srcHeight, fps, manifest.Video?.Frames ?? 30);
        var sink = services.CreateRenderVideoSink(ffmpegInfo, format, args.Has("--draft"));
        try
        {
            if (args.Has("--plain"))
            {
                var framesRendered = PlainTakeRenderer.RenderTakeAsync(manifest, events, frameSource, sink, outPath, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();

                stdout.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Rendered {framesRendered} frames ({srcWidth}x{srcHeight} @ {fps:0.##} fps) -> {outPath}"));
                return ExitCodes.Ok;
            }

            int? canvasW = null;
            int? canvasH = null;
            if (args.TryGetOption("--size", out var sizeOpt) && TryParseSize(sizeOpt, out var sw, out var sh))
            {
                canvasW = sw;
                canvasH = sh;
            }

            var settings = new RenderSettings
            {
                PresetName = args.TryGetOption("--preset", out var presetOpt) ? presetOpt : "screen-studio",
                CanvasWidthOverride = canvasW,
                CanvasHeightOverride = canvasH,
                FpsOverride = fps,
                FromTimeSeconds = args.TryGetOption("--from", out var fromOpt) ? ParseTimeOption(fromOpt) : null,
                ToTimeSeconds = args.TryGetOption("--to", out var toOpt) ? ParseTimeOption(toOpt) : null,
                OnlySceneName = args.TryGetOption("--scene", out var sceneOpt) ? sceneOpt : null,
                Draft = args.Has("--draft"),
                SlideRenderer = Stagecraft.Slides.Rendering.SlideCompositor.RenderSlideDirective,
            };

            var compositor = new FrameCompositor(manifest, events, frameSource, settings);
            var report = compositor.RenderFullVideoAsync(sink, takeDir, outPath, writePosterAndChapters: true, CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            if (args.TryGetOption("--report", out var reportPath))
            {
                report.SaveJson(Path.GetFullPath(reportPath));
            }
            else if (args.Has("--report"))
            {
                report.SaveJson(Path.Combine(takeDir, "render-report.json"));
            }

            stdout.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Rendered {report.FramesRendered} frames ({compositor.CanvasWidth}x{compositor.CanvasHeight} @ {compositor.Fps:0.##} fps, preset={compositor.Preset.Name}) -> {outPath}"));
            return ExitCodes.Ok;
        }
        finally
        {
            sink.DisposeAsync().AsTask().GetAwaiter().GetResult();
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
               w > 0 && h > 0;
    }

    static double? ParseTimeOption(string text)
    {
        var s = text.Trim();
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(s[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms))
        {
            return ms / 1000.0;
        }
        if (s.EndsWith('s') &&
            double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec))
        {
            return sec;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) ? plain : null;
    }
}

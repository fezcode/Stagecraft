using System.Globalization;
using Stagecraft.Capture.Ffmpeg;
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

        var width = manifest.Video?.Width ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[2] : 1600);
        var height = manifest.Video?.Height ?? (manifest.Capture?.RectScreen.Count >= 4 ? manifest.Capture.RectScreen[3] : 960);
        var fps = manifest.Video?.Fps ?? 60.0;
        if (args.TryGetOption("--fps", out var fpsStr) &&
            double.TryParse(fpsStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFps) &&
            parsedFps > 0)
        {
            fps = parsedFps;
        }

        var rawVideoPath = Path.Combine(takeDir, manifest.Video?.File ?? "raw.mkv");
        using var frameSource = services.CreateRenderFrameSource(ffmpegInfo, rawVideoPath, width, height, fps, manifest.Video?.Frames ?? 30);
        var sink = services.CreateRenderVideoSink(ffmpegInfo, format, args.Has("--draft"));
        try
        {
            var framesRendered = PlainTakeRenderer.RenderTakeAsync(manifest, events, frameSource, sink, outPath, CancellationToken.None)
                .GetAwaiter()
                .GetResult();

            stdout.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Rendered {framesRendered} frames ({width}x{height} @ {fps:0.##} fps) -> {outPath}"));
            return ExitCodes.Ok;
        }
        finally
        {
            sink.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }
}

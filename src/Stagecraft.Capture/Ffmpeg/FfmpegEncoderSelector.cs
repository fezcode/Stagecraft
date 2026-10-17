using System.Globalization;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Capture.Ffmpeg;

public sealed record EncoderChoice(
    string EncoderName,
    string PixelFormat,
    IReadOnlyList<string> Arguments,
    string ArgumentsString);

/// <summary>
/// Selects the H.264 encoder (<c>auto | nvenc | amf | qsv | x264</c>) and constructs the FFmpeg rawvideo stdin
/// arguments (spec 02 §5.6). Raw takes use a short GOP (keyframe every fps/2 frames, at most 30) and no B-frames,
/// so the renderer and the Studio can seek to any frame quickly (spec 03 §2).
/// </summary>
public static class FfmpegEncoderSelector
{
    const int MaxGop = 30;

    static readonly string[] AutoPriority = ["h264_nvenc", "h264_amf", "h264_qsv", "libx264"];

    static readonly Dictionary<string, string> ModeToEncoder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nvenc"] = "h264_nvenc",
        ["h264_nvenc"] = "h264_nvenc",
        ["amf"] = "h264_amf",
        ["h264_amf"] = "h264_amf",
        ["qsv"] = "h264_qsv",
        ["h264_qsv"] = "h264_qsv",
        ["x264"] = "libx264",
        ["libx264"] = "libx264",
    };

    /// <summary>Every accepted <c>--encoder</c> value.</summary>
    public static IReadOnlyList<string> KnownModes { get; } =
        ["auto", "nvenc", "amf", "qsv", "x264", "h264_nvenc", "h264_amf", "h264_qsv", "libx264"];

    public static bool IsKnownMode(string? mode) =>
        mode is not null && (string.Equals(mode.Trim(), "auto", StringComparison.OrdinalIgnoreCase) || ModeToEncoder.ContainsKey(mode.Trim()));

    /// <summary>Keyframe interval for raw takes: half a second of frames, capped at 30.</summary>
    public static int GopFor(double fps) => Math.Clamp((int)Math.Round(fps / 2.0), 1, MaxGop);

    public static EncoderChoice Select(string requestedMode, FfmpegInfo ffmpeg, int width, int height, double fps, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(ffmpeg);
        return Select(requestedMode, ffmpeg.AvailableEncoders, width, height, fps, outputPath, ffmpeg.Yuv444Encoders, ffmpeg.ProbeErrors);
    }

    public static EncoderChoice Select(
        string requestedMode,
        IReadOnlySet<string> availableEncoders,
        int width,
        int height,
        double fps,
        string outputPath,
        IReadOnlySet<string>? yuv444Encoders = null,
        IReadOnlyDictionary<string, string>? probeErrors = null)
    {
        ArgumentNullException.ThrowIfNull(availableEncoders);
        var mode = (requestedMode ?? "auto").Trim();
        if (!IsKnownMode(mode))
        {
            throw new RunnerException("STG2406", $"Unknown encoder '{requestedMode}'. Valid values: {string.Join(", ", KnownModes)}.");
        }

        string encoderName;
        if (string.Equals(mode, "auto", StringComparison.OrdinalIgnoreCase))
        {
            encoderName = AutoPriority.FirstOrDefault(availableEncoders.Contains)
                          ?? throw new RunnerException("STG2406", "No working H.264 encoder was found in FFmpeg.");
        }
        else
        {
            encoderName = ModeToEncoder[mode];
            if (!availableEncoders.Contains(encoderName))
            {
                var why = probeErrors is not null && probeErrors.TryGetValue(encoderName, out var err) ? $": {err}" : ".";
                throw new RunnerException("STG2406", $"Encoder {encoderName} does not work with this FFmpeg/GPU{why} Try --encoder auto.");
            }
        }

        var fpsStr = fps.ToString("0.###", CultureInfo.InvariantCulture);
        var gop = GopFor(fps).ToString(CultureInfo.InvariantCulture);
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-f", "rawvideo",
            "-pix_fmt", "bgra",
            "-s", $"{width}x{height}",
            "-r", fpsStr,
            "-i", "-",
        };

        // yuv444p preserves crisp 1px UI text and also allows odd window dimensions without chroma subsampling errors
        var supports444 = yuv444Encoders?.Contains(encoderName) ?? encoderName is "h264_nvenc" or "libx264";
        var pixFmt = supports444 ? "yuv444p" : "yuv420p";

        switch (encoderName)
        {
            case "h264_nvenc":
                args.AddRange(["-c:v", "h264_nvenc", "-preset", "p4", "-tune", "ll", "-rc", "constqp", "-qp", "16"]);
                break;
            case "h264_amf":
                args.AddRange(["-c:v", "h264_amf", "-rc", "cqp", "-qp_i", "16", "-qp_p", "16"]);
                break;
            case "h264_qsv":
                args.AddRange(["-c:v", "h264_qsv", "-global_quality", "16"]);
                break;
            default:
                args.AddRange(["-c:v", "libx264", "-preset", "ultrafast", "-crf", "14"]);
                break;
        }
        args.AddRange(["-g", gop, "-bf", "0", "-pix_fmt", pixFmt]);

        args.Add(outputPath);

        var joined = string.Join(" ", args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));
        return new EncoderChoice(encoderName, pixFmt, args, joined);
    }
}

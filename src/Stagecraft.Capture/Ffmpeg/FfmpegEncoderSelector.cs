using System.Globalization;

namespace Stagecraft.Capture.Ffmpeg;

public sealed record EncoderChoice(
    string EncoderName,
    string PixelFormat,
    IReadOnlyList<string> Arguments,
    string ArgumentsString);

/// <summary>
/// Selects the H.264 encoder (<c>auto | nvenc | amf | qsv | x264</c>) and constructs the FFmpeg rawvideo stdin
/// arguments (spec 02 §5.6).
/// </summary>
public static class FfmpegEncoderSelector
{
    static readonly string[] AutoPriority =
    [
        "h264_nvenc",
        "h264_amf",
        "h264_qsv",
        "libx264",
    ];

    public static EncoderChoice Select(
        string requestedMode,
        IReadOnlySet<string> availableEncoders,
        int width,
        int height,
        double fps,
        string outputPath)
    {
        ArgumentNullException.ThrowIfNull(availableEncoders);
        var mode = (requestedMode ?? "auto").Trim().ToLowerInvariant();

        var encoderName = mode switch
        {
            "nvenc" or "h264_nvenc" => "h264_nvenc",
            "amf" or "h264_amf" => "h264_amf",
            "qsv" or "h264_qsv" => "h264_qsv",
            "x264" or "libx264" => "libx264",
            _ => AutoPriority.FirstOrDefault(availableEncoders.Contains) ?? "libx264",
        };

        var fpsStr = fps.ToString("0.###", CultureInfo.InvariantCulture);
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
        var pixFmt = encoderName is "h264_nvenc" or "libx264" ? "yuv444p" : "yuv420p";

        switch (encoderName)
        {
            case "h264_nvenc":
                args.AddRange(["-c:v", "h264_nvenc", "-preset", "p4", "-tune", "ll", "-rc", "constqp", "-qp", "16", "-pix_fmt", pixFmt]);
                break;
            case "h264_amf":
                args.AddRange(["-c:v", "h264_amf", "-rc", "cqp", "-qp_i", "16", "-qp_p", "16", "-pix_fmt", pixFmt]);
                break;
            case "h264_qsv":
                args.AddRange(["-c:v", "h264_qsv", "-global_quality", "16", "-pix_fmt", pixFmt]);
                break;
            default:
                args.AddRange(["-c:v", "libx264", "-preset", "ultrafast", "-crf", "14", "-pix_fmt", pixFmt]);
                break;
        }

        args.Add(outputPath);

        var joined = string.Join(" ", args.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));
        return new EncoderChoice(encoderName, pixFmt, args, joined);
    }
}

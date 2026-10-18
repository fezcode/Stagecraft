using System.Globalization;

namespace Stagecraft.Render.VideoIo;

/// <summary>Encoders an FFmpeg build offers (from <c>-encoders</c>, NVENC verified by a test encode).</summary>
public sealed record FfmpegCapabilities(bool Nvenc, bool X264, bool Vp9, bool SvtAv1)
{
    public static FfmpegCapabilities SoftwareOnly { get; } = new(false, true, true, false);
}

/// <summary>FFmpeg command lines for every output format (spec 03 Â§11). Pure, so the arguments are unit-tested.</summary>
public static class EncoderArgs
{
    /// <summary>Formats the sink writes; <c>png-seq</c> needs no FFmpeg.</summary>
    public static IReadOnlyList<string> Formats { get; } = ["mp4", "webm", "gif", "apng", "png-seq"];

    /// <summary>BT.709 limited range: matrix used for the RGBâ†’YUV conversion and the tags written into the stream.</summary>
    const string Bt709Convert = "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p," +
                                "setparams=range=tv:color_primaries=bt709:color_trc=bt709:colorspace=bt709";

    static readonly string[] Bt709Tags = ["-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv"];

    public static IReadOnlyList<string> Build(
        string format,
        int width,
        int height,
        double fps,
        bool draft,
        string outputPath,
        FfmpegCapabilities caps,
        RenderOutputOptions? options = null,
        string? chaptersFile = null)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(caps);
        options ??= new RenderOutputOptions();
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{width}x{height}",
            "-r", fps.ToString("0.###", CultureInfo.InvariantCulture), "-i", "-",
        };
        var even = width % 2 == 0 && height % 2 == 0 ? "" : "pad=ceil(iw/2)*2:ceil(ih/2)*2,";

        switch (format.ToLowerInvariant())
        {
            case "mp4":
            {
                if (chaptersFile is not null)
                {
                    args.AddRange(["-f", "ffmetadata", "-i", chaptersFile, "-map", "0:v", "-map_metadata", "1", "-map_chapters", "1"]);
                }
                args.AddRange(["-vf", $"{even}{Bt709Convert}"]);
                var codec = options.Codec.ToLowerInvariant();
                var nvenc = codec == "nvenc" || (codec == "auto" && caps.Nvenc);
                if (nvenc)
                {
                    args.AddRange(draft
                        ? ["-c:v", "h264_nvenc", "-preset", "p1", "-rc", "vbr", "-cq", "26", "-b:v", "0"]
                        : ["-c:v", "h264_nvenc", "-preset", "p7", "-tune", "hq", "-rc", "vbr", "-cq", "19", "-b:v", "0", "-profile:v", "high"]);
                }
                else
                {
                    args.AddRange(draft
                        ? ["-c:v", "libx264", "-preset", "ultrafast", "-crf", "23"]
                        : ["-c:v", "libx264", "-preset", "slow", "-crf", "18", "-profile:v", "high"]);
                }
                args.AddRange(Bt709Tags);
                args.AddRange(["-movflags", "+faststart"]);
                if (options.Title is { Length: > 0 } title) args.AddRange(["-metadata", $"title={title}"]);
                break;
            }
            case "webm":
            {
                args.AddRange(["-vf", $"{even}{Bt709Convert}"]);
                var av1 = options.Codec.Equals("av1", StringComparison.OrdinalIgnoreCase);
                if (av1 && !caps.SvtAv1) throw new RenderException(RenderErrorKind.Settings, "This FFmpeg build has no libsvtav1 encoder; use --codec vp9");
                args.AddRange(av1
                    ? ["-c:v", "libsvtav1", "-preset", draft ? "10" : "6", "-crf", draft ? "40" : "32"]
                    : ["-c:v", "libvpx-vp9", "-crf", draft ? "38" : "30", "-b:v", "0", "-row-mt", "1", "-deadline", draft ? "realtime" : "good",
                       "-cpu-used", draft ? "8" : "2"]);
                args.AddRange(Bt709Tags);
                break;
            }
            case "gif":
                // One palette over the whole clip, weighted to what changes (stats_mode=diff), then error-diffusion dithering.
                args.AddRange(["-vf", "split[a][b];[a]palettegen=stats_mode=diff:max_colors=256[p];[b][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle",
                    "-loop", "0"]);
                break;
            case "apng":
                args.AddRange(["-c:v", "apng", "-pix_fmt", "rgba", "-plays", "0", "-f", "apng"]);
                break;
            default:
                throw new RenderException(RenderErrorKind.Settings,
                    $"Unknown output format '{format}' (use {string.Join(", ", Formats)})");
        }
        args.Add(outputPath);
        return args;
    }

    /// <summary>An <c>ffmetadata</c> document with one chapter per mark, each ending where the next begins.</summary>
    public static string ChapterMetadata(IReadOnlyList<ChapterMark> chapters, double durationSeconds, string? title)
    {
        ArgumentNullException.ThrowIfNull(chapters);
        var sb = new System.Text.StringBuilder(";FFMETADATA1\n");
        if (title is { Length: > 0 }) sb.Append("title=").Append(Escape(title)).Append('\n');
        for (var i = 0; i < chapters.Count; i++)
        {
            var start = (long)Math.Round(chapters[i].OutputTimeSeconds * 1000);
            var end = (long)Math.Round((i + 1 < chapters.Count ? chapters[i + 1].OutputTimeSeconds : durationSeconds) * 1000);
            sb.Append(CultureInfo.InvariantCulture, $"[CHAPTER]\nTIMEBASE=1/1000\nSTART={start}\nEND={Math.Max(start + 1, end)}\ntitle={Escape(chapters[i].Title)}\n");
        }
        return sb.ToString();

        static string Escape(string s) => s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("=", "\\=", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal).Replace("#", "\\#", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    }
}

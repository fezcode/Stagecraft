using System.Collections.Concurrent;

namespace Stagecraft.Capture.Ffmpeg;

/// <summary>What a real test encode found: working encoders, the ones that accept yuv444p, and failure output.</summary>
public sealed record EncoderProbeResult(
    IReadOnlySet<string> Working,
    IReadOnlySet<string> Yuv444,
    IReadOnlyDictionary<string, string> Errors);

/// <summary>
/// Runs a 1-frame test encode per H.264 candidate (<c>lavfi color → -f null</c>). Listing <c>-encoders</c> is not
/// enough: NVENC/AMF/QSV are compiled into most builds but fail without the matching GPU and driver.
/// </summary>
public static class FfmpegEncoderProbe
{
    public static IReadOnlyList<string> Candidates { get; } = ["h264_nvenc", "h264_amf", "h264_qsv", "libx264"];

    public static string TestEncodeArguments(string encoder, string pixelFormat) =>
        $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=256x256:r=30 -frames:v 1 -c:v {encoder} -pix_fmt {pixelFormat} -f null -";

    public static EncoderProbeResult Run(IFfmpegProbeBackend probe, string exePath)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var working = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var yuv444 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var encoder in Candidates)
        {
            var (code444, _, err444) = probe.RunProcess(exePath, TestEncodeArguments(encoder, "yuv444p"), 15000);
            if (code444 == 0)
            {
                working.Add(encoder);
                yuv444.Add(encoder);
                continue;
            }
            var (code420, _, err420) = probe.RunProcess(exePath, TestEncodeArguments(encoder, "yuv420p"), 15000);
            if (code420 == 0)
            {
                working.Add(encoder);
            }
            else
            {
                var message = string.IsNullOrWhiteSpace(err420) ? err444 : err420;
                errors[encoder] = string.IsNullOrWhiteSpace(message) ? $"exit code {code420}" : message.Trim();
            }
        }
        return new EncoderProbeResult(working, yuv444, errors);
    }
}

/// <summary>Caches encoder probe results per ffmpeg path and file time (probing takes seconds with GPU encoders).</summary>
public sealed class FfmpegProbeCache
{
    readonly ConcurrentDictionary<(string Path, DateTime LastWrite), Lazy<EncoderProbeResult>> entries = new();

    public static FfmpegProbeCache Shared { get; } = new();

    public EncoderProbeResult GetOrProbe(string exePath, DateTime lastWriteUtc, Func<EncoderProbeResult> probe)
    {
        ArgumentNullException.ThrowIfNull(exePath);
        ArgumentNullException.ThrowIfNull(probe);
        var key = (Path.GetFullPath(exePath).ToUpperInvariant(), lastWriteUtc);
        return entries.GetOrAdd(key, _ => new Lazy<EncoderProbeResult>(probe, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }
}

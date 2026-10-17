using System.Diagnostics;

namespace Stagecraft.Studio.Workspace;

/// <summary>
/// Pulls single frames out of a take's raw video with FFmpeg for the preview. Only the latest request matters:
/// a newer request cancels the one in flight, so scrubbing never queues up stale decodes.
/// </summary>
public sealed class FramePreview(Func<string?> locateFfmpeg)
{
    CancellationTokenSource? inflight;

    /// <summary>PNG bytes of the frame shown at <paramref name="seconds"/>, or null if it was superseded or failed.</summary>
    public async Task<byte[]?> FrameAtAsync(string video, double seconds)
    {
        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref inflight, cts);
        if (previous is not null) await previous.CancelAsync().ConfigureAwait(false);
        var ffmpeg = locateFfmpeg();
        if (ffmpeg is null || !File.Exists(video)) return null;
        try
        {
            // Debounce: a scrub that keeps moving only decodes where it stops.
            await Task.Delay(40, cts.Token).ConfigureAwait(false);
            return await DecodeAsync(ffmpeg, video, seconds, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    static async Task<byte[]?> DecodeAsync(string ffmpeg, string video, double seconds, CancellationToken ct)
    {
        var info = new ProcessStartInfo(ffmpeg)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-v", "error", "-ss", Math.Max(0, seconds).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), "-i", video, "-frames:v", "1", "-f", "image2pipe", "-c:v", "png", "-" })
        {
            info.ArgumentList.Add(a);
        }
        using var process = Process.Start(info);
        if (process is null) return null;
        using var registration = ct.Register(() =>
        {
            // This decoder is our own child process; stopping it is safe.
            try { process.Kill(); }
            catch (InvalidOperationException) { }
        });
        using var buffer = new MemoryStream();
        var drain = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.StandardOutput.BaseStream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        await process.WaitForExitAsync(ct).ConfigureAwait(false);
        await drain.ConfigureAwait(false);
        return process.ExitCode == 0 && buffer.Length > 0 ? buffer.ToArray() : null;
    }
}

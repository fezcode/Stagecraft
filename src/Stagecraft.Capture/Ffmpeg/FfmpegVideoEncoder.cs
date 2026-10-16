using System.Diagnostics;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Capture.Ffmpeg;

/// <summary>
/// Streams tightly-packed BGRA8 frames over stdin to an <c>ffmpeg.exe</c> child process to produce <c>raw.mkv</c>
/// (spec 02 §5.6).
/// </summary>
public sealed class FfmpegVideoEncoder(
    FfmpegInfo ffmpegInfo,
    string requestedEncoderMode = "auto") : IVideoEncoder
{
    Process? process;
    Stream? stdinStream;
    Task<string>? stderrTask;

    public string EncoderName { get; private set; } = "libx264";

    public string PixelFormat { get; private set; } = "yuv444p";

    public int FramesWritten { get; private set; }

    public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ffmpegInfo);
        var choice = FfmpegEncoderSelector.Select(requestedEncoderMode, ffmpegInfo.AvailableEncoders, width, height, fps, outputPath);
        EncoderName = choice.EncoderName;
        PixelFormat = choice.PixelFormat;

        var psi = new ProcessStartInfo(ffmpegInfo.ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var arg in choice.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        process = Process.Start(psi)
            ?? throw new RunnerException("STG2402", $"Failed to start FFmpeg encoder process: {ffmpegInfo.ExePath}");
        stdinStream = process.StandardInput.BaseStream;
        stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task WriteFrameAsync(ReadOnlyMemory<byte> bgraBytes, CancellationToken ct = default)
    {
        if (stdinStream is null)
        {
            throw new InvalidOperationException("Encoder has not been started.");
        }

        await stdinStream.WriteAsync(bgraBytes, ct).ConfigureAwait(false);
        FramesWritten++;
    }

    public async Task CompleteAsync(CancellationToken ct = default)
    {
        if (stdinStream is not null)
        {
            try
            {
                await stdinStream.FlushAsync(ct).ConfigureAwait(false);
                stdinStream.Close();
            }
            catch
            {
                // Ignore broken pipe if ffmpeg exited early; stderr check below surfaces the cause
            }
            stdinStream = null;
        }

        if (process is not null)
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            var err = stderrTask is not null ? await stderrTask.ConfigureAwait(false) : "";
            if (process.ExitCode != 0)
            {
                throw new RunnerException("STG2402", $"FFmpeg encoder exited with code {process.ExitCode}: {err.Trim()}");
            }
            process.Dispose();
            process = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            if (process is { HasExited: false })
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
            }
            process?.Dispose();
            process = null;
        }
    }
}

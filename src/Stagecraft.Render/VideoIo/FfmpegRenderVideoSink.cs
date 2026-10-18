using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Stagecraft.Render.VideoIo;

/// <summary>
/// Encodes rendered frames with FFmpeg (rawvideo over stdin) into MP4, WebM, GIF or APNG, or writes a PNG sequence.
/// FFmpeg's exit code is checked and its stderr is kept, so a failed encode is an error with FFmpeg's own message and
/// never a silent 0-byte file.
/// </summary>
public sealed class FfmpegRenderVideoSink(string ffmpegExePath, string format = "mp4", bool draft = false) : IRenderVideoSink
{
    static readonly ConcurrentDictionary<string, FfmpegCapabilities> CapabilityCache = new(StringComparer.OrdinalIgnoreCase);

    FfmpegProcess? process;
    Stream? stdin;
    string outputPath = "";
    string? chaptersFile;
    RenderOutputOptions options = new();

    public int FramesWritten { get; private set; }

    public void Configure(RenderOutputOptions options) => this.options = options ?? new RenderOutputOptions();

    /// <summary>Kept for callers that built arguments directly; uses software encoders only.</summary>
    public static IReadOnlyList<string> BuildEncoderArgs(int width, int height, double fps, string format, bool draft, string outputPath) =>
        EncoderArgs.Build(format, width, height, fps, draft, outputPath, FfmpegCapabilities.SoftwareOnly);

    bool IsPngSequence => format.Equals("png-seq", StringComparison.OrdinalIgnoreCase) || format.Equals("frames", StringComparison.OrdinalIgnoreCase);

    public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
    {
        this.outputPath = outputPath;
        FramesWritten = 0;

        if (IsPngSequence)
        {
            Directory.CreateDirectory(outputPath);
            return Task.CompletedTask;
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (format.Equals("mp4", StringComparison.OrdinalIgnoreCase) && options.Chapters.Count > 0)
        {
            chaptersFile = outputPath + ".chapters.ffmeta";
            File.WriteAllText(chaptersFile, EncoderArgs.ChapterMetadata(options.Chapters, options.DurationSeconds, options.Title));
        }

        var caps = Probe(ffmpegExePath);
        var args = EncoderArgs.Build(format, width, height, fps, draft, outputPath, caps, options, chaptersFile);
        process = FfmpegProcess.Start(ffmpegExePath, args, stdin: true, stdout: false);
        stdin = process.Stdin;
        return Task.CompletedTask;
    }

    public async Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (IsPngSequence)
        {
            SaveFramePng(frame, Path.Combine(outputPath, $"frame_{FramesWritten:D5}.png"));
            FramesWritten++;
            return;
        }

        if (stdin is null) throw new InvalidOperationException("StartAsync was not called");
        try
        {
            await stdin.WriteAsync(frame.BgraPixels, ct).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            throw Failure("stopped accepting frames", ex);
        }
        FramesWritten++;
    }

    public async Task CompleteAsync(CancellationToken ct = default)
    {
        if (process is null) return;
        try
        {
            if (stdin is not null)
            {
                try
                {
                    await stdin.FlushAsync(ct).ConfigureAwait(false);
                    stdin.Close();
                }
                catch (IOException ex)
                {
                    throw Failure("failed while finishing", ex);
                }
                stdin = null;
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            process.WaitForExit(5000);
            if (process.ExitCode != 0) throw Failure($"exited with code {process.ExitCode}");
            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0) throw Failure("produced no output");
        }
        finally
        {
            process.Dispose();
            process = null;
            if (chaptersFile is not null)
            {
                TryDelete(chaptersFile);
                chaptersFile = null;
            }
        }
    }

    RenderException Failure(string what, Exception? inner = null)
    {
        process?.WaitForExit(5000);
        var tail = process?.StderrTail() ?? "";
        return new RenderException(RenderErrorKind.Encoder,
            $"FFmpeg {what} while writing '{outputPath}' ({format}). FFmpeg said:{Environment.NewLine}{tail}", inner);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // best effort: a leftover metadata file is harmless
        }
        catch (UnauthorizedAccessException)
        {
            // same
        }
    }

    /// <summary>What this FFmpeg can encode (cached per executable). NVENC is only reported when a test encode succeeds.</summary>
    public static FfmpegCapabilities Probe(string ffmpegExe) => CapabilityCache.GetOrAdd(ffmpegExe, exe =>
    {
        string list;
        using (var p = FfmpegProcess.Start(exe, ["-hide_banner", "-encoders"], stdin: false, stdout: true))
        {
            list = p.Stdout!.ReadToEndAsStringSafe();
            p.WaitForExit(10_000);
        }
        var nvenc = list.Contains("h264_nvenc", StringComparison.Ordinal) && NvencWorks(exe);
        return new FfmpegCapabilities(nvenc, list.Contains("libx264", StringComparison.Ordinal),
            list.Contains("libvpx-vp9", StringComparison.Ordinal), list.Contains("libsvtav1", StringComparison.Ordinal));
    });

    static bool NvencWorks(string exe)
    {
        using var p = FfmpegProcess.Start(exe,
            ["-hide_banner", "-loglevel", "error", "-nostdin", "-f", "lavfi", "-i", "color=c=black:s=256x256:d=0.1", "-c:v", "h264_nvenc", "-f", "null", "-"],
            stdin: false, stdout: false);
        return p.WaitForExit(20_000) && p.ExitCode == 0;
    }

    public static void SaveFramePng(RawCanvasFrame frame, string filePath)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var handle = GCHandle.Alloc(frame.BgraPixels, GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), frame.Width * 4);
            using var data = pixmap.Encode(SKEncodedImageFormat.Png, 100) ?? throw new RenderException(RenderErrorKind.Encoder, $"Could not encode PNG '{filePath}'");
            using var fs = File.Create(filePath);
            data.SaveTo(fs);
        }
        finally
        {
            handle.Free();
        }
    }

    public void Abort()
    {
        process?.Kill();
        process?.WaitForExit(5000);
        process?.Dispose();
        process = null;
        stdin = null;
        if (chaptersFile is not null)
        {
            TryDelete(chaptersFile);
            chaptersFile = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (process is null) return;
        try
        {
            stdin?.Close();
        }
        catch (IOException)
        {
            // the encoder already failed; CompleteAsync reported it
        }
        stdin = null;
        await Task.Run(() => process?.WaitForExit(5000)).ConfigureAwait(false);
        process?.Dispose();
        process = null;
    }
}

internal static class StreamExtensions
{
    public static string ReadToEndAsStringSafe(this Stream stream)
    {
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

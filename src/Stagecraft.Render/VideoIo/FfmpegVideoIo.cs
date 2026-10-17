using System.Diagnostics;
using System.Globalization;
using SkiaSharp;

namespace Stagecraft.Render.VideoIo;

/// <summary>
/// FFmpeg-backed decoder (<see cref="FfmpegVideoFrameSource"/>) and multi-format encoder (<see cref="FfmpegRenderVideoSink"/>)
/// supporting MP4 (H.264), WebM (VP9/AV1), GIF (with palettegen/paletteuse), and PNG sequences (spec 02 §10, spec 03 §2, §11).
/// </summary>
public sealed class FfmpegVideoFrameSource : IVideoFrameSource
{
    readonly IReadOnlyList<RawCanvasFrame> decodedFrames;

    public FfmpegVideoFrameSource(string ffmpegExePath, string videoFilePath, int width, int height, double fps, int expectedFrames = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegExePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoFilePath);
        Width = width;
        Height = height;
        Fps = fps;
        decodedFrames = DecodeAllFrames(ffmpegExePath, videoFilePath, width, height, expectedFrames);
    }

    public int Width { get; }
    public int Height { get; }
    public double Fps { get; }
    public int FrameCount => decodedFrames.Count;

    public RawCanvasFrame GetFrameAtIndex(int frameIndex)
    {
        if (decodedFrames.Count == 0)
        {
            return RawCanvasFrame.CreateSolid(Width, Height, 20, 20, 24);
        }
        var clamped = Math.Clamp(frameIndex, 0, decodedFrames.Count - 1);
        return decodedFrames[clamped];
    }

    static List<RawCanvasFrame> DecodeAllFrames(string ffmpegExe, string videoPath, int width, int height, int fallbackFrames)
    {
        var list = new List<RawCanvasFrame>();
        if (!File.Exists(videoPath) || !File.Exists(ffmpegExe))
        {
            var count = Math.Max(1, fallbackFrames);
            for (var i = 0; i < count; i++)
            {
                list.Add(RawCanvasFrame.CreateSolid(width, height, 24, 24, 28));
            }
            return list;
        }

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegExe,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("rawvideo");
        psi.ArgumentList.Add("-pix_fmt");
        psi.ArgumentList.Add("bgra");
        psi.ArgumentList.Add("-");

        using var proc = Process.Start(psi);
        if (proc is null) return list;

        var frameByteCount = width * height * 4;
        var stream = proc.StandardOutput.BaseStream;
        while (true)
        {
            var buf = new byte[frameByteCount];
            var totalRead = 0;
            while (totalRead < frameByteCount)
            {
                var n = stream.Read(buf, totalRead, frameByteCount - totalRead);
                if (n <= 0) break;
                totalRead += n;
            }
            if (totalRead < frameByteCount) break;
            list.Add(new RawCanvasFrame(width, height, buf));
        }

        proc.WaitForExit(5000);
        if (list.Count == 0 && fallbackFrames > 0)
        {
            for (var i = 0; i < fallbackFrames; i++)
            {
                list.Add(RawCanvasFrame.CreateSolid(width, height, 24, 24, 28));
            }
        }
        return list;
    }

    public void Dispose()
    {
    }
}

public sealed class FfmpegRenderVideoSink(string ffmpegExePath, string format = "mp4", bool draft = false) : IRenderVideoSink
{
    Process? process;
    Stream? stdin;
    string outputPath = "";
    int width;
    int height;

    public int FramesWritten { get; private set; }

    public static IReadOnlyList<string> BuildEncoderArgs(int width, int height, double fps, string format, bool draft, string outputPath)
    {
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel",
            "error",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "bgra",
            "-s",
            $"{width}x{height}",
            "-r",
            fps.ToString("0.###", CultureInfo.InvariantCulture),
            "-i",
            "-",
        };

        var fmt = format.ToLowerInvariant();
        if (fmt == "webm")
        {
            args.AddRange(["-c:v", "libvpx-vp9", "-crf", draft ? "36" : "30", "-b:v", "0", "-pix_fmt", "yuv420p", outputPath]);
        }
        else if (fmt == "gif")
        {
            args.AddRange(["-vf", "split[s0][s1];[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer", outputPath]);
        }
        else
        {
            var evenPad = (width % 2 != 0 || height % 2 != 0);
            if (evenPad)
            {
                args.AddRange(["-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2"]);
            }
            args.AddRange([
                "-c:v", "libx264",
                "-preset", draft ? "ultrafast" : "fast",
                "-crf", draft ? "22" : "18",
                "-pix_fmt", "yuv420p",
                "-movflags", "+faststart",
                outputPath,
            ]);
        }

        return args;
    }

    public Task StartAsync(int width, int height, double fps, string outputPath, CancellationToken ct = default)
    {
        this.width = width;
        this.height = height;
        this.outputPath = outputPath;
        FramesWritten = 0;

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (string.Equals(format, "png-seq", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(outputPath);
            return Task.CompletedTask;
        }

        var args = BuildEncoderArgs(width, height, fps, format, draft, outputPath);
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegExePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        process = Process.Start(psi);
        stdin = process?.StandardInput.BaseStream;
        return Task.CompletedTask;
    }

    public async Task WriteFrameAsync(RawCanvasFrame frame, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (string.Equals(format, "png-seq", StringComparison.OrdinalIgnoreCase))
        {
            var file = Path.Combine(outputPath, $"frame_{FramesWritten:D5}.png");
            SaveFramePng(frame, file);
            FramesWritten++;
            return;
        }

        if (stdin is not null)
        {
            await stdin.WriteAsync(frame.BgraPixels, ct).ConfigureAwait(false);
        }
        FramesWritten++;
    }

    public async Task CompleteAsync(CancellationToken ct = default)
    {
        if (stdin is not null)
        {
            await stdin.FlushAsync(ct).ConfigureAwait(false);
            stdin.Close();
            stdin = null;
        }
        if (process is not null)
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            process.Dispose();
            process = null;
        }
    }

    public static void SaveFramePng(RawCanvasFrame frame, string filePath)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var info = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(frame.BgraPixels, 0, bmp.GetPixels(), frame.BgraPixels.Length);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(filePath);
        data.SaveTo(fs);
    }

    public async ValueTask DisposeAsync() => await CompleteAsync().ConfigureAwait(false);
}

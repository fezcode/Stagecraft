using System.Diagnostics;
using System.Globalization;

namespace Stagecraft.Render.Tests.Support;

/// <summary>Finds FFmpeg for tests that need a real encoder/decoder; those tests return early when it is absent.</summary>
public static class TestFfmpeg
{
    public static string? Exe { get; } = Locate("ffmpeg");
    public static string? Probe { get; } = Locate("ffprobe");

    static string? Locate(string name)
    {
        var env = Environment.GetEnvironmentVariable("STAGECRAFT_FFMPEG");
        if (!string.IsNullOrEmpty(env) && File.Exists(env))
        {
            var sibling = Path.Combine(Path.GetDirectoryName(env)!, name + ".exe");
            return File.Exists(sibling) ? sibling : (name == "ffmpeg" ? env : null);
        }
        var known = Path.Combine(@"D:\Apps\msys64\mingw64\bin", name + ".exe");
        if (File.Exists(known)) return known;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(dir.Trim(), name + ".exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Encodes frames into an MKV the way the capture does (libx264, short GOP, yuv444p).</summary>
    public static void WriteRawTake(string path, int width, int height, double fps, int frames, Action<int, byte[]> fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        var psi = new ProcessStartInfo(Exe!)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[]
                 {
                     "-y", "-hide_banner", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{width}x{height}",
                     "-r", fps.ToString(CultureInfo.InvariantCulture), "-i", "-", "-c:v", "libx264", "-preset", "ultrafast", "-crf", "12",
                     "-g", "30", "-pix_fmt", "yuv444p", path,
                 })
        {
            psi.ArgumentList.Add(a);
        }
        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync();
        var buffer = new byte[width * height * 4];
        for (var i = 0; i < frames; i++)
        {
            fill(i, buffer);
            p.StandardInput.BaseStream.Write(buffer);
        }
        p.StandardInput.Close();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed: " + stderr.Result);
    }

    /// <summary>Runs ffprobe and returns its stdout.</summary>
    public static string RunProbe(params string[] args)
    {
        var psi = new ProcessStartInfo(Probe!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output;
    }

    public static string NewTempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), "stagecraft-render-tests", tag + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }
}

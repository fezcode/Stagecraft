using System.Diagnostics;

namespace Stagecraft.Studio.Workspace;

/// <summary>Finds the programs the Studio drives: the <c>stagecraft</c> CLI (runs, renders) and <c>ffmpeg</c> (previews).</summary>
public static class Tools
{
    /// <summary>
    /// <c>stagecraft.exe</c> next to the Studio (an installed copy), else the CLI's build output in a source checkout.
    /// </summary>
    public static string? FindStagecraft(string? baseDirectory = null)
    {
        var dir = baseDirectory ?? AppContext.BaseDirectory;
        var beside = Path.Combine(dir, "stagecraft.exe");
        if (File.Exists(beside)) return beside;

        // In a checkout the Studio runs from src/Stagecraft.Studio/bin/<config>/<tfm>/; the CLI builds to the same shape.
        var current = new DirectoryInfo(dir);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "Stagecraft.slnx")) && !File.Exists(Path.Combine(current.FullName, "Stagecraft.sln")))
        {
            current = current.Parent;
        }
        if (current is null) return null;
        var cliBin = Path.Combine(current.FullName, "src", "Stagecraft.Cli", "bin");
        if (!Directory.Exists(cliBin)) return null;
        return Directory.GetFiles(cliBin, "stagecraft.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    /// <summary>The configured FFmpeg if it exists, else the first <c>ffmpeg.exe</c> on PATH.</summary>
    public static string? FindFfmpeg(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry is skipped.
            }
        }
        return null;
    }

    /// <summary>The first line of <c>ffmpeg -version</c>, or null when it cannot be run.</summary>
    public static async Task<string?> FfmpegVersionAsync(string path, CancellationToken ct = default)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path, "-hide_banner -version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;
            var first = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode == 0 ? first : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    /// <summary>Opens a folder or file with the shell (Explorer, the default player).</summary>
    public static void Reveal(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
            else if (Directory.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Nothing to open with; the path is shown in the UI anyway.
        }
    }

    public static void OpenWithShell(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}

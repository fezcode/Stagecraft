using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Capture.Ffmpeg;

public sealed record FfmpegInfo(
    string ExePath,
    string VersionString,
    IReadOnlySet<string> AvailableEncoders);

public interface IFfmpegProbeBackend
{
    bool FileExists(string path);

    string? GetEnvironmentVariable(string name);

    string? ReadConfigFfmpegPath();

    (int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000);
}

public sealed class SystemFfmpegProbeBackend : IFfmpegProbeBackend
{
    public bool FileExists(string path) => File.Exists(path);

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public string? ReadConfigFfmpegPath()
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData)) return null;
            var configPath = Path.Combine(appData, "fezcode", "Stagecraft", "config.json");
            if (!File.Exists(configPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
            if (doc.RootElement.TryGetProperty("ffmpeg", out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
        }
        catch
        {
            // Ignore malformed config file
        }
        return null;
    }

    public (int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000)
    {
        var psi = new ProcessStartInfo(exePath, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var proc = Process.Start(psi)
            ?? throw new RunnerException("STG2401", $"Failed to start FFmpeg process: {exePath}");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new RunnerException("STG2401", $"FFmpeg probe timed out after {timeoutMs} ms: {exePath}");
        }
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }
}

/// <summary>
/// Locates <c>ffmpeg.exe</c> (<c>--ffmpeg</c>, <c>STAGECRAFT_FFMPEG</c>, config, <c>PATH</c>),
/// verifies version &gt;= 6.0, and probes available H.264 encoders (spec 02 §5.6).
/// </summary>
public sealed partial class FfmpegLocator(IFfmpegProbeBackend? backend = null)
{
    readonly IFfmpegProbeBackend probe = backend ?? new SystemFfmpegProbeBackend();

    static readonly string[] KnownEncoderNames =
    [
        "h264_nvenc",
        "h264_amf",
        "h264_qsv",
        "libx264",
    ];

    public FfmpegInfo Locate(string? explicitPath = null)
    {
        var exePath = FindExecutable(explicitPath);
        if (exePath is null)
        {
            throw new RunnerException(
                "STG2401",
                "FFmpeg >= 6.0 was not found. Pass --ffmpeg <path>, set STAGECRAFT_FFMPEG, or add ffmpeg.exe to PATH.");
        }

        var (exitCode, stdout, stderr) = probe.RunProcess(exePath, "-version");
        var versionText = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
        if (exitCode != 0 || string.IsNullOrWhiteSpace(versionText))
        {
            throw new RunnerException("STG2401", $"Failed to query FFmpeg version from '{exePath}'.");
        }

        var firstLine = versionText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? versionText;
        if (!IsVersionAtLeastSix(firstLine))
        {
            throw new RunnerException("STG2401", $"FFmpeg >= 6.0 is required, but found: {firstLine}");
        }

        var (_, encOut, encErr) = probe.RunProcess(exePath, "-hide_banner -encoders");
        var combinedEnc = encOut + "\n" + encErr;
        var available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var encName in KnownEncoderNames)
        {
            if (combinedEnc.Contains(encName, StringComparison.OrdinalIgnoreCase))
            {
                available.Add(encName);
            }
        }
        if (available.Count == 0)
        {
            available.Add("libx264");
        }

        return new FfmpegInfo(exePath, firstLine, available);
    }

    string? FindExecutable(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return probe.FileExists(explicitPath) ? explicitPath : null;
        }

        var envPath = probe.GetEnvironmentVariable("STAGECRAFT_FFMPEG");
        if (!string.IsNullOrWhiteSpace(envPath) && probe.FileExists(envPath))
        {
            return envPath;
        }

        var cfgPath = probe.ReadConfigFfmpegPath();
        if (!string.IsNullOrWhiteSpace(cfgPath) && probe.FileExists(cfgPath))
        {
            return cfgPath;
        }

        var pathEnv = probe.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (probe.FileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        const string msysFallback = @"D:\Apps\msys64\mingw64\bin\ffmpeg.exe";
        if (probe.FileExists(msysFallback))
        {
            return msysFallback;
        }

        return null;
    }

    static bool IsVersionAtLeastSix(string versionLine)
    {
        // Matches e.g. "ffmpeg version 6.1.1..." or "ffmpeg version n7.0..."
        var m = VersionRegex().Match(versionLine);
        if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var major))
        {
            return major >= 6;
        }
        // Git master builds ("ffmpeg version N-114200-g...") are modern builds
        if (versionLine.Contains("ffmpeg version N-", StringComparison.OrdinalIgnoreCase)
            || versionLine.Contains("ffmpeg version git-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    [GeneratedRegex(@"ffmpeg version\s+[nN]?(\d+)\.(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();
}

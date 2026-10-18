using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Stagecraft.Runner.Execution;

namespace Stagecraft.Capture.Ffmpeg;

/// <summary>
/// A located <c>ffmpeg.exe</c>. <see cref="AvailableEncoders"/> holds the H.264 encoders whose real 1-frame test
/// encode succeeded; <see cref="Yuv444Encoders"/> the ones that also accept <c>yuv444p</c> (null = unknown, use the
/// built-in assumption); <see cref="ProbeErrors"/> the FFmpeg output of encoders that failed.
/// </summary>
public sealed record FfmpegInfo(
    string ExePath,
    string VersionString,
    IReadOnlySet<string> AvailableEncoders)
{
    public IReadOnlySet<string>? Yuv444Encoders { get; init; }

    public IReadOnlyDictionary<string, string>? ProbeErrors { get; init; }
}

public interface IFfmpegProbeBackend
{
    bool FileExists(string path);

    string? GetEnvironmentVariable(string name);

    string? ReadConfigFfmpegPath();

    /// <summary>Identifies the ffmpeg build for the probe cache: a replaced exe is probed again.</summary>
    DateTime GetLastWriteTimeUtc(string path) => DateTime.MinValue;

    (int ExitCode, string Stdout, string Stderr) RunProcess(string exePath, string arguments, int timeoutMs = 5000);
}

public sealed class SystemFfmpegProbeBackend : IFfmpegProbeBackend
{
    public bool FileExists(string path) => File.Exists(path);

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    /// <summary><c>%APPDATA%\fezcode\Stagecraft\settings.json</c>, shared with the Studio's settings.</summary>
    public static string DefaultSettingsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fezcode", "Stagecraft", "settings.json");

    public string? ReadConfigFfmpegPath() => ReadFfmpegPathFromSettings(DefaultSettingsPath());

    /// <summary>Reads the <c>"ffmpegPath"</c> string of a settings file; null when absent or malformed.</summary>
    public static string? ReadFfmpegPathFromSettings(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("ffmpegPath", out var prop)
                && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A malformed settings file must not stop discovery; PATH is still tried.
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
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            return (-1, "", $"FFmpeg timed out after {timeoutMs} ms: {exePath} {arguments}");
        }
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }
}

/// <summary>
/// Locates <c>ffmpeg.exe</c> (<c>--ffmpeg</c>, <c>STAGECRAFT_FFMPEG</c>, <c>settings.json</c> <c>"ffmpegPath"</c>,
/// <c>PATH</c>), verifies version &gt;= 6.0, and finds the H.264 encoders that really work on this machine with a
/// 1-frame test encode each (spec 02 §5.6). Probe results are cached per exe path and file time.
/// </summary>
public sealed partial class FfmpegLocator
{
    readonly IFfmpegProbeBackend probe;
    readonly FfmpegProbeCache cache;

    public FfmpegLocator(IFfmpegProbeBackend? backend = null, FfmpegProbeCache? cache = null)
    {
        probe = backend ?? new SystemFfmpegProbeBackend();
        // The process-wide cache is only safe for the real file system; fakes get their own.
        this.cache = cache ?? (backend is null ? FfmpegProbeCache.Shared : new FfmpegProbeCache());
    }

    public FfmpegInfo Locate(string? explicitPath = null)
    {
        var exePath = FindExecutable(explicitPath);

        // Generous: an msys2 build can take over 5 s to load its DLLs on a cold start.
        var (exitCode, stdout, stderr) = probe.RunProcess(exePath, "-version", 30_000);
        var versionText = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
        if (exitCode != 0 || string.IsNullOrWhiteSpace(versionText))
        {
            var reason = stderr.Trim().Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim();
            throw new RunnerException("STG2401",
                $"Failed to query FFmpeg version from '{exePath}'" + (reason is { Length: > 0 } ? $": {reason}" : $" (exit code {exitCode})."));
        }

        var firstLine = versionText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? versionText;
        if (!IsVersionAtLeastSix(firstLine))
        {
            throw new RunnerException("STG2401", $"FFmpeg >= 6.0 is required, but found: {firstLine}");
        }

        var result = cache.GetOrProbe(exePath, probe.GetLastWriteTimeUtc(exePath), () => FfmpegEncoderProbe.Run(probe, exePath));
        if (result.Working.Count == 0)
        {
            var details = string.Join("; ", result.Errors.Select(kv => $"{kv.Key}: {kv.Value}"));
            throw new RunnerException("STG2406", $"No working H.264 encoder in '{exePath}' (test encodes failed: {details}).");
        }

        return new FfmpegInfo(exePath, firstLine, result.Working)
        {
            Yuv444Encoders = result.Yuv444,
            ProbeErrors = result.Errors,
        };
    }

    string FindExecutable(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return probe.FileExists(explicitPath)
                ? explicitPath
                : throw new RunnerException("STG2401", $"FFmpeg was not found at the --ffmpeg path '{explicitPath}'.");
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

        throw new RunnerException(
            "STG2401",
            "FFmpeg >= 6.0 was not found. Pass --ffmpeg <path>, set STAGECRAFT_FFMPEG, set \"ffmpegPath\" in "
            + "%APPDATA%\\fezcode\\Stagecraft\\settings.json, or add ffmpeg.exe to PATH.");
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
        return versionLine.Contains("ffmpeg version N-", StringComparison.OrdinalIgnoreCase)
               || versionLine.Contains("ffmpeg version git-", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"ffmpeg version\s+[nN]?(\d+)\.(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();
}

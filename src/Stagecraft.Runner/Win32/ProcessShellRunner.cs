using System.Diagnostics;
using Stagecraft.Runner.Abstractions;

namespace Stagecraft.Runner.Win32;

/// <summary>Executes <c>run "..."</c> setup/teardown shell commands via <c>cmd.exe</c> or <c>powershell</c> (spec 01 §7.3).</summary>
public sealed class ProcessShellRunner : IShellRunner
{
    public async Task<ShellCommandResult> RunAsync(string command, string? shell, bool wait, double timeoutSeconds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (fileName, args) = (shell?.ToLowerInvariant()) switch
        {
            "pwsh" => ("pwsh", $"-NoProfile -NonInteractive -Command \"{command.Replace("\"", "\\\"", StringComparison.Ordinal)}\""),
            "powershell" => ("powershell.exe", $"-NoProfile -NonInteractive -Command \"{command.Replace("\"", "\\\"", StringComparison.Ordinal)}\""),
            _ => ("cmd.exe", $"/d /s /c \"{command}\""),
        };

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = wait,
            RedirectStandardError = wait,
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start shell '{fileName}'.");
        if (!wait)
        {
            return new ShellCommandResult(0, "", "");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeoutSeconds > 0)
        {
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        }

        var stdOutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stdErrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            throw new TimeoutException($"Shell command timed out after {timeoutSeconds:0.0}s: {command}");
        }

        var stdout = await stdOutTask.ConfigureAwait(false);
        var stderr = await stdErrTask.ConfigureAwait(false);
        return new ShellCommandResult(proc.ExitCode, stdout.TrimEnd(), stderr.TrimEnd());
    }
}

using System.Diagnostics;
using System.Text.Json;

namespace Stagecraft.Studio.Workspace;

public enum RunMode { DryRun, Rehearse, Record }

/// <summary>One message from <c>stagecraft &lt;mode&gt; --ipc</c> (docs/ipc-protocol.md), kept as parsed JSON.</summary>
public sealed record RunMessage(string Kind, JsonElement Body)
{
    public string? String(string name) => Body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public int? Int(string name) => Body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    /// <summary>A nested object as its own message (e.g. the take event inside an <c>event</c> message).</summary>
    public RunMessage? Object(string name) =>
        Body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? new RunMessage(v.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "", v)
            : null;

    public double? Number(string name) => Body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}

/// <summary>
/// Drives a run in a child <c>stagecraft</c> process. The Studio never injects input itself: the CLI owns the panic
/// key, the hooks and the capture, and the Studio only shows progress and answers prompts. Closing stdin aborts.
/// </summary>
public sealed class RunService : IDisposable
{
    Process? process;

    public bool IsRunning => process is { HasExited: false };

    public RunMode? Mode { get; private set; }

    /// <summary>Raised on a worker thread for each protocol line; non-JSON output arrives as kind <c>output</c>.</summary>
    public event Action<RunMessage>? Message;

    /// <summary>Raised once the process has exited, with its exit code.</summary>
    public event Action<int>? Exited;

    public static IReadOnlyList<string> Arguments(RunMode mode, string script, double speed = 1.0)
    {
        var verb = mode switch { RunMode.DryRun => "dry-run", RunMode.Rehearse => "rehearse", _ => "run" };
        var args = new List<string> { verb, script, "--ipc" };
        if (mode == RunMode.Rehearse && Math.Abs(speed - 1.0) > 1e-9) args.AddRange(["--speed", speed.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        return args;
    }

    public void Start(string stagecraftExe, RunMode mode, string script, string workingDirectory, double speed = 1.0)
    {
        if (IsRunning) throw new InvalidOperationException("A run is already in progress.");
        process?.Dispose();
        var info = new ProcessStartInfo(stagecraftExe)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in Arguments(mode, script, speed)) info.ArgumentList.Add(a);
        var p = new Process { StartInfo = info, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is { } line) Message?.Invoke(Parse(line)); };
        p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Message?.Invoke(Output(e.Data, "stderr")); };
        p.Exited += (_, _) =>
        {
            // Drain the output first so `done` arrives before the exit notification.
            p.WaitForExit();
            Exited?.Invoke(p.ExitCode);
        };
        Mode = mode;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        process = p;
    }

    public void ApprovePreflight() => Send("""{"type":"preflight","approve":true}""");

    public void DeclinePreflight() => Send("""{"type":"preflight","approve":false}""");

    public void Resume() => Send("""{"type":"resume"}""");

    /// <summary>Asks the run to stop: it releases held input, tears down what it launched and ends the take.</summary>
    public void Abort()
    {
        Send("""{"type":"abort"}""");
        try { process?.StandardInput.Close(); }
        catch (InvalidOperationException) { }
        catch (IOException) { }
    }

    void Send(string json)
    {
        if (!IsRunning) return;
        try
        {
            process!.StandardInput.WriteLine(json);
            process.StandardInput.Flush();
        }
        catch (IOException)
        {
            // The run already ended.
        }
        catch (InvalidOperationException)
        {
        }
    }

    internal static RunMessage Parse(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var body = doc.RootElement.Clone();
                var kind = body.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "output";
                return new RunMessage(kind, body);
            }
            catch (JsonException)
            {
                // Not protocol output; shown as text.
            }
        }
        return Output(line, "stdout");
    }

    static RunMessage Output(string text, string stream)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, string> { ["type"] = "output", ["stream"] = stream, ["text"] = text }));
        return new RunMessage("output", doc.RootElement.Clone());
    }

    public void Dispose()
    {
        if (IsRunning) Abort();
        process?.Dispose();
    }
}

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Stagecraft.Lang.Planning;
using Stagecraft.Runner.Safety;
using Stagecraft.Timeline.Events;
using Stagecraft.Timeline.Serialization;

namespace Stagecraft.Cli.Ipc;

/// <summary>
/// The <c>--ipc</c> protocol (docs/ipc-protocol.md): JSON lines out on stdout (nothing else is written there),
/// JSON lines in on stdin. The Studio launches <c>stagecraft run|rehearse|dry-run &lt;script&gt; --ipc</c> and drives
/// the run with it: it approves the privacy preflight, resumes after an interference pause, or aborts. Closing stdin
/// aborts the run, so a Studio that dies never leaves a run driving the desktop.
/// </summary>
sealed class IpcChannel : IDisposable
{
    public const int ProtocolVersion = 1;

    static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly TextWriter stdout;
    readonly TextReader stdin;
    readonly TextWriter stderr;
    readonly Lock sync = new();
    readonly CancellationTokenSource abortCts = new();
    SafetyMonitor? monitor;
    TaskCompletionSource<bool>? preflightReply;
    TaskCompletionSource<bool>? pauseReply;
    string? abortMessage;
    bool disposed;

    public IpcChannel(TextWriter stdout, TextReader stdin, TextWriter stderr)
    {
        this.stdout = stdout;
        this.stdin = stdin;
        this.stderr = stderr;
    }

    /// <summary>Cancelled when the Studio asks to abort or closes stdin (used where no safety monitor exists).</summary>
    public CancellationToken AbortToken => abortCts.Token;

    public string? AbortMessage
    {
        get { lock (sync) return abortMessage; }
    }

    /// <summary>Starts reading stdin on a background thread.</summary>
    public void StartReading() => _ = Task.Factory.StartNew(ReadLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    void ReadLoop()
    {
        try
        {
            while (stdin.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                Handle(line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
        RequestAbort("aborted: the controlling process closed stdin");
    }

    void Handle(string line)
    {
        string? type;
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(line);
            root = doc.RootElement.Clone();
            type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch (JsonException ex)
        {
            stderr.WriteLine($"ipc: ignoring a line that is not JSON: {ex.Message}");
            return;
        }

        switch (type)
        {
            case "preflight":
                var approve = root.TryGetProperty("approve", out var a) && a.ValueKind == JsonValueKind.True;
                lock (sync) preflightReply?.TrySetResult(approve);
                break;
            case "resume":
                lock (sync) pauseReply?.TrySetResult(true);
                break;
            case "abort":
                RequestAbort("aborted from the Studio");
                break;
            default:
                stderr.WriteLine($"ipc: ignoring unknown message type '{type}'");
                break;
        }
    }

    /// <summary>Releases held inputs and aborts the run (SafetyMonitor.Abort), now or as soon as it starts.</summary>
    public void RequestAbort(string message)
    {
        SafetyMonitor? target;
        lock (sync)
        {
            if (disposed || abortMessage is not null) return;
            abortMessage = message;
            target = monitor;
            preflightReply?.TrySetResult(false);
            pauseReply?.TrySetResult(false);
        }
        try { abortCts.Cancel(); }
        catch (ObjectDisposedException) { }
        target?.Abort(AbortReason.UserCancelled, message);
    }

    /// <summary>Connects the run's safety monitor: aborts go to it, and interference pauses become <c>paused</c>.</summary>
    public void AttachMonitor(SafetyMonitor safety)
    {
        ArgumentNullException.ThrowIfNull(safety);
        string? pending;
        lock (sync)
        {
            monitor = safety;
            pending = abortMessage;
        }
        safety.OnPausePrompt = evt => PauseAsync(evt.Description);
        if (pending is not null) safety.Abort(AbortReason.UserCancelled, pending);
    }

    async Task<bool> PauseAsync(string reason)
    {
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            if (abortMessage is not null) return false;
            pauseReply = reply;
        }
        Send(w => w.WriteString("reason", reason), "paused");
        var resume = await reply.Task.ConfigureAwait(false);
        lock (sync) pauseReply = null;
        return resume;
    }

    /// <summary>Sends <c>preflight</c> and blocks until the Studio approves or declines (abort/EOF decline).</summary>
    public bool ConfirmPreflight(string path)
    {
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            if (abortMessage is not null) return false;
            preflightReply = reply;
        }
        Send(w => w.WriteString("path", path), "preflight");
        var approved = reply.Task.GetAwaiter().GetResult();
        lock (sync) preflightReply = null;
        return approved;
    }

    public void Hello(string command, string script) => Send(w =>
    {
        w.WriteNumber("protocol", ProtocolVersion);
        w.WriteString("command", command);
        w.WriteString("script", script);
    }, "hello");

    public void Plan(Plan plan) => Send(w =>
    {
        Commands.PlanCommand.WriteEstimate(w, "duration", plan.Duration);
        w.WriteStartArray("nodes");
        foreach (var scene in plan.Root.Children) Commands.PlanCommand.WriteNodeJson(w, scene, 0);
        w.WriteEndArray();
    }, "plan");

    public void Phase(string phase) => Send(w => w.WriteString("phase", phase), "phase");

    /// <summary>Forwards a run event: step begin/end as <c>step</c>; resolutions, warnings, errors and logs as <c>event</c>.</summary>
    public void Event(TakeEvent evt)
    {
        switch (evt)
        {
            case StepBeginEvent b:
                Step(b.Step, b.Verb, b.Src, "begin", null, b.T);
                break;
            case StepEndEvent e:
                Step(e.Step, e.Verb, e.Src, "end", e.Status, e.T);
                break;
            case TargetResolvedEvent or WarningEvent or ErrorEvent or LogEvent:
                var json = JsonSerializer.Serialize(evt, TimelineJsonContext.EventLineOptions);
                Send(w =>
                {
                    w.WritePropertyName("event");
                    w.WriteRawValue(json, skipInputValidation: true);
                }, "event");
                break;
        }
    }

    void Step(string? id, string? verb, string? src, string state, string? status, double t)
    {
        var (line, col) = ParseSrc(src);
        Send(w =>
        {
            w.WriteString("id", id);
            w.WriteString("verb", verb);
            w.WriteNumber("line", line);
            w.WriteNumber("col", col);
            w.WriteString("state", state);
            w.WriteString("status", status);
            w.WriteNumber("t", Math.Round(t, 4));
        }, "step");
    }

    public void Done(string status, int exitCode, string? take, string? code, string? message) => Send(w =>
    {
        w.WriteString("status", status);
        w.WriteNumber("exitCode", exitCode);
        w.WriteString("take", take);
        w.WriteString("code", code);
        w.WriteString("message", message);
    }, "done");

    static (int Line, int Col) ParseSrc(string? src)
    {
        if (src is null) return (0, 0);
        var parts = src.Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], out var l) && int.TryParse(parts[1], out var c) ? (l, c) : (0, 0);
    }

    void Send(Action<Utf8JsonWriter> body, string type)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("type", type);
            body(w);
            w.WriteEndObject();
        }
        var line = Encoding.UTF8.GetString(buffer.ToArray());
        lock (sync)
        {
            if (disposed) return;
            stdout.Write(line);
            stdout.Write('\n');
            stdout.Flush();
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            preflightReply?.TrySetResult(false);
            pauseReply?.TrySetResult(false);
        }
        abortCts.Dispose();
    }
}

using System.Diagnostics;

namespace Stagecraft.Studio.Workspace;

public enum RenderJobState { Queued, Running, Done, Failed, Cancelled }

public sealed class RenderJob
{
    internal RenderJob(TakeItem take, string preset, string format, string output)
    {
        Take = take;
        Preset = preset;
        Format = format;
        Output = output;
    }

    public TakeItem Take { get; }
    public string Preset { get; }
    public string Format { get; }
    public string Output { get; }
    public RenderJobState State { get; internal set; }
    public double Progress { get; internal set; }
    public string? Message { get; internal set; }
    internal Process? Process { get; set; }
    internal bool CancelRequested { get; set; }
}

/// <summary>
/// Renders takes one at a time with <c>stagecraft render &lt;take&gt; --progress json</c>. A job is cancelled by closing
/// the child's stdin, which the CLI treats like Ctrl+C.
/// </summary>
public sealed class RenderQueue
{
    readonly List<RenderJob> jobs = [];
    readonly Lock gate = new();
    readonly Func<string?> locateCli;
    readonly Func<string?> locateFfmpeg;

    public RenderQueue(Func<string?> locateCli, Func<string?>? locateFfmpeg = null)
    {
        this.locateCli = locateCli;
        this.locateFfmpeg = locateFfmpeg ?? (() => null);
    }

    public IReadOnlyList<RenderJob> Jobs
    {
        get { lock (gate) return [.. jobs]; }
    }

    /// <summary>Raised on a worker thread when a job is added or changes.</summary>
    public event Action? Changed;

    public static string OutputPathFor(StudioProject project, TakeItem take, string preset, string format)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(take);
        var ext = format switch { "gif" => ".gif", "webm" => ".webm", _ => ".mp4" };
        return Path.Combine(project.OutputDirectory, $"{take.Name}-{preset}{ext}");
    }

    public static IReadOnlyList<string> Arguments(RenderJob job, string? ffmpeg = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        List<string> args = ["render", job.Take.Directory, "--preset", job.Preset, "--format", job.Format, "--out", job.Output, "--progress", "json"];
        if (ffmpeg is not null) args.AddRange(["--ffmpeg", ffmpeg]);
        return args;
    }

    public RenderJob Enqueue(TakeItem take, string preset, string format, string output)
    {
        var job = new RenderJob(take, preset, format, output);
        lock (gate) jobs.Add(job);
        Changed?.Invoke();
        Pump();
        return job;
    }

    public void Cancel(RenderJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (gate)
        {
            if (job.State == RenderJobState.Queued)
            {
                job.State = RenderJobState.Cancelled;
            }
            else if (job.State == RenderJobState.Running)
            {
                // Before the child has started this only marks the job; RunAsync closes stdin once it exists.
                job.CancelRequested = true;
                CloseInput(job.Process);
            }
        }
        Changed?.Invoke();
    }

    public void ClearFinished()
    {
        lock (gate) jobs.RemoveAll(j => j.State is RenderJobState.Done or RenderJobState.Failed or RenderJobState.Cancelled);
        Changed?.Invoke();
    }

    static void CloseInput(Process? process)
    {
        try { process?.StandardInput.Close(); }
        catch (IOException) { }
        catch (InvalidOperationException) { }
    }

    void Pump()
    {
        RenderJob? next;
        lock (gate)
        {
            if (jobs.Any(j => j.State == RenderJobState.Running)) return;
            next = jobs.FirstOrDefault(j => j.State == RenderJobState.Queued);
            if (next is null) return;
            next.State = RenderJobState.Running;
        }
        _ = Task.Run(() => RunAsync(next));
    }

    async Task RunAsync(RenderJob job)
    {
        try
        {
            var exe = locateCli() ?? throw new FileNotFoundException("stagecraft.exe was not found next to the Studio or in the source checkout.");
            Directory.CreateDirectory(Path.GetDirectoryName(job.Output)!);
            var info = new ProcessStartInfo(exe)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            foreach (var a in Arguments(job, locateFfmpeg())) info.ArgumentList.Add(a);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start stagecraft.exe.");
            bool cancelled;
            lock (gate)
            {
                job.Process = process;
                cancelled = job.CancelRequested;
            }
            if (cancelled) CloseInput(process);
            Changed?.Invoke();
            var lastError = "";
            var stderr = Task.Run(async () =>
            {
                while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line)) lastError = line.Trim();
                }
            });
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var message = RunService.Parse(line);
                switch (message.Kind)
                {
                    case "progress":
                        if (message.Number("fraction") is { } f) job.Progress = Math.Clamp(f, 0, 1);
                        else if (message.Int("frame") is { } frame && message.Int("frames") is { } frames && frames > 0) job.Progress = Math.Clamp(frame / (double)frames, 0, 1);
                        Changed?.Invoke();
                        break;
                    case "error":
                        job.Message = message.String("message") ?? message.String("code");
                        break;
                    case "done":
                        job.Progress = 1;
                        break;
                }
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            await stderr.ConfigureAwait(false);
            lock (gate)
            {
                job.State = process.ExitCode == 0 ? RenderJobState.Done
                    : process.ExitCode == 3 ? RenderJobState.Cancelled
                    : RenderJobState.Failed;
                if (job.State == RenderJobState.Failed) job.Message ??= lastError.Length > 0 ? lastError : $"stagecraft render exited with code {process.ExitCode}.";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever went wrong, the job ends and the queue moves on.
            lock (gate)
            {
                job.State = job.CancelRequested ? RenderJobState.Cancelled : RenderJobState.Failed;
                job.Message = job.CancelRequested ? null : ex.Message;
            }
        }
        finally
        {
            lock (gate)
            {
                job.Process = null;
                if (job.State == RenderJobState.Running) job.State = RenderJobState.Failed;
            }
            Changed?.Invoke();
            Pump();
        }
    }
}

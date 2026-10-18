using System.Diagnostics;

namespace Stagecraft.Render.VideoIo;

/// <summary>An FFmpeg child process with binary pipes and the tail of its stderr kept for error messages.</summary>
internal sealed class FfmpegProcess : IDisposable
{
    const int TailLines = 24;
    readonly Process process;
    readonly Queue<string> tail = new();
    readonly Lock tailLock = new();

    FfmpegProcess(Process process)
    {
        this.process = process;
    }

    public Stream? Stdin => process.StartInfo.RedirectStandardInput ? process.StandardInput.BaseStream : null;
    public Stream? Stdout => process.StartInfo.RedirectStandardOutput ? process.StandardOutput.BaseStream : null;
    public bool HasExited => process.HasExited;
    public int ExitCode => process.ExitCode;

    public static FfmpegProcess Start(string exe, IEnumerable<string> args, bool stdin, bool stdout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            RedirectStandardInput = stdin,
            RedirectStandardOutput = stdout,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process p;
        try
        {
            p = Process.Start(psi) ?? throw new RenderException(RenderErrorKind.Encoder, $"Could not start FFmpeg at '{exe}'");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new RenderException(RenderErrorKind.Input, $"Could not start FFmpeg at '{exe}': {ex.Message}", ex);
        }
        var wrapper = new FfmpegProcess(p);
        p.ErrorDataReceived += (_, e) => wrapper.AddLine(e.Data);
        p.BeginErrorReadLine();
        return wrapper;
    }

    void AddLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (tailLock)
        {
            tail.Enqueue(line.TrimEnd());
            while (tail.Count > TailLines) tail.Dequeue();
        }
    }

    /// <summary>The last lines FFmpeg wrote to stderr (call after the process exited to get everything).</summary>
    public string StderrTail()
    {
        lock (tailLock)
        {
            return tail.Count == 0 ? "(FFmpeg printed nothing)" : string.Join(Environment.NewLine, tail);
        }
    }

    public bool WaitForExit(int milliseconds)
    {
        if (!process.WaitForExit(milliseconds)) return false;
        process.WaitForExit(); // flushes the async stderr reader
        return true;
    }

    public async Task WaitForExitAsync(CancellationToken ct) => await process.WaitForExitAsync(ct).ConfigureAwait(false);

    public void Kill()
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // already gone
        }
    }

    public void Dispose()
    {
        Kill();
        process.Dispose();
    }
}

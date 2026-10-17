using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Stagecraft.Runner.Win32;

public sealed record ProcessMetadata(string ProcessName, string? ExePath, string? FileVersion);

/// <summary>
/// Caches each process's name, executable path and file version by PID, keyed also by the process creation time so
/// a reused PID is reloaded. The window poll runs every 50 ms; opening every process's main module and version
/// resource on every poll was the expensive part of enumerating windows.
/// </summary>
public sealed partial class ProcessMetadataCache(Func<int, long?> creationTime, Func<int, ProcessMetadata> load)
{
    const uint ProcessQueryLimitedInformation = 0x1000;

    readonly Lock sync = new();
    readonly Dictionary<int, (long? Created, ProcessMetadata Metadata)> entries = [];

    /// <summary>The production cache: creation time via <c>GetProcessTimes</c>, metadata via <see cref="Process"/>.</summary>
    public static ProcessMetadataCache CreateSystem() => new(ProcessCreationTime, LoadFromSystem);

    public ProcessMetadata Get(int pid)
    {
        var created = creationTime(pid);
        lock (sync)
        {
            if (entries.TryGetValue(pid, out var e) && e.Created == created) return e.Metadata;
        }
        var metadata = load(pid);
        lock (sync)
        {
            entries[pid] = (created, metadata);
        }
        return metadata;
    }

    /// <summary>Forgets processes that no longer own a visible window.</summary>
    public void Prune(IEnumerable<int> livePids)
    {
        ArgumentNullException.ThrowIfNull(livePids);
        var keep = livePids.ToHashSet();
        lock (sync)
        {
            foreach (var pid in entries.Keys.Where(p => !keep.Contains(p)).ToList()) entries.Remove(pid);
        }
    }

    static ProcessMetadata LoadFromSystem(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            var name = proc.ProcessName + ".exe";
            string? exePath = null;
            string? version = null;
            try
            {
                exePath = proc.MainModule?.FileName;
                if (exePath is not null && File.Exists(exePath)) version = FileVersionInfo.GetVersionInfo(exePath).FileVersion;
            }
#pragma warning disable CA1031 // protected processes deny module access; the name is still useful
            catch
#pragma warning restore CA1031
            {
            }
            return new ProcessMetadata(name, exePath, version);
        }
#pragma warning disable CA1031 // exiting process
        catch
#pragma warning restore CA1031
        {
            return new ProcessMetadata("", null, null);
        }
    }

    static long? ProcessCreationTime(int pid)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (h == 0) return null;
        try
        {
            return GetProcessTimes(h, out var created, out _, out _, out _) ? created : null;
        }
        finally
        {
            _ = CloseHandle(h);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint hProcess, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}

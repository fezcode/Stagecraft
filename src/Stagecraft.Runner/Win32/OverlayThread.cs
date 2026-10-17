using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// One dedicated STA thread with a Win32 message loop. Every overlay window is created, updated and destroyed on
/// it: a window belongs to the thread that created it, and windows made on thread-pool threads (which have no
/// message loop and may be another thread by the time the window is destroyed) leaked and left stuck frames.
/// Work is queued and the loop is woken with <c>PostThreadMessage</c>; <see cref="Dispose"/> runs the shutdown
/// action on the thread, ends the loop and joins it.
/// </summary>
public sealed partial class OverlayThread : IDisposable
{
    const uint WmApp = 0x8000;
    const uint WmQuit = 0x0012;
    const uint PmNoRemove = 0x0000;

    readonly ConcurrentQueue<Action> work = new();
    readonly Thread thread;
    readonly ManualResetEventSlim ready = new();
    readonly Lock sync = new();
    readonly Action? onShutdown;
    uint threadId;
    bool disposed;

    public OverlayThread(Action? onShutdown = null)
    {
        this.onShutdown = onShutdown;
        thread = new Thread(Loop) { IsBackground = true, Name = "Stagecraft overlay" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
    }

    public bool IsAlive => thread.IsAlive;

    /// <summary>Runs <paramref name="action"/> on the overlay thread and returns its result.</summary>
    public Task<T> InvokeAsync<T>(Func<T> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            if (disposed) return Task.FromException<T>(new ObjectDisposedException(nameof(OverlayThread)));
            work.Enqueue(() =>
            {
                try { tcs.TrySetResult(action()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            _ = PostThreadMessage(threadId, WmApp, 0, 0);
        }
        return tcs.Task;
    }

    /// <summary>Queues <paramref name="action"/> without waiting (hover updates at 10 Hz).</summary>
    public void Post(Action action) => _ = InvokeAsync(() =>
    {
        action();
        return true;
    });

    void Loop()
    {
        threadId = GetCurrentThreadId();
        // Create this thread's message queue before anyone posts to it.
        _ = PeekMessage(out _, 0, 0, 0, PmNoRemove);
        ready.Set();

        while (GetMessage(out var msg, 0, 0, 0) > 0)
        {
            if (msg.Hwnd == 0 && msg.Message == WmApp)
            {
                Drain();
                continue;
            }
            _ = TranslateMessage(in msg);
            _ = DispatchMessage(in msg);
        }
        Drain();
        try { onShutdown?.Invoke(); }
#pragma warning disable CA1031 // shutdown must always let the thread end
        catch { }
#pragma warning restore CA1031
    }

    void Drain()
    {
        while (work.TryDequeue(out var item)) item();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            _ = PostThreadMessage(threadId, WmQuit, 0, 0);
        }
        thread.Join(TimeSpan.FromSeconds(5));
        ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Msg msg, nint hwnd, uint min, uint max);

    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out Msg msg, nint hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Msg msg);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Msg msg);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessage(uint threadId, uint msg, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();
}

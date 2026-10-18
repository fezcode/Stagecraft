using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Picker;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Win32;

/// <summary>
/// Topmost, click-through border overlay for <c>stagecraft dry-run --highlight</c> (spec 02 §2) and the picker's
/// crosshair (spec 02 §9). Never captured, because no capture runs during <c>dry-run</c> or <c>pick</c>. All
/// windows live on one <see cref="OverlayThread"/>; the waiting between show and hide happens on the caller.
/// </summary>
public sealed class Win32HighlightOverlay(ITakeClock? clock = null) : IHighlightOverlay, IPickOverlayFactory, IDisposable
{
    const int BorderPx = 3;

    readonly ITakeClock timer = clock ?? new QpcTakeClock();
    readonly HashSet<nint> live = [];
    readonly Lock sync = new();
    OverlayThread? thread;

    OverlayThread Thread
    {
        get
        {
            lock (sync)
            {
                // Created on first use; its shutdown destroys whatever is still on screen.
                return thread ??= new OverlayThread(() =>
                {
                    foreach (var hwnd in live) OverlayWindows.Destroy(hwnd);
                    live.Clear();
                });
            }
        }
    }

    public async Task HighlightAsync(PixelRect screenRect, string label, double durationSeconds = 0.25, CancellationToken ct = default)
    {
        var overlay = Thread;
        var hwnd = await overlay.InvokeAsync(() =>
        {
            var h = OverlayWindows.CreateFrame(OverlayWindows.SolidClass(OverlayWindows.Violet), screenRect, BorderPx);
            if (h != 0) live.Add(h);
            return h;
        }).ConfigureAwait(false);
        try
        {
            await timer.DelayAsync(durationSeconds, ct).ConfigureAwait(false);
        }
        finally
        {
            if (hwnd != 0)
            {
                await overlay.InvokeAsync(() =>
                {
                    live.Remove(hwnd);
                    OverlayWindows.Destroy(hwnd);
                    return true;
                }).ConfigureAwait(false);
            }
        }
    }

    public IPickOverlay CreatePickOverlay() => new Win32PickOverlay(Thread);

    public void Dispose()
    {
        OverlayThread? t;
        lock (sync)
        {
            t = thread;
            thread = null;
        }
        t?.Dispose();
    }
}

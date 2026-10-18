using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Resolution;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Picker;

public enum PickHotkey
{
    CapturePointF8,
    CaptureElementF9,
    FinishEsc,
}

public sealed record PickInputEvent(PickHotkey Hotkey, PixelPoint ScreenCursor);

/// <summary>Delivers the picker's hotkeys (F8, F9, Esc). Returns null when input ends.</summary>
public interface IPickInputSource
{
    PickInputEvent? NextEvent();
}

/// <summary>Where the real cursor is, for the hover overlay.</summary>
public interface ICursorProbe
{
    PixelPoint GetCursor();
}

/// <summary>The picker's transparent, click-through crosshair and hovered-element rectangle (spec 02 §9).</summary>
public interface IPickOverlay : IDisposable
{
    void Show(PixelPoint cursor, PixelRect? element);

    void Hide();
}

/// <summary>Implemented by highlight overlays that can also draw the picker overlay on their own thread.</summary>
public interface IPickOverlayFactory
{
    IPickOverlay CreatePickOverlay();
}

/// <summary>One step of the hover overlay: the crosshair at the cursor and the rect of the element under it.</summary>
public sealed class PickHoverTracker(IUiaBackend uia, IPickOverlay overlay, Func<PixelPoint> cursor, nint hwnd)
{
    public void Tick()
    {
        var at = cursor();
        var hit = uia.GetElementAtPoint(at);
        overlay.Show(at, hit is not null && uia.BelongsToWindow(hit, hwnd) ? hit.Bounds : null);
    }
}

/// <summary>
/// Interactive marker/selector picker session (spec 02 §9): F8 captures window-relative coordinates, F9 the UIA
/// element under the cursor as the shortest unique selector, Esc finishes. Points and elements outside the target
/// window are refused (<c>STG2110</c>), so a marker can never point at another app.
/// </summary>
public sealed class PickSession(
    IUiaBackend uia,
    IHighlightOverlay overlay,
    IPickInputSource inputSource,
    TextReader stdin,
    TextWriter stdout,
    IPickOverlay? pickOverlay = null)
{
    public int Run(string targetName, nint hwnd, PixelRect windowBounds, string? sidecarPath, Action<string, string>? writeFile)
    {
        stdout.WriteLine($"Picking in window \"{targetName}\" ({windowBounds.Width}x{windowBounds.Height} at {windowBounds.X},{windowBounds.Y}).");
        stdout.WriteLine("Hover over a point and press F8 to capture coordinates; F9 to capture the element under the cursor as a selector; Esc to finish.");

        using var hoverStop = new CancellationTokenSource();
        var hover = StartHover(hwnd, hoverStop.Token);
        try
        {
            Loop(hwnd, windowBounds, sidecarPath, writeFile);
        }
        finally
        {
            hoverStop.Cancel();
            hover?.Wait(TimeSpan.FromSeconds(2));
            pickOverlay?.Hide();
            (inputSource as IDisposable)?.Dispose();
        }
        return 0;
    }

    Task? StartHover(nint hwnd, CancellationToken stop)
    {
        if (pickOverlay is null || inputSource is not ICursorProbe probe) return null;
        var tracker = new PickHoverTracker(uia, pickOverlay, probe.GetCursor, hwnd);
        return Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { tracker.Tick(); }
#pragma warning disable CA1031 // the hover overlay is a convenience; a vanished element must not end the session
                catch { }
#pragma warning restore CA1031
                try { await Task.Delay(100, stop).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }, CancellationToken.None);
    }

    void Loop(nint hwnd, PixelRect windowBounds, string? sidecarPath, Action<string, string>? writeFile)
    {
        while (true)
        {
            var evt = inputSource.NextEvent();
            if (evt is null || evt.Hotkey == PickHotkey.FinishEsc)
            {
                stdout.WriteLine("Picker finished.");
                return;
            }

            if (evt.Hotkey == PickHotkey.CapturePointF8)
            {
                CapturePoint(evt.ScreenCursor, windowBounds, sidecarPath, writeFile);
            }
            else if (evt.Hotkey == PickHotkey.CaptureElementF9)
            {
                CaptureElement(evt.ScreenCursor, hwnd, sidecarPath, writeFile);
            }
        }
    }

    void CapturePoint(PixelPoint cursor, PixelRect windowBounds, string? sidecarPath, Action<string, string>? writeFile)
    {
        var b = windowBounds;
        if (cursor.X < b.X || cursor.Y < b.Y || cursor.X >= b.Right || cursor.Y >= b.Bottom)
        {
            stdout.WriteLine($"error STG2110: ({cursor.X}, {cursor.Y}) is outside the target window; nothing captured.");
            return;
        }
        var (relX, relY) = SelectorProposer.ToWindowRelativeCoordinates(cursor, windowBounds);
        _ = overlay.HighlightAsync(new PixelRect(cursor.X - 6, cursor.Y - 6, 12, 12), $"({relX}, {relY})", 0.2);
        stdout.Write($"Captured point ({relX}, {relY}). Marker name (Enter to skip saving): ");
        stdout.Flush();
        var markerName = stdin.ReadLine()?.Trim();
        if (!string.IsNullOrEmpty(markerName))
        {
            stdout.WriteLine($"  {SelectorProposer.FormatPointMarkerDeclaration(markerName, relX, relY)}");
            SaveMarker(sidecarPath, writeFile, markerName, $"({relX}, {relY})");
        }
    }

    void CaptureElement(PixelPoint cursor, nint hwnd, string? sidecarPath, Action<string, string>? writeFile)
    {
        var hit = uia.GetElementAtPoint(cursor);
        if (hit is null)
        {
            stdout.WriteLine($"No UIA element found at ({cursor.X}, {cursor.Y}).");
            return;
        }
        if (!uia.BelongsToWindow(hit, hwnd))
        {
            stdout.WriteLine($"error STG2110: the element under the cursor ({hit.ControlType} \"{hit.Name}\") is outside the target window; nothing captured.");
            return;
        }
        var root = uia.GetWindowRoot(hwnd);
        if (root is null)
        {
            stdout.WriteLine("The target window's UI Automation tree is not available.");
            return;
        }

        _ = overlay.HighlightAsync(hit.Bounds, hit.Name, 0.25);
        var proposed = SelectorProposer.ProposeSelector(hit, root);
        stdout.WriteLine($"Proposed selector: {proposed}  [{hit.ControlType} \"{hit.Name}\" at {hit.Bounds.X},{hit.Bounds.Y} {hit.Bounds.Width}x{hit.Bounds.Height}]");
        stdout.Write("Save as marker name (Enter to skip saving): ");
        stdout.Flush();
        var markerName = stdin.ReadLine()?.Trim();
        if (!string.IsNullOrEmpty(markerName))
        {
            stdout.WriteLine($"  {SelectorProposer.FormatSelectorMarkerDeclaration(markerName, proposed)}");
            SaveMarker(sidecarPath, writeFile, markerName, proposed);
        }
    }

    void SaveMarker(string? sidecarPath, Action<string, string>? writeFile, string markerName, string exprText)
    {
        if (string.IsNullOrWhiteSpace(sidecarPath) || writeFile is null) return;
        writeFile(markerName, exprText);
        stdout.WriteLine($"  Saved @{SelectorProposer.NormalizeMarkerName(markerName)} to {sidecarPath}");
    }
}

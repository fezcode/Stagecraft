using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Runner.Resolution;
using Stagecraft.Runner.Win32;
using Stagecraft.Timeline;

namespace Stagecraft.Runner.Picker;

public enum PickHotkey
{
    CapturePointF8,
    CaptureElementF9,
    FinishEsc,
}

public sealed record PickInputEvent(PickHotkey Hotkey, PixelPoint ScreenCursor);

public interface IPickInputSource
{
    PickInputEvent? NextEvent();
}

public sealed class ConsolePickInputSource(ISendInputInterop? interop = null) : IPickInputSource
{
    readonly ISendInputInterop input = interop ?? new Win32SendInputInterop();

    public PickInputEvent? NextEvent()
    {
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            var pos = input.GetCursorPos();
            if (key.Key == ConsoleKey.F8) return new PickInputEvent(PickHotkey.CapturePointF8, pos);
            if (key.Key == ConsoleKey.F9) return new PickInputEvent(PickHotkey.CaptureElementF9, pos);
            if (key.Key == ConsoleKey.Escape) return new PickInputEvent(PickHotkey.FinishEsc, pos);
        }
    }
}

/// <summary>
/// Interactive marker/selector picker session (spec 02 §9).
/// Supports capturing window-relative coordinate markers on F8, UIA element selectors on F9, and finishing on Esc.
/// </summary>
public sealed class PickSession(
    IUiaBackend uia,
    IHighlightOverlay overlay,
    IPickInputSource inputSource,
    TextReader stdin,
    TextWriter stdout)
{
    public int Run(string targetName, nint hwnd, PixelRect windowBounds, string? sidecarPath, Action<string, string>? writeFile)
    {
        stdout.WriteLine($"Picking in window \"{targetName}\" ({windowBounds.Width}x{windowBounds.Height} at {windowBounds.X},{windowBounds.Y}).");
        stdout.WriteLine("Hover over a point and press F8 to capture coordinates; F9 to capture the element under the cursor as a selector; Esc to finish.");

        while (true)
        {
            var evt = inputSource.NextEvent();
            if (evt is null || evt.Hotkey == PickHotkey.FinishEsc)
            {
                stdout.WriteLine("Picker finished.");
                break;
            }

            if (evt.Hotkey == PickHotkey.CapturePointF8)
            {
                var (relX, relY) = SelectorProposer.ToWindowRelativeCoordinates(evt.ScreenCursor, windowBounds);
                _ = overlay.HighlightAsync(new PixelRect(evt.ScreenCursor.X - 6, evt.ScreenCursor.Y - 6, 12, 12), $"({relX}, {relY})", 0.2);
                stdout.Write($"Captured point ({relX}, {relY}). Marker name (Enter to skip saving): ");
                stdout.Flush();
                var markerName = stdin.ReadLine()?.Trim();
                if (!string.IsNullOrEmpty(markerName))
                {
                    var decl = SelectorProposer.FormatPointMarkerDeclaration(markerName, relX, relY);
                    stdout.WriteLine($"  {decl}");
                    SaveMarker(sidecarPath, writeFile, markerName, $"({relX}, {relY})");
                }
            }
            else if (evt.Hotkey == PickHotkey.CaptureElementF9)
            {
                var root = uia.GetWindowRoot(hwnd);
                var hit = uia.GetElementAtPoint(evt.ScreenCursor);
                if (root is null || hit is null)
                {
                    stdout.WriteLine($"No UIA element found at ({evt.ScreenCursor.X}, {evt.ScreenCursor.Y}).");
                    continue;
                }

                _ = overlay.HighlightAsync(hit.Bounds, hit.Name, 0.25);
                var proposed = SelectorProposer.ProposeSelector(hit, root);
                stdout.WriteLine($"Proposed selector: {proposed}  [{hit.ControlType} \"{hit.Name}\" at {hit.Bounds.X},{hit.Bounds.Y} {hit.Bounds.Width}x{hit.Bounds.Height}]");
                stdout.Write("Save as marker name (Enter to skip saving): ");
                stdout.Flush();
                var markerName = stdin.ReadLine()?.Trim();
                if (!string.IsNullOrEmpty(markerName))
                {
                    var decl = SelectorProposer.FormatSelectorMarkerDeclaration(markerName, proposed);
                    stdout.WriteLine($"  {decl}");
                    SaveMarker(sidecarPath, writeFile, markerName, proposed);
                }
            }
        }

        return 0;
    }

    void SaveMarker(string? sidecarPath, Action<string, string>? writeFile, string markerName, string exprText)
    {
        if (string.IsNullOrWhiteSpace(sidecarPath) || writeFile is null) return;
        writeFile(markerName, exprText);
        stdout.WriteLine($"  Saved @{SelectorProposer.NormalizeMarkerName(markerName)} to {sidecarPath}");
    }
}

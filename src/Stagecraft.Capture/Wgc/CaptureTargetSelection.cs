using System.Globalization;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Semantics;
using Stagecraft.Runner.Abstractions;
using Stagecraft.Runner.Execution;
using Stagecraft.Timeline;

namespace Stagecraft.Capture.Wgc;

/// <summary>
/// Decides exactly what to capture from the script's <c>capture</c> declaration (spec 00 §6.1). It never widens
/// the capture: a window capture without a window handle is an error, not a grab of a desktop rectangle.
/// </summary>
public static class CaptureTargetSelection
{
    public static WgcCaptureTarget Choose(CaptureDecl? capture, WindowStateInfo? window, IReadOnlyList<DisplayMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        switch (capture?.Kind)
        {
            case CaptureKind.Monitor:
                return WgcCaptureTarget.ForMonitor(Resolve(capture.Monitor, monitors));

            case CaptureKind.Region:
            {
                var monitor = Resolve(capture.Monitor, monitors);
                var b = monitor.Bounds;
                var x = Coordinate(capture.RegionOrigin?.X, b.Width, monitor.Dpi);
                var y = Coordinate(capture.RegionOrigin?.Y, b.Height, monitor.Dpi);
                x = Math.Clamp(x, 0, b.Width - 1);
                y = Math.Clamp(y, 0, b.Height - 1);
                var (w, h) = capture.RegionSize ?? (b.Width - x, b.Height - y);
                return WgcCaptureTarget.ForRegion(monitor, new PixelRect(x, y, Math.Clamp(w, 1, b.Width - x), Math.Clamp(h, 1, b.Height - y)));
            }

            default:
            {
                var hwnd = ParseHwnd(window?.Hwnd);
                if (hwnd == 0)
                {
                    var name = capture?.TargetName ?? window?.TargetName ?? "the first target";
                    throw new RunnerException(
                        "STG2403",
                        $"Cannot capture `{name}`: its window was not found. Stagecraft captures only the declared window and never falls back to the desktop.");
                }
                return WgcCaptureTarget.ForWindow(hwnd);
            }
        }
    }

    public static DisplayMonitor Resolve(MonitorRef? monitor, IReadOnlyList<DisplayMonitor> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (monitors.Count == 0) throw new RunnerException("STG2404", "No monitors were found.");
        var match = monitor switch
        {
            null or { Primary: true } => monitors.FirstOrDefault(m => m.Primary) ?? monitors[0],
            { Index: { } i } => monitors.FirstOrDefault(m => m.Index == i),
            { Device: { } d } => monitors.FirstOrDefault(m => string.Equals(m.Device, d, StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
        return match ?? throw new RunnerException(
            "STG2404",
            $"Monitor {Describe(monitor)} does not exist; connected: {string.Join(", ", monitors.Select(m => $"{m.Index} ({m.Device}, {m.Bounds.Width}x{m.Bounds.Height})"))}");
    }

    static string Describe(MonitorRef? m) => m switch
    {
        null or { Primary: true } => "primary",
        { Index: { } i } => i.ToString(CultureInfo.InvariantCulture),
        { Device: { } d } => d,
        _ => "?",
    };

    static int Coordinate(Coord? coord, int extent, int dpi) => coord switch
    {
        null => 0,
        { Unit: CoordUnit.Percent } c => (int)Math.Round(c.Value / 100.0 * extent),
        { Unit: CoordUnit.Dp } c => (int)Math.Round(c.Value * dpi / 96.0),
        { } c => (int)Math.Round(c.Value),
    };

    static nint ParseHwnd(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var s = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
        return long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? (nint)value : 0;
    }
}

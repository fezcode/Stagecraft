using System.Globalization;
using Stagecraft.Lang.Checking;
using Stagecraft.Lang.Planning;

namespace Stagecraft.Cli.Commands;

/// <summary>
/// Prints the pre-run summary (target app/window, monitor, capture rectangle, estimated duration, panic key)
/// before any real-screen action (<c>dry-run --highlight</c>, <c>rehearse</c>, <c>run</c>) and waits for Enter
/// unless <c>--yes</c> is passed (spec 02 §2, spec 00 §6).
/// </summary>
static class PreRunPrompt
{
    public static bool ConfirmOrAbort(
        Plan plan,
        string actionName,
        bool movesMouseAndKeyboard,
        bool autoConfirm,
        double? speedOverride,
        TextReader stdin,
        TextWriter stdout)
    {
        var script = plan.Script;
        var targetSummary = script.Targets.Count == 0
            ? "(none declared)"
            : string.Join(", ", script.Targets.Select(FormatTarget));

        var captureSummary = FormatCapture(script);
        var speed = speedOverride ?? script.Header.Speed;
        var estLo = speed > 0 ? plan.Duration.Lo / speed : plan.Duration.Lo;
        var estHi = speed > 0 ? plan.Duration.Hi / speed : plan.Duration.Hi;
        var durationText = Math.Abs(estLo - estHi) < 0.05
            ? $"{estLo.ToString("0.1", CultureInfo.InvariantCulture)}s"
            : $"{estLo.ToString("0.1", CultureInfo.InvariantCulture)}–{estHi.ToString("0.1", CultureInfo.InvariantCulture)}s";

        stdout.WriteLine($"Stagecraft {actionName} summary:");
        stdout.WriteLine($"  target(s):  {targetSummary}");
        stdout.WriteLine($"  capture:    {captureSummary}");
        stdout.WriteLine($"  duration:   ~{durationText} (speed {speed.ToString("0.##", CultureInfo.InvariantCulture)}x)");
        stdout.WriteLine("  panic key:  Ctrl+Alt+Pause (immediately releases inputs and aborts)");
        if (movesMouseAndKeyboard)
        {
            stdout.WriteLine("  notice:     THIS RUN WILL MOVE THE REAL MOUSE AND INJECT KEYBOARD INPUT.");
        }

        if (autoConfirm)
        {
            return true;
        }

        stdout.Write("Press Enter to start, or 'n' to cancel: ");
        stdout.Flush();
        var line = stdin.ReadLine();
        if (line is null) return false;
        var trimmed = line.Trim();
        return trimmed.Length == 0
               || string.Equals(trimmed, "y", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase);
    }

    static string FormatTarget(TargetDecl t)
    {
        var mode = t.Attach ? "attach" : (t.Launch is not null ? $"launch \"{t.Launch.Display}\"" : "window");
        var mon = t.Place?.Monitor is { } m
            ? (m.Primary ? " on primary monitor" : m.Index is { } idx ? $" on monitor {idx}" : $" on {m.Device}")
            : "";
        var sz = t.Place?.Size is { } s ? $" ({s.W}x{s.H})" : "";
        return $"{t.Name} [{mode}{mon}{sz}]";
    }

    static string FormatCapture(BoundScript script)
    {
        if (script.Capture is { } cap)
        {
            return cap.Kind switch
            {
                CaptureKind.Window => $"window \"{cap.TargetName ?? script.Targets.FirstOrDefault()?.Name ?? "target"}\"",
                CaptureKind.Monitor => $"monitor {(cap.Monitor?.Index?.ToString(CultureInfo.InvariantCulture) ?? "primary")}",
                CaptureKind.Region => $"region {cap.RegionSize?.W ?? 0}x{cap.RegionSize?.H ?? 0}",
                _ => "window",
            };
        }
        var first = script.Targets.FirstOrDefault();
        return first is not null ? $"window \"{first.Name}\" (only declared window)" : "window";
    }
}

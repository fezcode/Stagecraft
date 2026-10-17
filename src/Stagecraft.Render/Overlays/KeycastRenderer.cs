using System.Text.Json;
using SkiaSharp;
using Stagecraft.Render.Themes;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Overlays;

/// <summary>
/// Renders keycast pills/bars/minimal overlays and mouse-cast badges from <c>key.down/up</c>, <c>text.typed</c>,
/// and <c>pointer.down/up</c> events (spec 03 §6).
/// </summary>
public static class KeycastRenderer
{
    public static void Draw(
        SKCanvas canvas,
        int canvasWidth,
        int canvasHeight,
        double sourceTime,
        IReadOnlyList<TakeEvent> events,
        string style,
        RenderTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(theme);

        if (string.Equals(style, "off", StringComparison.OrdinalIgnoreCase)) return;

        // Check if keycast was disabled by directive
        var lastKeycastDir = events
            .OfType<DirectiveEvent>()
            .Where(d => d.Name == "keycast" && d.T <= sourceTime)
            .OrderBy(d => d.T)
            .LastOrDefault();
        if (lastKeycastDir is not null &&
            lastKeycastDir.Args.TryGetValue("enabled", out var en) &&
            en.ValueKind == JsonValueKind.False)
        {
            return;
        }

        var showMouse = lastKeycastDir is not null &&
                        lastKeycastDir.Args.TryGetValue("show-mouse", out var sm) &&
                        sm.ValueKind == JsonValueKind.True;

        var (label, age, totalWindow) = FindActiveDisplay(events, sourceTime, showMouse);
        if (string.IsNullOrEmpty(label)) return;

        // Rise + fade 160 ms entrance/exit (spec 03 §6)
        var alphaFactor = 1.0;
        var yOffset = 0.0f;
        if (age < 0.160)
        {
            var p = age / 0.160;
            alphaFactor = p;
            yOffset = (float)((1.0 - p) * 10.0);
        }
        else if (totalWindow - age < 0.160)
        {
            var p = Math.Max(0.0, (totalWindow - age) / 0.160);
            alphaFactor = p;
        }

        var alpha = (byte)Math.Clamp((int)(alphaFactor * 240), 0, 255);
        if (alpha < 5) return;

        using var typeface = SKTypeface.FromFamilyName(theme.FontMono, SKFontStyle.Bold);
        using var font = new SKFont(typeface, style == "minimal" ? 15f : 18f);
        var textWidth = font.MeasureText(label);

        var padX = 18f;
        var boxW = textWidth + padX * 2f;
        var boxH = (style == "minimal" ? 28f : 38f);

        float boxX;
        float boxY;
        if (string.Equals(style, "minimal", StringComparison.OrdinalIgnoreCase))
        {
            boxX = canvasWidth - boxW - 24f;
            boxY = canvasHeight - boxH - 24f + yOffset;
        }
        else
        {
            boxX = (canvasWidth - boxW) * 0.5f;
            boxY = canvasHeight - boxH - 36f + yOffset;
        }

        var rect = new SKRect(boxX, boxY, boxX + boxW, boxY + boxH);
        var bg = RenderTheme.ParseColor(theme.KeycastBg, alpha);
        var fg = RenderTheme.ParseColor(theme.KeycastFg, alpha);
        var accent = RenderTheme.ParseColor(theme.Accent, (byte)(alpha * 0.85f));

        using var bgPaint = new SKPaint { Color = bg, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var borderPaint = new SKPaint { Color = accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f };
        using var textPaint = new SKPaint { Color = fg, IsAntialias = true };

        canvas.DrawRoundRect(rect, 10f, 10f, bgPaint);
        canvas.DrawRoundRect(rect, 10f, 10f, borderPaint);
        canvas.DrawText(label, boxX + padX, boxY + boxH * 0.68f, SKTextAlign.Left, font, textPaint);
    }

    public static (string? Label, double Age, double Window) FindActiveDisplay(
        IReadOnlyList<TakeEvent> events,
        double t,
        bool showMouse)
    {
        const double holdWindow = 1.2; // cleared 1.2 s after last key (spec 03 §6)

        // 1. Growing typed text string (or secret •••)
        var typed = events.OfType<TextTypedEvent>()
            .Where(e => t >= e.T && t <= e.T + holdWindow)
            .OrderBy(e => e.T)
            .LastOrDefault();
        if (typed is not null)
        {
            var rawDisplay = !string.IsNullOrEmpty(typed.Display) ? typed.Display : typed.Text;
            var elapsed = t - typed.T;
            var charsToShow = Math.Clamp((int)Math.Ceiling((elapsed / 0.35) * rawDisplay.Length), 1, rawDisplay.Length);
            return (rawDisplay[..charsToShow], elapsed, holdWindow);
        }

        // 2. Key down chords
        var keyDown = events.OfType<KeyDownEvent>()
            .Where(e => t >= e.T && t <= e.T + holdWindow)
            .OrderBy(e => e.T)
            .LastOrDefault();
        if (keyDown is not null)
        {
            var display = !string.IsNullOrEmpty(keyDown.Display) ? keyDown.Display : keyDown.Key;
            return (display, t - keyDown.T, holdWindow);
        }

        // 3. Optional mouse cast
        if (showMouse)
        {
            var down = events.OfType<PointerDownEvent>()
                .Where(e => t >= e.T && t <= e.T + 0.8)
                .OrderBy(e => e.T)
                .LastOrDefault();
            if (down is not null)
            {
                var btnLabel = down.Button.ToLowerInvariant() switch
                {
                    "right" => "Right-click",
                    "middle" => "Middle-click",
                    _ => "Click",
                };
                return (btnLabel, t - down.T, 0.8);
            }
        }

        return (null, 0, holdWindow);
    }
}

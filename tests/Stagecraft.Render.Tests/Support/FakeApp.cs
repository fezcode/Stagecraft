using SkiaSharp;
using Stagecraft.Render.Text;
using Stagecraft.Runner.Fakes;
using Stagecraft.Timeline;
using Stagecraft.Timeline.Events;

namespace Stagecraft.Render.Tests.Support;

/// <summary>
/// A deterministic, UI-like "application" painted for any time t (1280×800 design, scaled to the capture size):
/// title bar, sidebar tabs, a search field that shows what was typed, a Save button that reacts to clicks, code lines,
/// and a "secrets" panel that slides to the right (for tracked redaction). No real window is ever captured.
/// </summary>
public sealed class FakeApp
{
    public const int DesignWidth = 1280;
    public const int DesignHeight = 800;

    readonly IReadOnlyList<TakeEvent> events;
    readonly float s;

    public FakeApp(IReadOnlyList<TakeEvent> events, int width, int height)
    {
        this.events = events;
        Width = width;
        Height = height;
        s = width / (float)DesignWidth;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Design-space rects of the targets (scaled by the capture size).</summary>
    public static (int X, int Y, int W, int H) Search => (250, 52, 380, 40);
    public static (int X, int Y, int W, int H) Save => (1110, 52, 140, 40);
    public static (int X, int Y, int W, int H) Tab(int i) => (12, 66 + i * 44, 196, 36);
    public static readonly string[] Tabs = ["api", "web", "worker", "tests"];

    public static (int X, int Y, int W, int H) SecretsAt(double t) => ((int)Math.Round(820 + Math.Min(t, 20) * 18), 660, 300, 64);

    /// <summary>Registers every target with the fake resolver, in screen coordinates for a capture of the given size.</summary>
    public static void Register(FakeTargetResolver r, FakeClock clock, int width)
    {
        var k = width / (double)DesignWidth;
        (int, int, int, int) S((int X, int Y, int W, int H) d) => ((int)(d.X * k), (int)(d.Y * k), (int)(d.W * k), (int)(d.H * k));
        void At(string key, (int X, int Y, int W, int H) d, string type)
        {
            var (x, y, w, h) = S(d);
            r.At(key, x, y, w, h, type);
        }
        At("field:\"Search\"", Search, "Edit");
        At("button:\"Save\"", Save, "Button");
        for (var i = 0; i < Tabs.Length; i++) At($"tab:\"{Tabs[i]}\"", Tab(i), "TabItem");
        r.RegisterDynamic("pane:\"secrets\"", () =>
        {
            var (x, y, w, h) = S(SecretsAt(clock.Now));
            var b = RealTake.CaptureBounds;
            var rect = new PixelRect(b.X + x, b.Y + y, w, h);
            return new Runner.Abstractions.ResolvedTarget(new PixelPoint(rect.X + w / 2, rect.Y + h / 2), rect, "pane", new ElementMetadata("secrets", null, "Pane", null));
        });
    }

    public void Paint(SKCanvas c, double t)
    {
        ArgumentNullException.ThrowIfNull(c);
        c.Save();
        c.Scale(s);
        c.Clear(new SKColor(24, 26, 33));
        using var p = new SKPaint { IsAntialias = true };
        using var ui = TextKit.Font(FontRole.Ui, 500, 15);
        using var bold = TextKit.Font(FontRole.Ui, 600, 15);
        using var mono = TextKit.Font(FontRole.Mono, 400, 14);

        // Title bar with traffic dots and a title.
        p.Color = new SKColor(32, 35, 44);
        c.DrawRect(0, 0, DesignWidth, 40, p);
        SKColor[] dots = [new(255, 95, 86), new(255, 189, 46), new(39, 201, 63)];
        for (var i = 0; i < 3; i++)
        {
            p.Color = dots[i];
            c.DrawCircle(20 + i * 20, 20, 6, p);
        }
        TextKit.Draw(c, "orbit — workspace", DesignWidth / 2f, 25, ui, new SKColor(160, 166, 180), SKTextAlign.Center);

        // Sidebar tabs; the drag in the showcase moves "web" onto "api".
        p.Color = new SKColor(29, 31, 40);
        c.DrawRect(0, 40, 220, DesignHeight - 40, p);
        var down = LastDown(t);
        for (var i = 0; i < Tabs.Length; i++)
        {
            var (x, y, w, h) = Tab(i);
            var active = i == 0;
            p.Color = active ? new SKColor(52, 56, 74) : new SKColor(36, 39, 50);
            c.DrawRoundRect(SKRect.Create(x, y, w, h), 8, 8, p);
            p.Color = new[] { new SKColor(124, 92, 255), new SKColor(34, 211, 238), new SKColor(250, 204, 21), new SKColor(34, 197, 94) }[i];
            c.DrawCircle(x + 18, y + h / 2f, 5, p);
            TextKit.Draw(c, Tabs[i], x + 34, y + 23, active ? bold : ui, new SKColor(222, 226, 236));
        }

        // Search field with the typed text and a caret.
        var (sx, sy, sw, sh) = Search;
        var focused = FirstDownIn(Search) is { } fd && fd <= t;
        p.Color = new SKColor(18, 20, 26);
        c.DrawRoundRect(SKRect.Create(sx, sy, sw, sh), 8, 8, p);
        p.Style = SKPaintStyle.Stroke;
        p.StrokeWidth = 1.5f;
        p.Color = focused ? new SKColor(124, 92, 255) : new SKColor(60, 64, 80);
        c.DrawRoundRect(SKRect.Create(sx, sy, sw, sh), 8, 8, p);
        p.Style = SKPaintStyle.Fill;
        var typed = string.Concat(events.OfType<KeyDownEvent>().Where(k => k.Chord is null && k.T <= t).Select(k => k.Display));
        TextKit.Draw(c, typed.Length > 0 ? typed : "Search files…", sx + 14, sy + 26, ui, typed.Length > 0 ? new SKColor(236, 238, 245) : new SKColor(110, 116, 132));
        if (focused && (int)(t * 2) % 2 == 0)
        {
            p.Color = new SKColor(236, 238, 245);
            c.DrawRect(sx + 15 + TextKit.Width(typed, ui), sy + 10, 1.5f, 20, p);
        }

        // Save button: pressed while the button is held over it, "Saved" afterwards.
        var (bx, by, bw, bh) = Save;
        var pressed = down is { } dd && Inside(Save, dd.X, dd.Y) && UpAfter(dd.T) > t;
        var saved = FirstDownIn(Save) is { } st && st <= t;
        p.Color = pressed ? new SKColor(96, 70, 220) : new SKColor(124, 92, 255);
        c.DrawRoundRect(SKRect.Create(bx, by + (pressed ? 1 : 0), bw, bh), 8, 8, p);
        TextKit.Draw(c, saved && !pressed ? "Saved ✓" : "Save", bx + bw / 2f, by + 26, bold, SKColors.White, SKTextAlign.Center);

        // Code lines.
        var rng = new Random(11);
        for (var line = 0; line < 22; line++)
        {
            var y = 130 + line * 24;
            TextKit.Draw(c, (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 262, y + 12, mono, new SKColor(80, 86, 104));
            var x = 300f + (line % 5 == 0 ? 0 : 24 * (line % 3));
            var tokens = 2 + rng.Next(6);
            for (var k = 0; k < tokens; k++)
            {
                var w = 30 + rng.Next(110);
                p.Color = new[] { new SKColor(197, 134, 192), new SKColor(156, 220, 254), new SKColor(206, 145, 120), new SKColor(181, 206, 168), new SKColor(212, 212, 212) }[rng.Next(5)].WithAlpha(210);
                c.DrawRoundRect(SKRect.Create(x, y, w, 12), 3, 3, p);
                x += w + 10;
            }
        }

        // The sliding secrets panel (a fake API token).
        var (px, py, pw, ph) = SecretsAt(t);
        p.Color = new SKColor(44, 30, 36);
        c.DrawRoundRect(SKRect.Create(px, py, pw, ph), 10, 10, p);
        TextKit.Draw(c, "API_TOKEN", px + 16, py + 24, bold, new SKColor(251, 113, 133));
        TextKit.Draw(c, "sk-live-7f3a9c21e0b44d", px + 16, py + 48, mono, new SKColor(236, 238, 245));
        c.Restore();
    }

    static bool Inside((int X, int Y, int W, int H) r, double x, double y) => x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H;

    PointerDownEvent? LastDown(double t) => events.OfType<PointerDownEvent>().LastOrDefault(d => d.T <= t) is { } d
        ? d with { X = (int)(d.X / s), Y = (int)(d.Y / s) }
        : null;

    double UpAfter(double t) => events.OfType<PointerUpEvent>().FirstOrDefault(u => u.T >= t)?.T ?? double.PositiveInfinity;

    double? FirstDownIn((int X, int Y, int W, int H) r) =>
        events.OfType<PointerDownEvent>().FirstOrDefault(d => Inside(r, d.X / s, d.Y / s))?.T;
}

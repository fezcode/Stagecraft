using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Stagecraft.Studio.Design;
using Stagecraft.Studio.Workspace;

namespace Stagecraft.Studio.Editor;

/// <summary>
/// The script's timeline: a ruler, one row per track and a playhead. Dragging scrubs, clicking a block selects it
/// and jumps to its line, Ctrl+wheel zooms around the pointer and the wheel pans.
/// </summary>
internal sealed class TimelineView : Control
{
    const double Gutter = 96;
    const double RulerHeight = 24;
    const double TrackHeight = 28;
    static readonly (TimelineTrack Track, string Name)[] Tracks =
        [(TimelineTrack.Scenes, "Scenes"), (TimelineTrack.Actions, "Actions"), (TimelineTrack.Effects, "Effects"), (TimelineTrack.Input, "Input")];

    TimelineModel model = TimelineModel.Empty;
    double playhead;
    double zoom = 1;
    double offset;
    bool scrubbing;
    TimelineBlock? selected;

    public TimelineView()
    {
        ClipToBounds = true;
        Focusable = true;
        Height = RulerHeight + Tracks.Length * TrackHeight + 8;
    }

    public event Action<double>? Scrubbed;
    public event Action<TimelineBlock>? BlockActivated;

    public TimelineModel Model
    {
        get => model;
        set
        {
            model = value ?? TimelineModel.Empty;
            if (selected is not null && !model.Blocks.Contains(selected)) selected = null;
            playhead = Math.Clamp(playhead, 0, Math.Max(0, model.Duration));
            InvalidateVisual();
        }
    }

    public double Playhead
    {
        get => playhead;
        set
        {
            playhead = Math.Clamp(value, 0, Math.Max(0, model.Duration));
            InvalidateVisual();
        }
    }

    public TimelineBlock? Selected => selected;

    /// <summary>Selects the block that starts at <paramref name="line"/> (the editor caret moved there).</summary>
    public void SelectLine(int line)
    {
        var block = model.Blocks.Where(b => b.Line == line).OrderBy(b => b.Track).FirstOrDefault();
        if (block == selected) return;
        selected = block;
        InvalidateVisual();
    }

    double Duration => Math.Max(model.Duration, 1);

    double PixelsPerSecond => Math.Max(1, (Bounds.Width - Gutter - 16) / Duration * zoom);

    double X(double t) => Gutter + (t - offset) * PixelsPerSecond;

    double T(double x) => offset + (x - Gutter) / PixelsPerSecond;

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        context.FillRectangle(Tokens.Brush(p => p.Window), new Rect(Bounds.Size));
        var typeface = new Typeface(Ui.Body);
        var muted = Tokens.Brush(p => p.Faint);
        var line = new Pen(Tokens.Brush(p => p.Line), 1);

        // Ruler ticks every "nice" interval that leaves at least 70 px between labels.
        var step = NiceStep(70 / PixelsPerSecond);
        using (context.PushClip(new Rect(Gutter, 0, Math.Max(0, width - Gutter), Bounds.Height)))
        {
            for (var t = Math.Floor(offset / step) * step; X(t) < width; t += step)
            {
                if (t < 0) continue;
                var x = Math.Round(X(t)) + 0.5;
                context.DrawLine(line, new Point(x, RulerHeight - 6), new Point(x, Bounds.Height));
                Text(context, Label(t, step), new Point(x + 4, 5), typeface, 10, muted);
            }
        }
        context.DrawLine(line, new Point(0, RulerHeight + 0.5), new Point(width, RulerHeight + 0.5));

        for (var i = 0; i < Tracks.Length; i++)
        {
            var top = RulerHeight + i * TrackHeight;
            Text(context, Tracks[i].Name, new Point(16, top + 7), typeface, 11, Tokens.Brush(p => p.Muted));
            using (context.PushClip(new Rect(Gutter, top, Math.Max(0, width - Gutter), TrackHeight)))
            {
                foreach (var block in model.Blocks.Where(b => b.Track == Tracks[i].Track))
                {
                    DrawBlock(context, block, top, typeface);
                }
            }
        }

        if (model.Blocks.Count == 0)
        {
            Text(context, "The timeline fills in once the script has actions.", new Point(Gutter, RulerHeight + 10), typeface, 12, muted);
        }

        // Playhead.
        var px = Math.Round(X(playhead)) + 0.5;
        if (px >= Gutter)
        {
            var accent = Tokens.Brush(p => p.Accent);
            context.DrawLine(new Pen(accent, 1.5), new Point(px, 0), new Point(px, Bounds.Height));
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(new Point(px - 5, 0), true);
                g.LineTo(new Point(px + 5, 0));
                g.LineTo(new Point(px + 5, 7));
                g.LineTo(new Point(px, 12));
                g.LineTo(new Point(px - 5, 7));
                g.EndFigure(true);
            }
            context.DrawGeometry(accent, null, head);
        }
    }

    void DrawBlock(DrawingContext context, TimelineBlock block, double top, Typeface typeface)
    {
        var isSelected = block == selected;
        var x0 = X(block.Start);
        if (block.End <= block.Start)
        {
            // A mark: a small diamond.
            var c = new Point(x0, top + TrackHeight / 2);
            var diamond = new StreamGeometry();
            using (var g = diamond.Open())
            {
                g.BeginFigure(new Point(c.X, c.Y - 5), true);
                g.LineTo(new Point(c.X + 5, c.Y));
                g.LineTo(new Point(c.X, c.Y + 5));
                g.LineTo(new Point(c.X - 5, c.Y));
                g.EndFigure(true);
            }
            context.DrawGeometry(Tokens.Brush(isSelected ? p => p.Accent : p => p.AccentSoft), null, diamond);
            return;
        }
        var rect = new Rect(x0, top + 4, Math.Max(3, X(block.End) - x0 - 2), TrackHeight - 8);
        Func<Palette, string> fill = block.Track switch
        {
            TimelineTrack.Scenes => p => p.Active,
            TimelineTrack.Effects => p => p.WarnSurface,
            _ => p => p.Raised,
        };
        context.DrawRectangle(Tokens.Brush(fill), new Pen(Tokens.Brush(isSelected ? p => p.Accent : p => p.LineButton), isSelected ? 1.5 : 1), rect, 5, 5);
        if (rect.Width > 26)
        {
            var text = new FormattedText(block.Title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11,
                Tokens.Brush(block.Track == TimelineTrack.Effects ? p => p.Warn : p => p.TextButton))
            {
                MaxTextWidth = rect.Width - 12,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            context.DrawText(text, new Point(rect.X + 6, rect.Y + (rect.Height - text.Height) / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (p.X < Gutter) return;
        Focus();
        var trackIndex = (int)Math.Floor((p.Y - RulerHeight) / TrackHeight);
        if (p.Y > RulerHeight && trackIndex >= 0 && trackIndex < Tracks.Length
            && model.Hit(Tracks[trackIndex].Track, T(p.X), 6 / PixelsPerSecond) is { } block)
        {
            selected = block;
            Playhead = block.Start;
            Scrubbed?.Invoke(playhead);
            if (block.Line > 0) BlockActivated?.Invoke(block);
            e.Handled = true;
            return;
        }
        scrubbing = true;
        e.Pointer.Capture(this);
        ScrubTo(p.X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (scrubbing) ScrubTo(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!scrubbing) return;
        scrubbing = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var x = e.GetPosition(this).X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            var anchor = T(x);
            zoom = Math.Clamp(zoom * (e.Delta.Y > 0 ? 1.25 : 0.8), 1, 200);
            offset = anchor - (x - Gutter) / PixelsPerSecond;
        }
        else
        {
            offset -= (e.Delta.Y + e.Delta.X) * 60 / PixelsPerSecond;
        }
        var visible = (Bounds.Width - Gutter - 16) / PixelsPerSecond;
        offset = Math.Clamp(offset, 0, Math.Max(0, Duration - visible));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var frame = 1 / 30.0;
        if (e.Key == Key.Left) { Playhead = playhead - (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : frame); Scrubbed?.Invoke(playhead); e.Handled = true; }
        else if (e.Key == Key.Right) { Playhead = playhead + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : frame); Scrubbed?.Invoke(playhead); e.Handled = true; }
        else if (e.Key == Key.Home) { Playhead = 0; Scrubbed?.Invoke(playhead); e.Handled = true; }
        else if (e.Key == Key.End) { Playhead = model.Duration; Scrubbed?.Invoke(playhead); e.Handled = true; }
    }

    void ScrubTo(double x)
    {
        Playhead = T(x);
        Scrubbed?.Invoke(playhead);
    }

    static void Text(DrawingContext context, string text, Point at, Typeface typeface, double size, IBrush brush) =>
        context.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush), at);

    static double NiceStep(double minimum)
    {
        foreach (var s in new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300 })
        {
            if (s >= minimum) return s;
        }
        return 600;
    }

    static string Label(double t, double step) =>
        t >= 60 ? $"{(int)(t / 60)}:{t % 60:00}" : t.ToString(step < 1 ? "0.0#" : "0", CultureInfo.InvariantCulture) + "s";
}

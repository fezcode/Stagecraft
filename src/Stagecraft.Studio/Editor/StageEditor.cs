using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using Stagecraft.Lang.Diagnostics;
using Stagecraft.Studio.Design;

namespace Stagecraft.Studio.Editor;

/// <summary>
/// The script editor: AvaloniaEdit with the .stage grammar, wavy underlines for problems (hover for the message),
/// and a highlight on the line a run is executing.
/// </summary>
internal sealed class StageEditor : Border
{
    readonly TextEditor editor;
    readonly ProblemUnderlines underlines = new();
    readonly RunLineHighlight runLine = new();
    bool settingText;

    public StageEditor()
    {
        editor = new TextEditor
        {
            FontFamily = Ui.Code,
            FontSize = 13,
            ShowLineNumbers = true,
            Background = Tokens.Brush(p => p.Window),
            Foreground = Tokens.Brush(p => p.CodeText),
            LineNumbersForeground = Tokens.Brush(p => p.Faint),
            Padding = new Thickness(6, 10, 0, 10),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            WordWrap = false,
        };
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.IndentationSize = 2;
        editor.Options.HighlightCurrentLine = true;
        editor.Options.EnableHyperlinks = false;
        editor.TextArea.SelectionBrush = Tokens.Brush(p => p.Selection);
        editor.TextArea.TextView.CurrentLineBackground = Tokens.Brush(p => p.CurrentLine);
        editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        editor.TextArea.Caret.CaretBrush = Tokens.Brush(p => p.Accent);
        editor.TextArea.TextView.Margin = new Thickness(14, 0, 0, 0);
        editor.TextArea.TextView.BackgroundRenderers.Add(runLine);
        editor.TextArea.TextView.BackgroundRenderers.Add(underlines);

        var installation = editor.InstallTextMate(new StageGrammar());
        installation.SetGrammar(StageGrammar.Scope);

        editor.TextChanged += (_, _) => { if (!settingText) TextChanged?.Invoke(editor.Text); };
        editor.TextArea.Caret.PositionChanged += (_, _) => CaretMoved?.Invoke(editor.TextArea.Caret.Line, editor.TextArea.Caret.Column);
        editor.TextArea.TextView.PointerMoved += OnPointerMoved;
        Child = editor;
    }

    public event Action<string>? TextChanged;
    public event Action<int, int>? CaretMoved;

    public string Text => editor.Text;

    internal TextEditor Inner => editor;

    /// <summary>Replaces the whole text (opening a script) without raising <see cref="TextChanged"/>.</summary>
    public void Load(string text)
    {
        settingText = true;
        try
        {
            editor.Document = new TextDocument(text);
            editor.TextArea.TextView.Redraw();
        }
        finally
        {
            settingText = false;
        }
    }

    /// <summary>Replaces text in place (format, quick fix) keeping the caret line where possible.</summary>
    public void ReplaceAll(string text)
    {
        var line = editor.TextArea.Caret.Line;
        editor.Document.Replace(0, editor.Document.TextLength, text);
        editor.TextArea.Caret.Line = Math.Min(line, editor.Document.LineCount);
    }

    public void Replace(int offset, int length, string text) => editor.Document.Replace(offset, length, text);

    public void ShowProblems(IReadOnlyList<Diagnostic> diagnostics)
    {
        underlines.Diagnostics = diagnostics;
        editor.TextArea.TextView.InvalidateLayer(underlines.Layer);
    }

    /// <summary>Highlights the line the run is executing (null to clear) and scrolls it into view.</summary>
    public void ShowRunLine(int? line)
    {
        runLine.Line = line;
        if (line is { } l && l <= editor.Document.LineCount) editor.ScrollToLine(l);
        editor.TextArea.TextView.InvalidateLayer(runLine.Layer);
    }

    public void GoTo(int line, int column = 1)
    {
        if (line < 1 || line > editor.Document.LineCount) return;
        editor.TextArea.Caret.Position = new TextViewPosition(line, Math.Max(1, column));
        editor.ScrollToLine(line);
        editor.TextArea.Focus();
    }

    public void FocusText() => editor.TextArea.Focus();

    void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        var view = editor.TextArea.TextView;
        var position = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
        Diagnostic? hit = null;
        if (position is { } p)
        {
            var offset = editor.Document.GetOffset(p.Location);
            hit = underlines.Diagnostics.FirstOrDefault(d => offset >= d.Span.Start.Offset && offset <= Math.Max(d.Span.End.Offset, d.Span.Start.Offset + 1));
        }
        ToolTip.SetTip(view, hit is null ? null : $"{hit.Code}  {hit.Message}");
        ToolTip.SetIsOpen(view, hit is not null);
    }

    sealed class ProblemUnderlines : IBackgroundRenderer
    {
        public IReadOnlyList<Diagnostic> Diagnostics { get; set; } = [];
        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Diagnostics.Count == 0 || !textView.VisualLinesValid) return;
            var length = textView.Document.TextLength;
            foreach (var d in Diagnostics)
            {
                var start = Math.Clamp(d.Span.Start.Offset, 0, length);
                var end = Math.Clamp(Math.Max(d.Span.End.Offset, start + 1), 0, length);
                if (end <= start) continue;
                var colour = d.Severity == Severity.Error ? Tokens.ColorOf(p => p.Error) : Tokens.ColorOf(p => p.Warn);
                var pen = new Pen(new SolidColorBrush(colour), 1.2);
                var segment = new TextSegment { StartOffset = start, EndOffset = end };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    drawingContext.DrawGeometry(null, pen, Wave(rect.BottomLeft, rect.Width));
                }
            }
        }

        static StreamGeometry Wave(Point origin, double width)
        {
            var geometry = new StreamGeometry();
            using var ctx = geometry.Open();
            ctx.BeginFigure(new Point(origin.X, origin.Y - 1), false);
            for (double x = 0, up = 1; x < width; x += 3, up = -up)
            {
                ctx.LineTo(new Point(origin.X + Math.Min(x + 3, width), origin.Y - 1 + up * 1.5));
            }
            ctx.EndFigure(false);
            return geometry;
        }
    }

    sealed class RunLineHighlight : IBackgroundRenderer
    {
        public int? Line { get; set; }
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Line is not { } line || line < 1 || line > textView.Document.LineCount || !textView.VisualLinesValid) return;
            var docLine = textView.Document.GetLineByNumber(line);
            var segment = new TextSegment { StartOffset = docLine.Offset, EndOffset = docLine.EndOffset };
            var fill = new SolidColorBrush(Tokens.ColorOf(p => p.Accent), 0.12);
            var bar = new SolidColorBrush(Tokens.ColorOf(p => p.Accent));
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment, extendToFullWidthAtLineEnd: true))
            {
                drawingContext.FillRectangle(fill, new Rect(0, rect.Top, textView.Bounds.Width, rect.Height));
                drawingContext.FillRectangle(bar, new Rect(0, rect.Top, 3, rect.Height));
            }
        }
    }
}

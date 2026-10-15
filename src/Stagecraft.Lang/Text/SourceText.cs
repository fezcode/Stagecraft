namespace Stagecraft.Lang.Text;

/// <summary>A position in a source file: 0-based offset, 1-based line and column (UTF-16 code units).</summary>
public readonly record struct SourcePosition(int Offset, int Line, int Column)
{
    public override string ToString() => $"{Line}:{Column}";
}

public readonly record struct SourceSpan(SourcePosition Start, SourcePosition End)
{
    public bool IsEmpty => Start.Offset == End.Offset;

    public static SourceSpan Cover(SourceSpan a, SourceSpan b) =>
        new(a.Start.Offset <= b.Start.Offset ? a.Start : b.Start, a.End.Offset >= b.End.Offset ? a.End : b.End);

    public override string ToString() => $"{Start}-{End}";
}

/// <summary>The text of one script with a line map. A leading UTF-8 BOM is removed from <see cref="Text"/>.</summary>
public sealed class SourceText
{
    readonly int[] lineStarts;

    public SourceText(string path, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Path = path;
        HasBom = text.Length > 0 && text[0] == '﻿';
        Text = HasBom ? text[1..] : text;
        lineStarts = ComputeLineStarts(Text);
        NewLine = DetectNewLine(Text);
    }

    public string Path { get; }
    public string Text { get; }
    public bool HasBom { get; }

    /// <summary>"\r\n" when the first line break is CRLF, otherwise "\n".</summary>
    public string NewLine { get; }

    public int LineCount => lineStarts.Length;

    public SourcePosition PositionAt(int offset)
    {
        offset = Math.Clamp(offset, 0, Text.Length);
        var index = Array.BinarySearch(lineStarts, offset);
        if (index < 0) index = ~index - 1;
        return new SourcePosition(offset, index + 1, offset - lineStarts[index] + 1);
    }

    public SourceSpan SpanOf(int start, int end) => new(PositionAt(start), PositionAt(end));

    public string LineText(int line)
    {
        if (line < 1 || line > lineStarts.Length) return "";
        var start = lineStarts[line - 1];
        var end = line < lineStarts.Length ? lineStarts[line] : Text.Length;
        return Text[start..end].TrimEnd('\r', '\n');
    }

    static int[] ComputeLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                starts.Add(i + 1);
            }
            else if (c == '\n')
            {
                starts.Add(i + 1);
            }
        }
        return [.. starts];
    }

    static string DetectNewLine(string text)
    {
        var i = text.IndexOfAny(['\r', '\n']);
        return i >= 0 && text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\n";
    }
}

using System.Collections.Concurrent;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Stagecraft.Slides.Text;

/// <summary>A shaped word: glyphs with x offsets (tracking applied), their source clusters, and the advance width.</summary>
public sealed record ShapedRun(
    SKTypeface Typeface,
    float Size,
    ushort[] Glyphs,
    float[] X,
    int[] Clusters,
    float Width,
    bool RightToLeft);

/// <summary>
/// HarfBuzz shaping (kerning, ligatures, Arabic joining, RTL glyph order) with letter-spacing and per-word font fallback
/// for scripts the bundled faces do not cover. Results are cached; typefaces come from <c>FontLibrary</c>.
/// </summary>
static class TextShaper
{
    static readonly ConcurrentDictionary<(nint Face, int Size, int Tracking, string Text), ShapedRun> Cache = new();
    static readonly ConcurrentDictionary<nint, SKShaper> Shapers = new();
    static readonly ConcurrentDictionary<(nint Face, int Cp), SKTypeface> Fallbacks = new();

    public static ShapedRun Shape(string text, SKTypeface face, float size, float trackingPx)
    {
        var key = (face.Handle, (int)Math.Round(size * 64), (int)Math.Round(trackingPx * 64), text);
        return Cache.GetOrAdd(key, _ => ShapeUncached(text, ChooseFace(text, face), size, trackingPx));
    }

    public static bool IsRightToLeft(string text) => text.Any(IsRtlChar);

    static bool IsRtlChar(char c) => c is >= '֐' and <= 'ࣿ' or >= 'יִ' and <= '﷿' or >= 'ﹰ' and <= '﻿';

    /// <summary>The bundled face if it covers the word, otherwise a system face that does (Hebrew, Arabic, CJK, emoji).</summary>
    static SKTypeface ChooseFace(string text, SKTypeface face)
    {
        using var font = new SKFont(face, 12);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value <= 0x20 || char.IsControl((char)Math.Min(rune.Value, char.MaxValue))) continue;
            if (font.GetGlyph(rune.Value) != 0) continue;
            return Fallbacks.GetOrAdd((face.Handle, rune.Value), k =>
                SKFontManager.Default.MatchCharacter(face.FamilyName, face.FontStyle, null, k.Cp) ?? face);
        }
        return face;
    }

    static ShapedRun ShapeUncached(string text, SKTypeface face, float size, float trackingPx)
    {
        using var font = new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias, Hinting = SKFontHinting.None };
        var shaper = Shapers.GetOrAdd(face.Handle, _ => new SKShaper(face));
        SKShaper.Result result;
        lock (shaper)
        {
            result = shaper.Shape(text, 0, 0, font);
        }

        var n = result.Codepoints.Length;
        var glyphs = new ushort[n];
        var xs = new float[n];
        var clusters = new int[n];
        for (var i = 0; i < n; i++)
        {
            glyphs[i] = (ushort)result.Codepoints[i];
            xs[i] = result.Points[i].X + trackingPx * i;
            clusters[i] = (int)result.Clusters[i];
        }
        var width = result.Width + trackingPx * Math.Max(0, n - 1);
        return new ShapedRun(face, size, glyphs, xs, clusters, Math.Max(0, width), IsRightToLeft(text));
    }
}

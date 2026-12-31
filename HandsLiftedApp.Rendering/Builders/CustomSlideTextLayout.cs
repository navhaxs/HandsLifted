using System;
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

/// <summary>Shared text layout for custom slide text elements (used by both the renderer and the editor).</summary>
public static class CustomSlideTextLayout
{
    /// <summary>
    /// Creates a font for the element. Each call creates a fresh <see cref="SKTypeface"/>; the caller must
    /// dispose both the returned font and its <c>Typeface</c>.
    /// </summary>
    public static SKFont CreateFont(TextElementSnapshot el)
    {
        var typeface = RenderServices.Fonts.Get(el.FontFamily, el.FontWeight, el.Italic);
        return NewFont(typeface, FitFontSize(el, typeface));
    }

    // Fitting measures with the same settings as drawing, so a line that fits does not then wrap.
    private static SKFont NewFont(SKTypeface typeface, float size) => new(typeface, size)
    {
        Edging = SKFontEdging.SubpixelAntialias,
        Subpixel = true,
    };

    /// <summary>The size the element's text is drawn at: its own, or shrunk (never below the autofit minimum) until the
    /// typed lines fit the box without wrapping, as song slides do.</summary>
    public static float FitFontSize(TextElementSnapshot el, SKTypeface typeface)
    {
        if (el.AutofitMinRatio <= 0 || el.FontSize <= 0 || string.IsNullOrEmpty(el.Text)) return el.FontSize;

        float floor = el.FontSize * Math.Min(1f, el.AutofitMinRatio);
        var lines = el.Text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        for (float size = el.FontSize; size > floor; size -= 4f)
        {
            if (lines.Length * LineHeightAt(el, size) > el.Height) continue;
            using var font = NewFont(typeface, size);
            if (Array.TrueForAll(lines, l => font.MeasureText(l) <= el.Width)) return size;
        }
        return floor;
    }

    // The element's line height, scaled with the text when autofit has shrunk it.
    private static float LineHeightAt(TextElementSnapshot el, float size) =>
        el.LineHeight > 0 && el.FontSize > 0 ? el.LineHeight * size / el.FontSize : size * 1.2f;

    public static IReadOnlyList<LayoutLine> Layout(TextElementSnapshot el, SKFont font)
    {
        var result = new List<LayoutLine>();
        if (string.IsNullOrEmpty(el.Text)) return result;

        font.GetFontMetrics(out var metrics);
        float ascent = -metrics.Ascent; // ascent is negative in Skia

        var wrapped = WrapText(el.Text, font, el.Width);
        float lineHeight = LineHeightAt(el, font.Size);
        float totalTextHeight = wrapped.Count * lineHeight;

        float startY = el.VerticalAlign switch
        {
            VerticalAlign.Bottom => el.Y + el.Height - totalTextHeight,
            VerticalAlign.Center => el.Y + (el.Height - totalTextHeight) / 2f,
            _ => el.Y, // Top or Stretch
        };

        for (int i = 0; i < wrapped.Count; i++)
        {
            string line = wrapped[i];
            float width = font.MeasureText(line);
            float x = el.TextAlign switch
            {
                TextAlign.Right => el.X + el.Width - width,
                TextAlign.Center => el.X + (el.Width - width) / 2f,
                _ => el.X, // Left or Justify
            };
            result.Add(new LayoutLine(line, x, startY + i * lineHeight + ascent, width));
        }
        return result;
    }

    // Word-wraps to maxWidth; explicit newlines first, then words. A word wider than the box sits on its own line.
    private static List<string> WrapText(string text, SKFont font, int maxWidth)
    {
        var result = new List<string>();
        var paragraphs = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        foreach (var para in paragraphs)
        {
            if (string.IsNullOrEmpty(para))
            {
                result.Add("");
                continue;
            }

            string current = "";
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string test = current.Length == 0 ? word : current + " " + word;
                if (font.MeasureText(test) <= maxWidth)
                {
                    current = test;
                }
                else
                {
                    if (current.Length > 0) result.Add(current);
                    current = word;
                }
            }
            if (current.Length > 0) result.Add(current);
        }
        return result;
    }
}

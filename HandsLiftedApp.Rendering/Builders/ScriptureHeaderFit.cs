using System;
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

/// <summary>
/// Shrinks a scripture header until it fits its box, down to half size. Shared by the paginator (which wraps the header)
/// and the spec builder (which draws it) so that they agree.
/// </summary>
public static class ScriptureHeaderFit
{
    private const float Step = 2f;
    private const float MinRatio = 0.5f;

    /// <summary>
    /// The largest size at which the wrapped header fits the box (both scaled by the page's shrink), and its lines.
    /// At the floor the lines are returned whether or not they fit.
    /// </summary>
    public static (float Size, IReadOnlyList<string> Lines) Fit(string text, PlaceholderItem box, float scale)
    {
        float start = box.FontSize * scale;
        float floor = start * MinRatio;
        float maxHeight = box.Rect.Height * scale + 0.5f;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        using var typeface = LayoutRender.CreateTypeface(box);
        for (float size = start; ; size = Math.Max(floor, size - Step))
        {
            using var font = new SKFont(typeface, size);
            using var paint = new SKPaint(font);
            var (lines, widest) = Wrap(words, paint, box.Rect.Width);
            if (size <= floor || (lines.Count * size * box.LineHeightEm <= maxHeight && widest <= box.Rect.Width))
                return (size, lines);
        }
    }

    // Words and spaces are measured separately, as they are drawn (one run each).
    private static (List<string> Lines, float Widest) Wrap(string[] words, SKPaint paint, float maxWidth)
    {
        var lines = new List<string>();
        var line = "";
        float width = 0f, widest = 0f;
        float space = paint.MeasureText(" ");

        foreach (var word in words)
        {
            float wordWidth = paint.MeasureText(word);
            if (line.Length > 0 && width + (space + wordWidth) > maxWidth)
            {
                lines.Add(line);
                line = "";
            }

            width = line.Length == 0 ? wordWidth : width + (space + wordWidth);
            line = line.Length == 0 ? word : line + " " + word;
            widest = Math.Max(widest, width);
        }

        if (line.Length > 0) lines.Add(line);
        return (lines, widest);
    }
}

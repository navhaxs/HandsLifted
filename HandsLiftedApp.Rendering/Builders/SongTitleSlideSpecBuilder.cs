// HandsLiftedApp.Core/Render/Skia/Builders/SongTitleSlideSpecBuilder.cs
using System;
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

public static class SongTitleSlideSpecBuilder
{
    private const float TitleCopyrightGap = 20f;

    /// <summary>Builds the spec from plain values, without a runtime slide instance.</summary>
    public static SlideRenderSpec Build(
        string? title, string? copyright, ThemeSnapshot? theme, bool hasMotionBackground, SKBitmap? videoFrame = null)
    {
        if (theme == null)
            return new SlideRenderSpec(ThemeBackgroundSpecBuilder.Build(theme, hasMotionBackground, videoFrame),
                Array.Empty<RenderElement>());

        var layout = ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle);
        var titleBox = LayoutRender.BoxOrDefault(layout, theme, ThemeLayoutKind.SongTitle, PlaceholderRole.Title);
        var copyrightBox = LayoutRender.BoxOrDefault(layout, theme, ThemeLayoutKind.SongTitle, PlaceholderRole.Copyright);

        var copyrightElements = new List<RenderElement>();
        float? copyrightTop = null;
        if (!string.IsNullOrWhiteSpace(copyright))
            copyrightTop = BuildCopyrightElements(copyright, copyrightBox, copyrightElements);

        var elements = LayoutRender.Compose(layout,
            p => ReferenceEquals(p, titleBox) && !string.IsNullOrWhiteSpace(title)
                    ? BuildTitleElements(title, p, copyrightBox, copyrightTop)
                : ReferenceEquals(p, copyrightBox) ? copyrightElements
                : Array.Empty<RenderElement>(),
            titleBox, copyrightBox);

        return new SlideRenderSpec(ThemeBackgroundSpecBuilder.Build(layout, hasMotionBackground, videoFrame), elements);
    }

    private static List<RenderElement> BuildTitleElements(
        string title, PlaceholderItem box, PlaceholderItem copyrightBox, float? copyrightTop)
    {
        var (size, lines) = LayoutRender.FitWrapped(box, paint => WrapLines(title, paint, box.Rect.Width));

        using var typeface = LayoutRender.CreateTypeface(box);
        using var measureFont = new SKFont(typeface, size);
        using var measurePaint = new SKPaint(measureFont);

        float titleLineHeight = size * box.LineHeightEm;
        float blockHeight = lines.Count * titleLineHeight;

        float top = LayoutRender.Top(box, blockHeight);
        // A bottom-aligned title never dips into a copyright block below it.
        if (box.Style.VerticalAlign == VerticalAlign.Bottom && copyrightTop is { } limit
            && copyrightBox.Rect.MidY > box.Rect.MidY)
            top = Math.Min(box.Rect.Bottom, limit - TitleCopyrightGap) - blockHeight;

        var result = new List<RenderElement>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            float textWidth = measurePaint.MeasureText(lines[i]);
            float x = LayoutRender.X(box, textWidth);
            float y = top + i * titleLineHeight;
            var bounds = new SKRect(x, y, x + textWidth, y + titleLineHeight);
            // Fresh typeface per element (the measurement typeface is disposed above).
            result.Add(new TextLineElement(lines[i], bounds, LayoutRender.CreateTypeface(box), size,
                box.Style.Foreground, box.Style.Shadow, box.Style.Underline));
        }
        return result;
    }

    /// <summary>Word-wraps text (honouring explicit newlines) to lines no wider than maxWidth.</summary>
    private static List<string> WrapLines(string text, SKPaint paint, float maxWidth)
    {
        var result = new List<string>();
        foreach (var raw in text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None))
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string current = string.Empty;
            foreach (var word in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current.Length == 0) { current = word; continue; }
                string candidate = current + " " + word;
                if (paint.MeasureText(candidate) > maxWidth)
                {
                    result.Add(current);
                    current = word;
                }
                else current = candidate;
            }
            if (current.Length > 0) result.Add(current);
        }
        if (result.Count == 0) result.Add(text);
        return result;
    }

    private static List<string> WrapCopyrightLines(string copyright, SKPaint measurePaint, float maxWidth)
    {
        var rawLines = copyright.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        // Word-wrap each input line into display lines that fit within maxWidth.
        var displayLines = new List<string>();
        foreach (var raw in rawLines)
        {
            if (string.IsNullOrEmpty(raw))
            {
                displayLines.Add(string.Empty);
                continue;
            }

            if (measurePaint.MeasureText(raw) <= maxWidth)
            {
                displayLines.Add(raw);
                continue;
            }

            var words = raw.Split(' ');
            var current = new System.Text.StringBuilder();
            foreach (var word in words)
            {
                if (current.Length == 0)
                {
                    current.Append(word);
                }
                else
                {
                    string candidate = current + " " + word;
                    if (measurePaint.MeasureText(candidate) > maxWidth)
                    {
                        displayLines.Add(current.ToString());
                        current.Clear();
                        current.Append(word);
                    }
                    else
                    {
                        current.Clear();
                        current.Append(candidate);
                    }
                }
            }
            if (current.Length > 0)
                displayLines.Add(current.ToString());
        }

        return displayLines;
    }

    /// <summary>Adds the copyright lines to <paramref name="result"/> and returns where the block starts.</summary>
    private static float BuildCopyrightElements(string copyright, PlaceholderItem box, List<RenderElement> result)
    {
        var (size, displayLines) =
            LayoutRender.FitWrapped(box, paint => WrapCopyrightLines(copyright, paint, box.Rect.Width));
        float lineHeight = size * box.LineHeightEm;

        using var typeface = LayoutRender.CreateTypeface(box);
        using var measureFont = new SKFont(typeface, size);
        using var measurePaint = new SKPaint(measureFont);

        // Empty lines still consume vertical space.
        float blockTop = LayoutRender.Top(box, displayLines.Count * lineHeight);

        for (int i = 0; i < displayLines.Count; i++)
        {
            string line = displayLines[i];
            if (string.IsNullOrEmpty(line)) continue; // empty line = spacing gap only

            float lineTop = blockTop + i * lineHeight;
            float textWidth = measurePaint.MeasureText(line);
            float x = LayoutRender.X(box, textWidth);
            var bounds = new SKRect(x, lineTop, x + textWidth, lineTop + lineHeight);
            result.Add(new TextLineElement(line, bounds, LayoutRender.CreateTypeface(box), size,
                box.Style.Foreground, box.Style.Shadow, box.Style.Underline));
        }

        return blockTop;
    }
}

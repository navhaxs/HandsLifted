// HandsLiftedApp.Core/Render/Skia/Builders/SongSlideSpecBuilder.cs
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

public static class SongSlideSpecBuilder
{
    // The canvas minus the margins of a converted theme's body box.
    private const int CanvasWidth = 1920;
    private const int CanvasHeight = 1080;
    private const float HorizontalMargin = 50f;
    private const float VerticalMargin = 80f;

    /// <summary>Widest/tallest text block autofit allows (canvas minus margins).</summary>
    public const float MaxTextWidth = CanvasWidth - 2 * HorizontalMargin;
    public const float MaxTextHeight = CanvasHeight - 2 * VerticalMargin;

    /// <summary>
    /// Builds the spec from plain values, without a runtime slide instance. (A runtime song slide subscribes itself to
    /// its theme for as long as the theme lives, so callers that only need a spec, like theme thumbnails, must not
    /// construct one.)
    /// </summary>
    public static SlideRenderSpec Build(string? text, ThemeSnapshot? theme, bool hasMotionBackground)
    {
        if (theme == null)
            return new SlideRenderSpec(ThemeBackgroundSpecBuilder.Build(theme, hasMotionBackground),
                Array.Empty<RenderElement>());

        var layout = ThemeLayouts.Resolve(theme, ThemeLayoutKind.Stanza);
        var body = LayoutRender.BoxOrDefault(layout, theme, ThemeLayoutKind.Stanza, PlaceholderRole.Body);

        // A blank stanza still shows the layout's pictures.
        var elements = LayoutRender.Compose(layout,
            p => ReferenceEquals(p, body) && !string.IsNullOrWhiteSpace(text)
                ? BuildTextElements(text, p)
                : Array.Empty<RenderElement>(),
            body);
        return new SlideRenderSpec(ThemeBackgroundSpecBuilder.Build(layout, hasMotionBackground), elements);
    }

    private static IReadOnlyList<RenderElement> BuildTextElements(string text, PlaceholderItem box)
    {
        var rawLines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        using var typeface = LayoutRender.CreateTypeface(box);
        float maxWidth = box.Rect.Width;

        float effectiveFontSize = box.FontSize;
        float effectiveLineHeight = box.Style.LineHeight;
        if (box.Style.AutofitMinRatio > 0)
        {
            (effectiveFontSize, effectiveLineHeight) =
                ComputeAutofitSize(rawLines, box, typeface, maxWidth, box.Rect.Height);
        }

        using var measureFont = new SKFont(typeface, effectiveFontSize);
        using var measurePaint = new SKPaint(measureFont);

        // Word-wrap each input line into display lines that fit within maxWidth.
        var displayLines = new List<string>(rawLines.Length);
        foreach (var raw in rawLines)
        {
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

        float lineHeight = effectiveLineHeight;
        float totalHeight = displayLines.Count * lineHeight;
        float startY = LayoutRender.Top(box, totalHeight);
        var color = box.Style.Foreground;

        var result = new List<RenderElement>(displayLines.Count);
        for (int i = 0; i < displayLines.Count; i++)
        {
            string line = displayLines[i];
            float textWidth = measurePaint.MeasureText(line);
            float x = LayoutRender.X(box, textWidth);
            float y = startY + i * lineHeight;
            var bounds = new SKRect(x, y, x + textWidth, y + lineHeight);

            // Create a fresh SKTypeface per element (the measurement typeface is disposed above)
            var elemTypeface = LayoutRender.CreateTypeface(box);
            result.Add(new TextLineElement(line, bounds, elemTypeface, effectiveFontSize, color, box.Style.Shadow,
                box.Style.Underline));
        }
        return result;
    }

    private static (float FontSize, float LineHeight) ComputeAutofitSize(
        string[] rawLines, PlaceholderItem box, SKTypeface typeface, float maxWidth, float maxHeight)
    {
        float floor = box.FontSize * box.Style.AutofitMinRatio;
        const float step = 4f;

        for (float candidate = box.FontSize; candidate > floor; candidate -= step)
        {
            if (FitsAt(candidate))
                return (candidate, candidate * box.LineHeightEm);
        }

        return (floor, floor * box.LineHeightEm);

        bool FitsAt(float size)
        {
            float candidateLineHeight = size * box.LineHeightEm;
            if (rawLines.Length * candidateLineHeight > maxHeight)
                return false;

            using var font = new SKFont(typeface, size);
            using var paint = new SKPaint(font);
            foreach (var line in rawLines)
            {
                if (paint.MeasureText(line) > maxWidth)
                    return false;
            }
            return true;
        }
    }
}

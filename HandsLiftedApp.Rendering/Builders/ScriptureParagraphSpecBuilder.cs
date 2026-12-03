using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

public static class ScriptureParagraphSpecBuilder
{
    private const int CanvasWidth = ScriptureLayoutConstants.CanvasWidth;
    private const int CanvasHeight = ScriptureLayoutConstants.CanvasHeight;
    private const float HorizontalMargin = ScriptureLayoutConstants.HorizontalMargin;

    /// <summary>
    /// Builds the spec from plain values, without a runtime slide instance (which would queue a render and subscribe to
    /// the app-wide theme observables; callers like theme thumbnails must not construct one). Scripture slides have no
    /// motion background.
    /// </summary>
    public static SlideRenderSpec Build(ThemeSnapshot? theme, IReadOnlyList<ScriptureParagraphLine> lines, float? effectiveFontSize)
    {
        var bg = ThemeBackgroundSpecBuilder.Build(theme, hasMotionBackground: false);

        if (theme == null || lines.Count == 0)
            return new SlideRenderSpec(bg, Array.Empty<RenderElement>());

        float bodyFontSize = effectiveFontSize ?? theme.FontSize;
        var elements = BuildTextElements(lines, theme, bodyFontSize);
        return new SlideRenderSpec(bg, elements);
    }

    private static IReadOnlyList<RenderElement> BuildTextElements(
        IReadOnlyList<ScriptureParagraphLine> lines, ThemeSnapshot theme, float bodyFontSize)
    {
        using var typeface = theme.CreateTypeface();
        float headerFontSize = bodyFontSize * ScriptureLayoutConstants.HeaderFontSizeRatio;
        float superscriptFontSize = bodyFontSize * ScriptureLayoutConstants.SuperscriptFontSizeRatio;
        float superscriptBaselineOffset = -(bodyFontSize * ScriptureLayoutConstants.SuperscriptBaselineOffsetRatio);
        float lineHeight = bodyFontSize * theme.LineHeightEm;
        float headerLineHeight = headerFontSize * theme.LineHeightEm;
        var color = theme.TextColor;
        var shadow = theme.Shadow;

        using var bodyFont = new SKFont(typeface, bodyFontSize);
        using var bodyPaint = new SKPaint(bodyFont);
        using var superscriptFont = new SKFont(typeface, superscriptFontSize);
        using var superscriptPaint = new SKPaint(superscriptFont);
        using var headerTypeface = theme.CreateBoldTypeface();
        using var headerFont = new SKFont(headerTypeface, headerFontSize);
        using var headerPaint = new SKPaint(headerFont);

        // Top-align every slide at the same margin the paginator uses. The paginator fills each
        // page up to CanvasHeight - 2*VerticalMargin at the theme's font size, so a full page
        // ends exactly at the bottom margin whatever the size, and a short last page sits at the
        // same top position as the others instead of floating in the middle.
        float startY = ScriptureLayoutConstants.VerticalMargin;

        var result = new List<RenderElement>(lines.Count);
        float y = startY;

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            float thisLineHeight = line.IsHeader ? headerLineHeight : lineHeight;
            float lineFontSize = line.IsHeader ? headerFontSize : bodyFontSize;
            var linePaint = line.IsHeader ? headerPaint : bodyPaint;

            float lineWidth = 0f;
            var runs = new List<TextRun>(line.Runs.Count);
            foreach (var run in line.Runs)
            {
                bool isSuperscript = !line.IsHeader && run.IsSuperscript;
                var runPaint = isSuperscript ? superscriptPaint : linePaint;
                float runFontSize = isSuperscript ? superscriptFontSize : lineFontSize;
                float runOffset = isSuperscript ? superscriptBaselineOffset : 0f;

                lineWidth += runPaint.MeasureText(run.Text);
                runs.Add(new TextRun(run.Text, runFontSize, runOffset));
            }

            float x = theme.TextAlign switch
            {
                TextAlign.Right => CanvasWidth - lineWidth - HorizontalMargin,
                TextAlign.Left => HorizontalMargin,
                _ => (CanvasWidth - lineWidth) / 2f, // Center / Justify
            };

            var bounds = new SKRect(x, y, x + lineWidth, y + thisLineHeight);

            // Create a fresh SKTypeface per element (the measurement typeface is disposed above).
            // Header lines render bold per the design spec; body lines use the theme's plain weight.
            var elemTypeface = line.IsHeader ? theme.CreateBoldTypeface() : theme.CreateTypeface();
            result.Add(new MultiRunTextLineElement(runs, bounds, elemTypeface, color, shadow));

            y += thisLineHeight;
            bool isLastHeaderLineBeforeBody = line.IsHeader && (i + 1 >= lines.Count || !lines[i + 1].IsHeader);
            if (isLastHeaderLineBeforeBody)
                y += ScriptureLayoutConstants.HeaderSpacingBelow;
        }

        return result;
    }
}

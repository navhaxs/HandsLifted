using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

public static class ScriptureParagraphSpecBuilder
{
    /// <summary>
    /// Builds the spec from plain values, without a runtime slide instance (which would queue a render and subscribe to
    /// the app-wide theme observables; callers like theme thumbnails must not construct one). Scripture slides have no
    /// motion background.
    /// </summary>
    public static SlideRenderSpec Build(ThemeSnapshot? theme, IReadOnlyList<ScriptureParagraphLine> lines, float? effectiveFontSize)
    {
        if (theme == null)
            return new SlideRenderSpec(ThemeBackgroundSpecBuilder.Build(theme, hasMotionBackground: false),
                Array.Empty<RenderElement>());

        var headerLines = lines.Where(l => l.IsHeader).ToList();
        var bodyLines = lines.Where(l => !l.IsHeader).ToList();
        var page = ScripturePageLayout.For(theme, headerLines.Count > 0, effectiveFontSize ?? theme.FontSize);
        var background = ThemeBackgroundSpecBuilder.Build(page.Layout, hasMotionBackground: false);

        if (lines.Count == 0)
            return new SlideRenderSpec(background, Array.Empty<RenderElement>());

        IEnumerable<RenderElement> Text(PlaceholderItem box)
        {
            if (ReferenceEquals(box, page.Body))
                return BuildLines(bodyLines, box, page.Size(box));

            if (ReferenceEquals(box, page.Header))
            {
                var header = string.Join(" ", headerLines.Select(l => string.Concat(l.Runs.Select(r => r.Text))));
                return BuildLines(headerLines, box, ScriptureHeaderFit.Fit(header, box, page.Scale).Size);
            }

            return Enumerable.Empty<RenderElement>();
        }

        var fallbacks = page.Header == null ? new[] { page.Body } : new[] { page.Header, page.Body };
        return new SlideRenderSpec(background, LayoutRender.Compose(page.Layout, Text, fallbacks));
    }

    private static IEnumerable<RenderElement> BuildLines(
        IReadOnlyList<ScriptureParagraphLine> lines, PlaceholderItem box, float fontSize)
    {
        float superscriptFontSize = fontSize * ScriptureLayoutConstants.SuperscriptFontSizeRatio;
        float superscriptBaselineOffset = -(fontSize * ScriptureLayoutConstants.SuperscriptBaselineOffsetRatio);
        float lineHeight = fontSize * box.LineHeightEm;

        using var typeface = LayoutRender.CreateTypeface(box);
        using var font = new SKFont(typeface, fontSize);
        using var paint = new SKPaint(font);
        using var superscriptFont = new SKFont(typeface, superscriptFontSize);
        using var superscriptPaint = new SKPaint(superscriptFont);

        var result = new List<RenderElement>(lines.Count);
        float y = LayoutRender.Top(box, lines.Count * lineHeight);

        foreach (var line in lines)
        {
            float lineWidth = 0f;
            var runs = new List<TextRun>(line.Runs.Count);
            foreach (var run in line.Runs)
            {
                bool isSuperscript = !line.IsHeader && run.IsSuperscript;
                lineWidth += (isSuperscript ? superscriptPaint : paint).MeasureText(run.Text);
                runs.Add(new TextRun(run.Text, isSuperscript ? superscriptFontSize : fontSize,
                    isSuperscript ? superscriptBaselineOffset : 0f));
            }

            float x = LayoutRender.X(box, lineWidth);
            var bounds = new SKRect(x, y, x + lineWidth, y + lineHeight);

            // A fresh SKTypeface per element (the measurement typeface is disposed above).
            result.Add(new MultiRunTextLineElement(runs, bounds, LayoutRender.CreateTypeface(box),
                box.Style.Foreground, box.Style.Shadow, box.Style.Underline));

            y += lineHeight;
        }

        return result;
    }
}

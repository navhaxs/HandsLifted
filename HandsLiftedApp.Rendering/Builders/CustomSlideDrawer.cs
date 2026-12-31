using System;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

/// <summary>Draws a custom slide (background, then elements in true z-order) onto a canvas in slide pixels.</summary>
public static class CustomSlideDrawer
{
    public const int CanvasWidth = 1920;
    public const int CanvasHeight = 1080;

    /// <summary>
    /// Draws onto <paramref name="canvas"/> without clearing it. <c>Elements[0]</c> is frontmost, so elements are
    /// drawn last to first. <paramref name="hideTextOfIndex"/> is the index of a text element whose glyphs are skipped
    /// (its fill is still drawn).
    /// </summary>
    public static void Draw(SKCanvas canvas, CustomSlideSnapshot slide, int? hideTextOfIndex = null)
    {
        DrawBackground(canvas, slide);

        for (int i = slide.Elements.Count - 1; i >= 0; i--)
        {
            switch (slide.Elements[i])
            {
                case ImageElementSnapshot img:
                    DrawImage(canvas, img);
                    break;
                case TextElementSnapshot txt:
                    DrawText(canvas, txt, hidden: hideTextOfIndex == i);
                    break;
            }
        }
    }

    private static void DrawBackground(SKCanvas canvas, CustomSlideSnapshot slide)
    {
        if (!string.IsNullOrWhiteSpace(slide.BackgroundGraphicPath))
        {
            var bmp = SlideImageCache.Get(slide.BackgroundGraphicPath);
            if (bmp != null)
            {
                canvas.DrawBitmap(bmp, new SKRect(0, 0, CanvasWidth, CanvasHeight));
                return;
            }
        }

        using var bgPaint = new SKPaint { Color = slide.Background };
        canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, bgPaint);
    }

    private static void DrawImage(SKCanvas canvas, ImageElementSnapshot el)
    {
        if (string.IsNullOrWhiteSpace(el.FilePath)) return;
        var bmp = SlideImageCache.Get(el.FilePath);
        if (bmp == null) return;

        var dest = new SKRect(el.X, el.Y, el.X + el.Width, el.Y + el.Height);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
        canvas.DrawBitmap(bmp, dest, paint);
    }

    private static void DrawText(SKCanvas canvas, TextElementSnapshot el, bool hidden)
    {
        var bgColor = el.Background;
        if (bgColor.Alpha > 0)
        {
            using var bgPaint = new SKPaint { Color = bgColor };
            canvas.DrawRect(el.X, el.Y, el.Width, el.Height, bgPaint);
        }

        if (hidden || string.IsNullOrWhiteSpace(el.Text)) return;

        // Fresh typeface per element; disposed with the font (see CLAUDE.md SkiaSharp notes).
        using var font = CustomSlideTextLayout.CreateFont(el);
        try
        {
            var lines = CustomSlideTextLayout.Layout(el, font);
            using var paint = new SKPaint { IsAntialias = true, Color = el.Foreground };
            ShadowPaint.Apply(paint, el.Shadow, 1f);

            font.GetFontMetrics(out var metrics);
            float underlineThickness = metrics.UnderlineThickness is { } t && t > 0 ? t : el.FontSize * 0.08f;
            float underlineOffset = metrics.UnderlinePosition is { } p ? p : el.FontSize * 0.1f;

            canvas.Save();
            var clip = new SKRect(el.X, el.Y, el.X + el.Width, el.Y + el.Height);
            if (el.Shadow is { } s)
            {
                // Widened so the shadow is not cut at the box edge.
                float reach = s.BlurRadius * 1.5f;
                clip = new SKRect(clip.Left + Math.Min(0, s.OffsetX - reach), clip.Top + Math.Min(0, s.OffsetY - reach),
                    clip.Right + Math.Max(0, s.OffsetX + reach), clip.Bottom + Math.Max(0, s.OffsetY + reach));
            }
            canvas.ClipRect(clip);
            foreach (var line in lines)
            {
                canvas.DrawText(line.Text, line.X, line.Baseline, font, paint);
                if (el.Underline && line.Width > 0)
                {
                    float top = line.Baseline + underlineOffset;
                    canvas.DrawRect(line.X, top, line.Width, underlineThickness, paint);
                }
            }
            canvas.Restore();
        }
        finally
        {
            font.Typeface?.Dispose();
        }
    }
}

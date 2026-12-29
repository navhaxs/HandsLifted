using System;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>Draws the lower third: a background strip with text on it, over transparency.</summary>
public static class LowerThirdRenderer
{
    private static readonly SKColor TextColour = new(0x1f, 0x17, 0x17);

    /// <summary>Draws premultiplied, onto a canvas sized 1920x1080.</summary>
    /// <param name="backgroundPath">A 1920x1080 image whose top edge becomes the top of the strip.</param>
    public static void Draw(SKCanvas canvas, LowerThirdFrame frame, string? backgroundPath)
    {
        canvas.Clear(SKColors.Transparent);
        var background = string.IsNullOrEmpty(backgroundPath) ? null : SlideImageCache.Get(backgroundPath);
        DrawLayer(canvas, frame.Under, background, 1f);
        DrawLayer(canvas, frame.Over, background, frame.OverOpacity);
    }

    /// <summary>
    /// Draws into <paramref name="pixels"/> (tightly packed, 4 bytes per pixel) with straight alpha, as NDI expects,
    /// and the frame's <see cref="LowerThirdFrame.OutputAlpha"/> applied.
    /// </summary>
    public static void RenderStraightAlpha(
        LowerThirdFrame frame, IntPtr pixels, int width, int height, SKColorType colorType, string? backgroundPath)
    {
        var info = new SKImageInfo(width, height, colorType, SKAlphaType.Premul);
        using (var surface = SKSurface.Create(info, pixels, info.RowBytes)
                             ?? throw new InvalidOperationException($"SKSurface.Create failed for {width}x{height}."))
        {
            surface.Canvas.Scale(width / (float)LowerThirdLayout.FrameWidth, height / (float)LowerThirdLayout.FrameHeight);
            Draw(surface.Canvas, frame, backgroundPath);
            surface.Canvas.Flush();
        }

        unsafe
        {
            StraightAlpha.Convert(new Span<byte>((void*)pixels, info.BytesSize), frame.OutputAlpha);
        }
    }

    private static void DrawLayer(SKCanvas canvas, LowerThirdLayout? layout, SKBitmap? background, float opacity)
    {
        if (layout == null || opacity <= 0f) return;

        // A translucent layer fades as a group, not the strip and the text separately.
        using var group = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * Math.Min(1f, opacity))) };
        var restore = opacity < 1f ? canvas.SaveLayer(group) : canvas.Save();

        if (background != null)
            canvas.DrawBitmap(background, 0, LowerThirdLayout.StripTop);

        canvas.Translate(layout.Origin.X, layout.Origin.Y);
        canvas.Scale(layout.Scale);
        using var paint = new SKPaint { Color = TextColour, IsAntialias = true };
        foreach (var run in layout.Runs)
        {
            using var font = new SKFont(run.Typeface, run.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            canvas.DrawText(run.Text, run.X, run.Baseline, font, paint);
        }

        canvas.RestoreToCount(restore);
    }
}

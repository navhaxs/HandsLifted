// HandsLiftedApp.Core/Render/Skia/SlideRenderer.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HandsLiftedApp.Rendering.Builders;
using Serilog;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

public static class SlideRenderer
{
    // ── Image bitmap cache ─────────────────────────────────────────────────────
    // Avoids re-decoding the same image from disk on every frame during transitions.
    // Keyed by file path and fit mode (the two are pre-scaled differently), 24 entries so a media group can be
    // scrubbed back and forth without thrashing. Draws run on several threads, so bitmaps are only used under a lease.

    private static readonly BitmapLeaseCache<(string Path, bool Fit)> BitmapCache = new(24);

    /// <param name="fit">How the image will be drawn: see <see cref="ImageBackground"/>.</param>
    /// <param name="maxWidth">With <paramref name="maxHeight"/>, the slide size to pre-scale to (see <see cref="DecodeScaled"/>).</param>
    private static BitmapLease? LoadCachedBitmap(string filePath, bool fit, int maxWidth, int maxHeight)
    {
        var key = (filePath, fit);

        // The pinned image is the logo, which is pre-scaled to fit. It is never disposed, so needs no release.
        if (fit && PinnedImage.TryGetLive(filePath) is { } pinned)
            return new BitmapLease(pinned);

        if (BitmapCache.TryAcquire(key) is { } cached)
            return cached;

        var decoded = DecodeScaled(filePath, maxWidth, maxHeight, fit);
        return decoded == null ? null : BitmapCache.Add(key, decoded);
    }

    // Decode outside any lock — expensive operation
    // With a max size: fit = the largest size inside it that keeps the aspect ratio, otherwise exactly that size.
    internal static SKBitmap? DecodeScaled(string filePath, int maxWidth, int maxHeight, bool fit = false)
    {
        SKBitmap? decoded = null;
        try
        {
            Stream? imgStream = RenderServices.Assets.Open(filePath);

            if (imgStream == null)
            {
                Log.Warning("[SlideRenderer] Image not found: {FilePath}", filePath);
                return null;
            }

            using (imgStream)
                decoded = SKBitmap.Decode(imgStream);

            if (decoded == null)
            {
                Log.Warning("[SlideRenderer] SKBitmap.Decode returned null for: {FilePath}", filePath);
                return null;
            }

            // Scale to the size it is drawn at, up or down — moves per-frame scaling cost to preload, as resampling
            // on every frame is slow on a CPU canvas.
            var (width, height) = fit && maxWidth > 0 && maxHeight > 0
                ? FitSize(decoded, maxWidth, maxHeight)
                : (maxWidth, maxHeight);
            if (width > 0 && height > 0 && (decoded.Width != width || decoded.Height != height))
            {
                Log.Verbose("[SlideRenderer] Pre-scaling {W}x{H} → {NewW}x{NewH}: {Path}",
                    decoded.Width, decoded.Height, width, height, filePath);
                var info = new SKImageInfo(width, height, decoded.ColorType, decoded.AlphaType);
                var scaled = decoded.Resize(info, SKFilterQuality.High);
                decoded.Dispose();
                decoded = scaled;
                if (decoded == null)
                {
                    Log.Warning("[SlideRenderer] SKBitmap.Resize returned null for: {FilePath}", filePath);
                    return null;
                }
            }

            // Never written to once decoded. A mutable bitmap is deep-copied by DrawBitmap on every frame.
            decoded.SetImmutable();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[SlideRenderer] Exception decoding image: {FilePath}", filePath);
            return null;
        }

        return decoded;
    }

    // ── Preload API ────────────────────────────────────────────────────────────

    /// <summary>
    /// Warms the bitmap cache for an image-backed spec, and the picture cache for a layout's pictures.
    /// Call from a background thread before starting a transition to avoid
    /// first-frame decode stutter on the render thread.
    /// Images are scaled to their size on a <paramref name="maxWidth"/>×<paramref name="maxHeight"/> slide at
    /// preload time so per-frame drawing is a cheap 1:1 blit instead of a full-res resample.
    /// </summary>
    public static void Preload(SlideRenderSpec? spec, int maxWidth = 1920, int maxHeight = 1080)
    {
        if (spec?.Background is ImageBackground img && !string.IsNullOrWhiteSpace(img.FilePath))
            LoadCachedBitmap(img.FilePath, img.Fit, maxWidth, maxHeight)?.Dispose();

        foreach (var art in spec?.Elements.OfType<ArtElement>() ?? Enumerable.Empty<ArtElement>())
            if (art.Element is ImageElementSnapshot picture && !string.IsNullOrWhiteSpace(picture.FilePath))
                SlideImageCache.Get(picture.FilePath);
    }

    // ── Draw entry point ───────────────────────────────────────────────────────

    // Entry point for SlideCanvas (called every frame during transitions)
    /// <remarks>
    /// Transition diffing uses (Text, Bounds.Top) as the identity key. A line is considered
    /// "unchanged" only when its text AND its vertical position are identical between slides.
    /// This correctly cross-fades lines that share text but move position (e.g. same line in a
    /// 3-line block vs a 4-line block, where vertical centering shifts all Y coordinates).
    /// Layout art is identified by its value instead: art on both slides stays as it is, new art fades in where it sits
    /// in the current slide, and art that is leaving fades out underneath the current elements.
    /// </remarks>
    public static void Draw(
        SKCanvas canvas,
        SlideRenderSpec? current,
        SlideRenderSpec? previous,
        float progress,
        int width,
        int height)
    {
        var prevBg = previous?.Background;
        var currBg = current?.Background;

        if (progress < 1f && currBg != null && currBg != prevBg)
        {
            if (currBg is TransparentBackground)
            {
                // Fading FROM opaque (image/solid) TO transparent (song/blank slide):
                // fade the previous background OUT so the motion video layer below shows through.
                if (prevBg != null)
                    DrawBackground(canvas, prevBg, 1f - progress, width, height);
            }
            else if (prevBg == null || prevBg is TransparentBackground)
            {
                // Fading FROM nothing/transparent (song/blank/no selection) TO opaque (image/solid):
                // fade the current background IN to cover the motion video layer.
                // prevBg == null covers the initial-selection case (no previous slide).
                DrawBackground(canvas, currBg, progress, width, height);
            }
            else if (IsTranslucent(currBg))
            {
                // Fading TO a translucent background (a motion theme below 100% opacity: the theme colour drawn
                // over the video layer). The previous background is opaque or translucent too, so keeping it at
                // full strength would stack the tints and then vanish in one frame at progress 1. Cross-fade
                // instead: previous out, current in.
                DrawBackground(canvas, prevBg, 1f - progress, width, height);
                DrawBackground(canvas, currBg, progress, width, height);
            }
            else
            {
                // Fade-over between two opaque backgrounds (image→image, solid→image, etc.):
                // keep previous at full opacity while current fades in on top.
                // Avoids the mid-transition darkening that occurs when both backgrounds
                // are drawn at partial opacity over the black canvas.
                DrawBackground(canvas, prevBg, 1f, width, height);
                DrawBackground(canvas, currBg, progress, width, height);
            }
        }
        else
        {
            // Transition to blank (current = null): fade previous background out.
            if (progress < 1f && currBg == null && prevBg != null)
                DrawBackground(canvas, prevBg, 1f - progress, width, height);
            else
                DrawBackground(canvas, currBg ?? prevBg, 1f, width, height);
        }

        var previousArt = ArtOf(previous);

        // Art that is leaving fades out below everything the current slide draws.
        if (previous != null && progress < 1f)
        {
            var currentArt = ArtOf(current);
            foreach (var art in previous.Elements.OfType<ArtElement>())
                if (!currentArt.Contains(art.Element))
                    DrawArt(canvas, art, 1f - progress);
        }

        // Elements in current: unchanged lines stay at 1.0, new/moved lines fade in.
        // Identity = (combined text, Bounds.Top): same text at a different Y means the
        // block shifted (e.g. 3-line → 4-line), so the line must cross-fade.
        if (current != null)
        {
            var previousKeys = previous?.Elements
                .Select(GetTextIdentityKey)
                .Where(k => k.HasValue)
                .Select(k => k!.Value)
                .ToHashSet()
                ?? new HashSet<(string, float)>();

            foreach (var element in current.Elements)
            {
                if (element is TextLineElement textEl)
                {
                    float alpha = previousKeys.Contains((textEl.Text, textEl.Bounds.Top)) ? 1f : progress;
                    DrawTextElement(canvas, textEl, alpha);
                }
                else if (element is MultiRunTextLineElement multiEl)
                {
                    var key = GetTextIdentityKey(multiEl)!.Value;
                    float alpha = previousKeys.Contains(key) ? 1f : progress;
                    DrawMultiRunTextElement(canvas, multiEl, alpha);
                }
                else if (element is ArtElement art)
                {
                    DrawArt(canvas, art, previousArt.Contains(art.Element) ? 1f : progress);
                }
            }
        }

        // Elements only in previous (by text+position): fade out
        if (previous != null && progress < 1f)
        {
            var currentKeys = current?.Elements
                .Select(GetTextIdentityKey)
                .Where(k => k.HasValue)
                .Select(k => k!.Value)
                .ToHashSet()
                ?? new HashSet<(string, float)>();

            foreach (var element in previous.Elements)
            {
                if (element is TextLineElement textEl && !currentKeys.Contains((textEl.Text, textEl.Bounds.Top)))
                    DrawTextElement(canvas, textEl, 1f - progress);
                else if (element is MultiRunTextLineElement multiEl && !currentKeys.Contains(GetTextIdentityKey(multiEl)!.Value))
                    DrawMultiRunTextElement(canvas, multiEl, 1f - progress);
            }
        }
    }

    // Convenience overload for static rendering (no transition)
    public static SKBitmap RenderToSKBitmap(
        SlideRenderSpec spec,
        int width = 1920,
        int height = 1080,
        SlideRenderSpec? previous = null,
        float progress = 1f)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        if (surface is null)
            throw new InvalidOperationException($"SKSurface.Create failed for {width}x{height}.");
        Draw(surface.Canvas, spec, previous, progress, width, height);
        using var image = surface.Snapshot();
        return SKBitmap.FromImage(image);
    }

    /// <summary>
    /// Renders a thumbnail directly at <paramref name="pixelWidth"/> (16:9) instead of rendering 1920x1080 and
    /// shrinking the bitmap: the slide is still laid out in 1920x1080 space but drawn through a canvas scale, so
    /// text is rasterised at its final size and only background images are resampled (once). Composited over opaque
    /// black, so the result is fully opaque.
    /// </summary>
    public static SKBitmap RenderThumbnail(SlideRenderSpec spec, int pixelWidth)
    {
        const int logicalWidth = 1920;
        const int logicalHeight = 1080;

        pixelWidth = Math.Max(1, pixelWidth);
        var pixelHeight = Math.Max(1, (int)Math.Round(pixelWidth * (double)logicalHeight / logicalWidth));

        var info = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        if (surface is null)
            throw new InvalidOperationException($"SKSurface.Create failed for {pixelWidth}x{pixelHeight}.");

        // A background image is reduced up front with an area-averaging filter. Letting the canvas shrink it during
        // the draw uses a cubic filter that skips most source pixels and aliases (shimmering text in photos/slides).
        SKBitmap? scaledBackground = null;
        var drawSpec = spec;
        switch (spec.Background)
        {
            case ImageBackground img when !string.IsNullOrWhiteSpace(img.FilePath):
            {
                using var lease = LoadCachedBitmap(img.FilePath, img.Fit, logicalWidth, logicalHeight);
                if (lease?.Bitmap is { } source)
                {
                    var (w, h) = img.Fit ? FitSize(source, pixelWidth, pixelHeight) : (pixelWidth, pixelHeight);
                    if (source.Width > w)
                    {
                        scaledBackground = BitmapScaling.Downscale(source, w, h);
                        if (scaledBackground != null)
                            drawSpec = spec with { Background = new SkiaBitmapBackground(scaledBackground, img.BackColor, img.Opacity, img.Fit) };
                    }
                }
                break;
            }
            case SkiaBitmapBackground bmp:
            {
                var (w, h) = bmp.Fit ? FitSize(bmp.Bitmap, pixelWidth, pixelHeight) : (pixelWidth, pixelHeight);
                if (bmp.Bitmap.Width > w)
                {
                    scaledBackground = BitmapScaling.Downscale(bmp.Bitmap, w, h);
                    if (scaledBackground != null)
                        drawSpec = spec with { Background = new SkiaBitmapBackground(scaledBackground, bmp.BackColor, bmp.Opacity, bmp.Fit) };
                }
                break;
            }
        }

        try
        {
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Black);
            canvas.Scale(pixelWidth / (float)logicalWidth, pixelHeight / (float)logicalHeight);
            Draw(canvas, drawSpec, null, 1f, logicalWidth, logicalHeight);

            using var image = surface.Snapshot();
            return SKBitmap.FromImage(image);
        }
        finally
        {
            scaledBackground?.Dispose();
        }
    }

    private static void DrawBackground(SKCanvas canvas, BackgroundSpec? bg, float alpha, int width, int height)
    {
        if (alpha <= 0f) return;

        switch (bg)
        {
            case SolidBackground solid:
            {
                var color = solid.Color.WithAlpha((byte)(solid.Color.Alpha * alpha));
                using var solidPaint = new SKPaint { Color = color };
                canvas.DrawRect(0, 0, width, height, solidPaint);
                break;
            }

            case ImageBackground img:
            {
                if (string.IsNullOrWhiteSpace(img.FilePath))
                {
                    Log.Warning("[SlideRenderer] ImageBackground has null/empty FilePath");
                    break;
                }

                // A missing/undecodable file (null bitmap) still draws the back colour.
                using var lease = LoadCachedBitmap(img.FilePath, img.Fit, width, height);
                DrawBitmapLayer(canvas, lease?.Bitmap, img.BackColor, img.Opacity, alpha, width, height, img.Fit);
                break;
            }

            case SkiaBitmapBackground bmpBg:
                DrawBitmapLayer(canvas, bmpBg.Bitmap, bmpBg.BackColor, bmpBg.Opacity, alpha, width, height, bmpBg.Fit);
                break;

            case TransparentBackground:
            default:
                // leave the canvas cleared to transparent
                break;
        }
    }

    // True when the background lets what is beneath it (the motion video layer) show through. Image/bitmap
    // backgrounds without a BackColor (image slides, logo) are treated as opaque, as they always have been.
    private static bool IsTranslucent(BackgroundSpec bg) => bg switch
    {
        SolidBackground s => s.Color.Alpha < 255,
        ImageBackground { BackColor: { Alpha: < 255 } } => true,
        SkiaBitmapBackground { BackColor: { Alpha: < 255 } } => true,
        _ => false,
    };

    // Back colour first (scaled by the transition alpha), then the bitmap on top at alpha * opacity.
    private static void DrawBitmapLayer(
        SKCanvas canvas, SKBitmap? bitmap, SKColor? backColor, float opacity, float alpha, int width, int height,
        bool fit = false)
    {
        // With a back colour the background is ONE composite (colour, then image at opacity). While it is being
        // faded by a transition (alpha < 1) it must fade as a group: fading the colour and the image as two
        // separate layers lets the colour layer darken or tint whatever is underneath mid-fade.
        bool grouped = alpha < 1f && backColor != null;
        if (grouped)
        {
            using var groupPaint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
            canvas.SaveLayer(groupPaint);
            alpha = 1f;
        }

        if (backColor is { } back)
        {
            using var backPaint = new SKPaint { Color = back.WithAlpha((byte)(back.Alpha * alpha)) };
            canvas.DrawRect(0, 0, width, height, backPaint);
        }

        if (bitmap != null)
        {
            float bitmapAlpha = alpha * Math.Clamp(opacity, 0f, 1f);
            var dest = fit ? FitRect(bitmap, width, height) : new SKRect(0, 0, width, height);
            var drawn = ShrinkForDeviceScale(canvas, bitmap, dest.Width, dest.Height);
            using var paint = new SKPaint
            {
                // At 1:1 there is nothing to resample, and the cubic costs tens of milliseconds per 1080p frame
                // on a CPU canvas (and softens the image slightly).
                FilterQuality = IsPixelForPixel(canvas, drawn, dest.Width, dest.Height) ? SKFilterQuality.None : SKFilterQuality.High
            };
            if (bitmapAlpha < 1f)
                paint.Color = SKColors.White.WithAlpha((byte)(255 * bitmapAlpha));
            canvas.DrawBitmap(drawn, dest, paint);
        }

        if (grouped)
            canvas.Restore();
    }

    // True when a bitmap drawn into width x height layout units covers exactly one device pixel per source pixel.
    private static bool IsPixelForPixel(SKCanvas canvas, SKBitmap bitmap, float width, float height)
    {
        var m = canvas.TotalMatrix;
        return m.SkewX == 0 && m.SkewY == 0 &&
               Math.Abs(width * Math.Abs(m.ScaleX) - bitmap.Width) < 0.01f &&
               Math.Abs(height * Math.Abs(m.ScaleY) - bitmap.Height) < 0.01f;
    }

    // Size of the bitmap scaled to fit inside width x height with its aspect ratio kept (never stretched).
    private static (int Width, int Height) FitSize(SKBitmap bitmap, int width, int height)
    {
        var scale = Math.Min(width / (double)bitmap.Width, height / (double)bitmap.Height);
        return (Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)));
    }

    // The rect that scales the bitmap to fit inside width x height, centred, aspect ratio kept.
    private static SKRect FitRect(SKBitmap bitmap, int width, int height)
    {
        var scale = Math.Min(width / (float)bitmap.Width, height / (float)bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        var x = (width - w) / 2f;
        var y = (height - h) / 2f;
        return new SKRect(x, y, x + w, y + h);
    }

    // Below this device-pixels-per-layout-pixel the canvas is showing the slide much smaller than its 1920x1080 layout
    // (live preview, editor previews). Above it (projector, full-size renders) bitmaps are drawn as they always were.
    private const float ShrinkBelowDeviceScale = 0.75f;

    /// <summary>
    /// When the canvas is scaled well below 1:1, returns a cached area-averaged copy of <paramref name="bitmap"/> sized
    /// for the device (its exact size, so it is drawn 1:1).
    /// The canvas's own filter would otherwise shrink the full-size bitmap every frame with a cubic that skips most of
    /// its pixels, which shimmers on fine text and thin lines (image slides, custom slides baked into a bitmap).
    /// Returns <paramref name="bitmap"/> itself whenever shrinking is not needed or not possible.
    /// </summary>
    private static SKBitmap ShrinkForDeviceScale(SKCanvas canvas, SKBitmap bitmap, float width, float height)
    {
        var m = canvas.TotalMatrix;
        if (m.SkewX != 0 || m.SkewY != 0)
            return bitmap; // rotated or skewed: not a plain scale

        var scaleX = Math.Abs(m.ScaleX);
        var scaleY = Math.Abs(m.ScaleY);
        if (scaleX <= 0 || scaleY <= 0 || Math.Max(scaleX, scaleY) >= ShrinkBelowDeviceScale)
            return bitmap;

        // The exact device size, so the copy is drawn 1:1. Rounding it up (to dodge a copy per pixel while a pane edge
        // is dragged) would make the canvas stretch it again, which is the softness this exists to avoid.
        var targetWidth = (int)Math.Round(width * scaleX);
        var targetHeight = (int)Math.Round(height * scaleY);
        if (targetWidth < 1 || targetHeight < 1 || bitmap.Width <= targetWidth || bitmap.Height <= targetHeight)
            return bitmap; // already close to (or smaller than) the size it is drawn at

        return DownscaledBitmapCache.GetOrCreate(bitmap, targetWidth, targetHeight) ?? bitmap;
    }

    private static HashSet<ElementSnapshot> ArtOf(SlideRenderSpec? spec) =>
        spec?.Elements.OfType<ArtElement>().Select(a => a.Element).ToHashSet() ?? new HashSet<ElementSnapshot>();

    private static void DrawArt(SKCanvas canvas, ArtElement art, float alpha)
    {
        if (alpha <= 0f) return;

        if (alpha >= 1f)
        {
            CustomSlideDrawer.DrawElement(canvas, art.Element);
            return;
        }

        // Faded as one group: a box's fill and its text must not show through each other.
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        canvas.SaveLayer(paint);
        CustomSlideDrawer.DrawElement(canvas, art.Element);
        canvas.Restore();
    }

    private static void DrawTextElement(SKCanvas canvas, TextLineElement element, float alpha)
    {
        if (alpha <= 0f) return;

        using var font = new SKFont(element.Typeface, element.FontSize)
        {
            Edging = SKFontEdging.SubpixelAntialias,
            Subpixel = true,
        };

        font.GetFontMetrics(out var metrics);
        // DrawText baseline = Bounds.Top + ascent height (ascent is negative in Skia)
        float baselineY = element.Bounds.Top - metrics.Ascent;

        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = element.Color.WithAlpha((byte)(element.Color.Alpha * alpha));

        ShadowPaint.Apply(paint, element.Shadow, alpha);

        canvas.DrawText(element.Text, element.Bounds.Left, baselineY, font, paint);

        if (element.Underline)
        {
            using var measurePaint = new SKPaint(font);
            UnderlinePaint.Draw(canvas, font, element.Bounds.Left, baselineY, measurePaint.MeasureText(element.Text), paint);
        }
    }

    private static (string, float)? GetTextIdentityKey(RenderElement element) => element switch
    {
        TextLineElement t => (t.Text, t.Bounds.Top),
        MultiRunTextLineElement m => (string.Concat(m.Runs.Select(r => r.Text)), m.Bounds.Top),
        _ => null
    };

    private static void DrawMultiRunTextElement(SKCanvas canvas, MultiRunTextLineElement element, float alpha)
    {
        if (alpha <= 0f) return;

        float maxFontSize = 0f;
        foreach (var run in element.Runs)
            if (run.FontSize > maxFontSize) maxFontSize = run.FontSize;

        using var refFont = new SKFont(element.Typeface, maxFontSize);
        refFont.GetFontMetrics(out var metrics);
        float baselineY = element.Bounds.Top - metrics.Ascent;

        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = element.Color.WithAlpha((byte)(element.Color.Alpha * alpha));

        ShadowPaint.Apply(paint, element.Shadow, alpha);

        float x = element.Bounds.Left;
        foreach (var run in element.Runs)
        {
            using var runFont = new SKFont(element.Typeface, run.FontSize)
            {
                Edging = SKFontEdging.SubpixelAntialias,
                Subpixel = true,
            };
            using var measurePaint = new SKPaint(runFont);
            canvas.DrawText(run.Text, x, baselineY + run.BaselineOffsetY, runFont, paint);
            x += measurePaint.MeasureText(run.Text);
        }

        // One line at the baseline under all the runs, superscripts included.
        if (element.Underline)
            UnderlinePaint.Draw(canvas, refFont, element.Bounds.Left, baselineY, x - element.Bounds.Left, paint);
    }
}

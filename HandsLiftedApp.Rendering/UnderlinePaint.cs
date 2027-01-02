using SkiaSharp;

namespace HandsLiftedApp.Rendering;

internal static class UnderlinePaint
{
    /// <summary>A line under text drawn at (<paramref name="x"/>, <paramref name="baseline"/>), placed and sized by the
    /// font's own metrics.</summary>
    public static void Draw(SKCanvas canvas, SKFont font, float x, float baseline, float width, SKPaint paint)
    {
        if (width <= 0) return;
        font.GetFontMetrics(out var metrics);
        float thickness = metrics.UnderlineThickness is { } t && t > 0 ? t : font.Size * 0.08f;
        float offset = metrics.UnderlinePosition is { } p ? p : font.Size * 0.1f;
        canvas.DrawRect(x, baseline + offset, width, thickness, paint);
    }
}

using SkiaSharp;

namespace HandsLiftedApp.Rendering;

internal static class ShadowPaint
{
    /// <summary>BlurRadius is turned into a Gaussian sigma of half its value.</summary>
    public static void Apply(SKPaint paint, DropShadowSpec? shadow, float alpha)
    {
        if (shadow == null) return;
        float sigma = shadow.BlurRadius / 2f;
        paint.ImageFilter = SKImageFilter.CreateDropShadow(shadow.OffsetX, shadow.OffsetY, sigma, sigma,
            shadow.Color.WithAlpha((byte)(shadow.Color.Alpha * alpha)));
    }
}

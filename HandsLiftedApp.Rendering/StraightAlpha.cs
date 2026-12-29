using System;

namespace HandsLiftedApp.Rendering;

/// <summary>Skia draws premultiplied colour; NDI's BGRA and RGBA carry straight alpha.</summary>
public static class StraightAlpha
{
    /// <summary>
    /// Un-premultiplies 4-byte pixels (alpha last) in place, then scales alpha alone by
    /// <paramref name="alphaMultiplier"/>. Sent premultiplied, a receiver would multiply by alpha again and darken
    /// every soft edge.
    /// </summary>
    public static void Convert(Span<byte> pixels, float alphaMultiplier)
    {
        var scale = alphaMultiplier < 1f;
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 0)
                continue;
            if (a != 0xFF)
            {
                pixels[i] = (byte)Math.Min(255, (pixels[i] * 255 + (a >> 1)) / a);
                pixels[i + 1] = (byte)Math.Min(255, (pixels[i + 1] * 255 + (a >> 1)) / a);
                pixels[i + 2] = (byte)Math.Min(255, (pixels[i + 2] * 255 + (a >> 1)) / a);
            }

            if (scale)
                pixels[i + 3] = (byte)(a * Math.Max(0f, alphaMultiplier) + 0.5f);
        }
    }
}

using System;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>
/// Draws one frame of the main output, the same layers the projector stacks: black, the motion background video, the
/// slide, and the video of a video slide over everything.
/// </summary>
public static class MainFrameRenderer
{
    /// <param name="motion">The motion background's picture, or null if there is none.</param>
    /// <param name="isVideoSlide">A video slide is live: it hides everything else, even before its first frame.</param>
    /// <param name="video">The video slide's picture, or null while there is none yet.</param>
    public static void Draw(SKCanvas canvas, SlideFrame slide, SKImage? motion, float motionOpacity,
        bool isVideoSlide, SKImage? video, int width, int height)
    {
        canvas.Clear(SKColors.Black);
        var whole = new SKRect(0, 0, width, height);

        if (isVideoSlide)
        {
            if (video != null) canvas.DrawImage(video, whole);
            return;
        }

        if (motion != null && motionOpacity > 0f)
        {
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Min(1f, motionOpacity))) };
            canvas.DrawImage(motion, whole, paint);
        }

        SlideRenderer.Draw(canvas, slide.Current, slide.Previous, slide.Progress, width, height);
    }
}

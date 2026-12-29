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
    /// <param name="videoOpacity">
    /// How opaque the video slide layer is (0-1). Below 1 it is drawn over the motion background and slide, which is
    /// how it fades in and out; at 1 it hides them.
    /// </param>
    public static void Draw(SKCanvas canvas, SlideFrame slide, SKImage? motion, float motionOpacity,
        bool isVideoSlide, SKImage? video, int width, int height, float videoOpacity = 1f)
    {
        canvas.Clear(SKColors.Black);
        var whole = new SKRect(0, 0, width, height);

        if (isVideoSlide && videoOpacity >= 1f)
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

        if (isVideoSlide && videoOpacity > 0f)
        {
            // No frame yet: the layer is black, as in the window.
            var alpha = (byte)Math.Round(255 * videoOpacity);
            using var paint = new SKPaint { Color = (video != null ? SKColors.White : SKColors.Black).WithAlpha(alpha) };
            if (video != null)
                canvas.DrawImage(video, whole, paint);
            else
                canvas.DrawRect(whole, paint);
        }
    }
}

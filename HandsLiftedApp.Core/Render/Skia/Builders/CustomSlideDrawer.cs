// HandsLiftedApp.Core/Render/Skia/Builders/CustomSlideDrawer.cs
// Core-side adapter over the UI-free drawer in HandsLiftedApp.Rendering.Builders.
using HandsLiftedApp.Data.Models.SlideElement;
using SkiaSharp;
using Pure = HandsLiftedApp.Rendering.Builders.CustomSlideDrawer;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

/// <summary>Draws a live custom slide model: takes a snapshot and hands it to the UI-free drawer.</summary>
public static class CustomSlideDrawer
{
    public const int CanvasWidth = Pure.CanvasWidth;
    public const int CanvasHeight = Pure.CanvasHeight;

    /// <summary>
    /// Draws onto <paramref name="canvas"/> without clearing it. <paramref name="hideTextOf"/> skips that element's
    /// glyphs but still draws its fill (used while it is edited inline).
    /// </summary>
    public static void Draw(SKCanvas canvas, CustomSlideModel slide, TextElement? hideTextOf = null)
    {
        int? hideIndex = null;
        if (hideTextOf != null)
        {
            int index = slide.SlideElements.IndexOf(hideTextOf);
            if (index >= 0) hideIndex = index;
        }
        Pure.Draw(canvas, slide.ToSnapshot(), hideIndex);
    }
}

// HandsLiftedApp.Core/Render/Skia/Builders/SongTitleSlideSpecBuilder.cs
// Core-side adapter over the UI-free builder in HandsLiftedApp.Rendering.Builders.
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using SkiaSharp;
using Pure = HandsLiftedApp.Rendering.Builders.SongTitleSlideSpecBuilder;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

public static class SongTitleSlideSpecBuilder
{
    public static SlideRenderSpec Build(SongTitleSlideInstance slide, SKBitmap? videoFrame = null) =>
        Pure.Build(slide.Title, slide.Copyright, slide.Theme?.ToSnapshot(), slide.HasMotionBackground, videoFrame);
}

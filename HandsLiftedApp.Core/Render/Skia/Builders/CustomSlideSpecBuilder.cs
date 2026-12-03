// HandsLiftedApp.Core/Render/Skia/Builders/CustomSlideSpecBuilder.cs
// Core-side adapter over the UI-free builder in HandsLiftedApp.Rendering.Builders.
using HandsLiftedApp.Rendering;
using Pure = HandsLiftedApp.Rendering.Builders.CustomSlideSpecBuilder;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

// Native SkiaSharp renderer for CustomSlide (element-based).
// Avoids off-screen Avalonia control rendering, which requires an active visual tree.
public static class CustomSlideSpecBuilder
{
    public static SlideRenderSpec? Build(CustomSlideModel slide) => Pure.Build(slide.ToSnapshot());
}

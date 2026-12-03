// HandsLiftedApp.Core/Render/Skia/Builders/ThemeBackgroundSpecBuilder.cs
// Core-side adapter over the UI-free builder in HandsLiftedApp.Rendering.Builders (rules and precedence are documented there).
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using SkiaSharp;
using Pure = HandsLiftedApp.Rendering.Builders.ThemeBackgroundSpecBuilder;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

public static class ThemeBackgroundSpecBuilder
{
    public static BackgroundSpec Build(BaseSlideTheme? theme, bool hasMotionBackground, SKBitmap? videoFrame = null) =>
        Pure.Build(theme?.ToSnapshot(), hasMotionBackground, videoFrame);
}

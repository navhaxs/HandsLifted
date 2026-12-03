// HandsLiftedApp.Core/Render/Skia/Builders/SongSlideSpecBuilder.cs
// Core-side adapter: turns runtime slides / live themes into snapshots and delegates to the UI-free builder in
// HandsLiftedApp.Rendering (same class name, namespace HandsLiftedApp.Rendering.Builders).
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using SkiaSharp;
using Pure = HandsLiftedApp.Rendering.Builders.SongSlideSpecBuilder;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

public static class SongSlideSpecBuilder
{
    /// <summary>Widest/tallest text block autofit allows (canvas minus margins).</summary>
    internal const float MaxTextWidth = Pure.MaxTextWidth;
    internal const float MaxTextHeight = Pure.MaxTextHeight;

    public static SlideRenderSpec Build(SongSlideInstance slide) =>
        Build(slide.Text, slide.Theme, slide.HasMotionBackground);

    /// <summary>
    /// Builds the spec from plain values, without a runtime slide instance. (A <see cref="SongSlideInstance"/> subscribes
    /// itself to its theme for as long as the theme lives, so callers that only need a spec, like theme thumbnails,
    /// must not construct one.)
    /// </summary>
    public static SlideRenderSpec Build(string? text, BaseSlideTheme? theme, bool hasMotionBackground) =>
        Pure.Build(text, theme?.ToSnapshot(), hasMotionBackground);

    /// <summary>Fresh typeface for the theme's font (caller disposes). For callers that hold a live theme.</summary>
    internal static SKTypeface GetTypeface(BaseSlideTheme theme) =>
        ThemeSnapshot.CreateTypeface(theme.FontFamilyAsText, (int)theme.FontWeight, theme.CalculatedTextFontItalic);
}

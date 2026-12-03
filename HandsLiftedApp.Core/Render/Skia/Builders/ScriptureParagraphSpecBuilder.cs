// HandsLiftedApp.Core/Render/Skia/Builders/ScriptureParagraphSpecBuilder.cs
// Core-side adapter over the UI-free builder in HandsLiftedApp.Rendering.Builders.
using System.Collections.Generic;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;
using Pure = HandsLiftedApp.Rendering.Builders.ScriptureParagraphSpecBuilder;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

public static class ScriptureParagraphSpecBuilder
{
    public static SlideRenderSpec Build(ScriptureSlideInstance slide) =>
        Build(slide.Theme, slide.Lines, slide.EffectiveFontSize);

    /// <summary>
    /// Builds the spec from plain values, without a runtime slide instance (which would queue a render and subscribe to
    /// the app-wide theme observables; callers like theme thumbnails must not construct one). Scripture slides have no
    /// motion background.
    /// </summary>
    public static SlideRenderSpec Build(BaseSlideTheme? theme, IReadOnlyList<ScriptureParagraphLine> lines, float? effectiveFontSize) =>
        Pure.Build(theme?.ToSnapshot(), lines, effectiveFontSize);
}

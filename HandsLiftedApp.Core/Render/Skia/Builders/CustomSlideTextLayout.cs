// HandsLiftedApp.Core/Render/Skia/Builders/CustomSlideTextLayout.cs
// Core-side adapter over the UI-free text layout in HandsLiftedApp.Rendering.Builders.
using System.Collections.Generic;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering;
using SkiaSharp;
using Pure = HandsLiftedApp.Rendering.Builders.CustomSlideTextLayout;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

/// <summary>Shared text layout for custom slide text elements, for callers that hold a live <see cref="TextElement"/>.</summary>
public static class CustomSlideTextLayout
{
    /// <summary>
    /// Creates a font for the element. Each call creates a fresh <see cref="SKTypeface"/>; the caller must
    /// dispose both the returned font and its <c>Typeface</c>.
    /// </summary>
    public static SKFont CreateFont(TextElement el) => Pure.CreateFont(el.ToSnapshot());

    public static IReadOnlyList<LayoutLine> Layout(TextElement el, SKFont font) => Pure.Layout(el.ToSnapshot(), font);
}

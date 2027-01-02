// HandsLiftedApp.Core/Render/Skia/ThemeSnapshot.cs
// Part of the UI-free rendering model (see docs/superpowers/specs/2026-12-03-rendering-extraction-design.md): no Avalonia,
// ReactiveUI or app types, so this file can move into a SkiaSharp-only library unchanged.
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

public enum TextAlign { Left, Center, Right, Justify }

public enum VerticalAlign { Top, Center, Bottom, Stretch }

/// <summary>
/// Everything the spec builders read from a slide theme, as plain immutable values. Created from a live
/// <c>BaseSlideTheme</c> by <c>ThemeSnapshotExtensions.ToSnapshot</c> at build time, so a snapshot never goes stale
/// relative to the render that uses it, but must not be held across theme edits.
/// </summary>
/// <param name="FontFamily">Family name as typed in the theme (<c>FontFamilyAsText</c>).</param>
/// <param name="FontWeight">Numeric weight, 100-900 (the value cast to <see cref="SKFontStyleWeight"/>).</param>
/// <param name="LineHeight">The theme's derived pixel line height (<c>FontSize * LineHeightEm</c>, truncated); used when autofit is off.</param>
/// <param name="Shadow">Null when the theme's drop shadow is disabled.</param>
/// <param name="BackgroundOpacity">0-100, as stored in the theme.</param>
/// <param name="IsGeneral">A General theme renders everything from its Slide layout, whatever else it has saved.</param>
/// <param name="Layouts">The theme's saved layouts; null when none has been edited. Read them through <see cref="ThemeLayouts.Resolve"/>.</param>
public sealed record ThemeSnapshot(
    string FontFamily,
    int FontWeight,
    bool Italic,
    float FontSize,
    float LineHeight,
    float LineHeightEm,
    SKColor TextColor,
    TextAlign TextAlign,
    bool AutofitEnabled,
    float AutofitMinFontSizeRatio,
    float TitleFontSize,
    float CopyrightFontSize,
    VerticalAlign TitleVerticalAlign,
    TextAlign TitleTextAlign,
    TextAlign CopyrightTextAlign,
    DropShadowSpec? Shadow,
    SKColor BackgroundColor,
    int BackgroundOpacity,
    string? BackgroundGraphicPath,
    ThemeLayoutSet? Layouts = null,
    bool IsGeneral = false)
{
    /// <summary>
    /// Fresh typeface for this theme's font; the caller owns and disposes it. Never share one between a measurement
    /// and a returned render element (see CLAUDE.md, SKBitmap / SkiaSharp gotchas).
    /// </summary>
    public SKTypeface CreateTypeface() => CreateTypeface(FontFamily, FontWeight, Italic);

    public SKTypeface CreateBoldTypeface() => CreateTypeface(FontFamily, (int)SKFontStyleWeight.Bold, Italic);

    public static SKTypeface CreateTypeface(string family, int weight, bool italic) =>
        RenderServices.Fonts.Get(family, weight, italic);
}

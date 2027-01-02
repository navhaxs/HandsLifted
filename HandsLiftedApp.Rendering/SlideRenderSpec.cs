// HandsLiftedApp.Core/Render/Skia/SlideRenderSpec.cs
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

public record SlideRenderSpec(
    BackgroundSpec Background,
    IReadOnlyList<RenderElement> Elements
);

public abstract record BackgroundSpec;
public record TransparentBackground() : BackgroundSpec;
public record SolidBackground(SKColor Color) : BackgroundSpec;
/// <param name="BackColor">Drawn first, behind the image. Null = nothing behind it (the canvas below shows through).</param>
/// <param name="Opacity">0..1 strength of the image over <paramref name="BackColor"/>.</param>
/// <param name="Fit">True = scale the image to fit inside the canvas keeping its aspect ratio (centred, the rest left to
/// <paramref name="BackColor"/>). False = stretch to fill the canvas (theme backgrounds).</param>
public record ImageBackground(string FilePath, SKColor? BackColor = null, float Opacity = 1f, bool Fit = false) : BackgroundSpec;
/// <inheritdoc cref="ImageBackground"/>
public record SkiaBitmapBackground(SKBitmap Bitmap, SKColor? BackColor = null, float Opacity = 1f, bool Fit = false) : BackgroundSpec;

public abstract record RenderElement(SKRect Bounds);

/// <remarks>
/// Structural equality is intentionally incomplete: <see cref="SKTypeface"/> uses reference equality,
/// so two elements with the same content but different typeface instances will not compare equal.
/// Transition diffing uses <see cref="TextLineElement.Text"/> directly — do not rely on record equality for semantic comparison.
/// </remarks>
public record TextLineElement(
    string Text,
    SKRect Bounds,
    SKTypeface Typeface,
    float FontSize,
    SKColor Color,
    DropShadowSpec? Shadow,
    bool Underline = false
) : RenderElement(Bounds);

public record TextRun(string Text, float FontSize, float BaselineOffsetY);

/// <remarks>
/// Like <see cref="TextLineElement"/>, structural equality is intentionally incomplete
/// (<see cref="SKTypeface"/> uses reference equality). Transition diffing uses the
/// concatenation of all <see cref="TextRun.Text"/> values plus <see cref="Bounds"/>.Top —
/// do not rely on record equality for semantic comparison.
/// </remarks>
public record MultiRunTextLineElement(
    IReadOnlyList<TextRun> Runs,
    SKRect Bounds,
    SKTypeface Typeface,
    SKColor Color,
    DropShadowSpec? Shadow,
    bool Underline = false
) : RenderElement(Bounds);

/// <summary>A static picture or text box of a theme layout, drawn exactly as on a custom slide.
/// Record equality of <paramref name="Element"/> is its identity across a transition.</summary>
public sealed record ArtElement(ElementSnapshot Element)
    : RenderElement(SKRect.Create(Element.X, Element.Y, Element.Width, Element.Height));

public record DropShadowSpec(float OffsetX, float OffsetY, float BlurRadius, SKColor Color);

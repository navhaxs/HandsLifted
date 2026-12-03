// HandsLiftedApp.Core/Render/Skia/CustomSlideSnapshot.cs
// UI-free (SkiaSharp only), like ThemeSnapshot: moves into the rendering library unchanged.
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Core.Render.Skia;

/// <summary>
/// A custom slide as plain values for <c>CustomSlideDrawer</c>. <see cref="Elements"/> is in z-order: index 0 is
/// frontmost, so the drawer paints last to first. A snapshot is taken at draw time and not held across edits.
/// </summary>
public sealed record CustomSlideSnapshot(
    SKColor Background,
    string? BackgroundGraphicPath,
    IReadOnlyList<ElementSnapshot> Elements);

/// <summary>Position and size are in 1920x1080 slide pixels.</summary>
public abstract record ElementSnapshot(int X, int Y, int Width, int Height);

/// <param name="Bold">True only for the Bold weight; every other weight draws as normal (as the editor offers).</param>
/// <param name="LineHeight">Derived pixel line height (<c>FontSize * LineHeightEm</c>); 0 or less means 1.2 x the font size.</param>
/// <param name="Background">Fill drawn behind the text; fully transparent means none.</param>
public sealed record TextElementSnapshot(
    int X, int Y, int Width, int Height,
    string Text,
    string FontFamily,
    bool Bold,
    bool Italic,
    bool Underline,
    int FontSize,
    int LineHeight,
    TextAlign TextAlign,
    VerticalAlign VerticalAlign,
    SKColor Foreground,
    SKColor Background) : ElementSnapshot(X, Y, Width, Height);

public sealed record ImageElementSnapshot(int X, int Y, int Width, int Height, string FilePath)
    : ElementSnapshot(X, Y, Width, Height);

using System;
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Builders;

/// <summary>What the theme-driven builders share: the draw order of a layout and placing text in its boxes.</summary>
internal static class LayoutRender
{
    /// <summary>
    /// Art in layout order around the placeholders; each placeholder's lines go where its box sits in that order.
    /// A fallback box, for a role the layout has no box for, is drawn on top.
    /// </summary>
    public static List<RenderElement> Compose(LayoutSnapshot layout, Func<PlaceholderItem, IEnumerable<RenderElement>> text,
        params PlaceholderItem[] fallbacks)
    {
        var result = new List<RenderElement>();
        foreach (var item in layout.Items)
        {
            if (item is ArtItem art) result.Add(new ArtElement(art.Element));
            else if (item is PlaceholderItem p)
            {
                if (p.Style.Background.Alpha > 0) result.Add(new ArtElement(Filled(p)));
                result.AddRange(text(p));
            }
        }
        foreach (var f in fallbacks)
            if (layout.Find(f.Role) == null) result.AddRange(text(f));
        return result;
    }

    /// <summary>The layout's box for a role, or the box the theme's flat values give when it has none.</summary>
    public static PlaceholderItem BoxOrDefault(LayoutSnapshot layout, ThemeSnapshot theme, ThemeLayoutKind kind,
        PlaceholderRole role, float scale = 1f) =>
        layout.Find(role) ?? ThemeLayouts.Resolve(theme with { Layouts = null }, kind, scale).Find(role)!;

    // A box's fill, drawn like a custom slide text box with no text.
    private static TextElementSnapshot Filled(PlaceholderItem p) => p.Style with
    {
        Text = "", X = (int)MathF.Round(p.Rect.Left), Y = (int)MathF.Round(p.Rect.Top),
        Width = (int)MathF.Round(p.Rect.Width), Height = (int)MathF.Round(p.Rect.Height)
    };

    public static SKTypeface CreateTypeface(PlaceholderItem p) =>
        ThemeSnapshot.CreateTypeface(p.Style.FontFamily, p.Style.FontWeight, p.Style.Italic);

    // Centring goes through MidX/MidY so that a converted theme gets exactly the canvas-centred positions.
    public static float X(PlaceholderItem p, float textWidth) => p.Style.TextAlign switch
    {
        TextAlign.Right => p.Rect.Right - textWidth,
        TextAlign.Left => p.Rect.Left,
        _ => p.Rect.MidX - textWidth / 2f, // Center / Justify
    };

    public static float Top(PlaceholderItem p, float blockHeight) => p.Style.VerticalAlign switch
    {
        VerticalAlign.Top => p.Rect.Top,
        VerticalAlign.Bottom => p.Rect.Bottom - blockHeight,
        _ => p.Rect.MidY - blockHeight / 2f, // Center / Stretch
    };

    /// <summary>
    /// Wraps a box's text at its size or, when the box autofits, at the largest size (in 4 px steps down to the minimum)
    /// whose wrapped lines fit the box height.
    /// </summary>
    public static (float Size, List<string> Lines) FitWrapped(PlaceholderItem p, Func<SKPaint, List<string>> wrap)
    {
        const float step = 4f;
        float floor = p.Style.AutofitMinRatio > 0 ? Math.Max(1f, p.FontSize * p.Style.AutofitMinRatio) : p.FontSize;

        using var typeface = CreateTypeface(p);
        for (float size = p.FontSize; ; size = Math.Max(floor, size - step))
        {
            using var font = new SKFont(typeface, size);
            using var paint = new SKPaint(font);
            var lines = wrap(paint);
            if (size <= floor || lines.Count * size * p.LineHeightEm <= p.Rect.Height) return (size, lines);
        }
    }
}

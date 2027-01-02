namespace HandsLiftedApp.Rendering.Builders;

/// <summary>
/// The layout one scripture page is drawn in, shared by the paginator (Core) and the spec builder so that both use the
/// same boxes: a page with header lines uses the First slide layout, any other page the Following slides layout (so a
/// reading with no header uses Following throughout).
/// </summary>
/// <param name="Header">The header's box; null for a page without a header.</param>
/// <param name="Scale">The page's shrink: its body size over the theme's size.</param>
public sealed record ScripturePageLayout(LayoutSnapshot Layout, PlaceholderItem? Header, PlaceholderItem Body,
    float Scale)
{
    private float ThemeFontSize { get; init; }
    private float BodyFontSize { get; init; }

    public static ScripturePageLayout For(ThemeSnapshot theme, bool hasHeader, float bodyFontSize)
    {
        var kind = hasHeader ? ThemeLayoutKind.FirstSlide : ThemeLayoutKind.FollowingSlides;
        float scale = theme.FontSize > 0 ? bodyFontSize / theme.FontSize : 1f;
        var layout = ThemeLayouts.Resolve(theme, kind, scale);

        return new ScripturePageLayout(layout,
            hasHeader ? LayoutRender.BoxOrDefault(layout, theme, kind, PlaceholderRole.Header, scale) : null,
            LayoutRender.BoxOrDefault(layout, theme, kind, PlaceholderRole.Body, scale),
            scale) { ThemeFontSize = theme.FontSize, BodyFontSize = bodyFontSize };
    }

    /// <summary>A box's text size at this page's shrink.</summary>
    // Ratio first: a box at the theme's own size gives exactly the page's body size.
    public float Size(PlaceholderItem box) =>
        ThemeFontSize > 0 ? box.FontSize / ThemeFontSize * BodyFontSize : box.FontSize;
}

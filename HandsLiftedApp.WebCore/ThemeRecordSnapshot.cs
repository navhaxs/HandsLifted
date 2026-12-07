using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Portal;
using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.WebCore;

/// <summary>
/// <see cref="ThemeRecord"/> to the renderer's <see cref="ThemeSnapshot"/>, mirroring Core's <c>BaseSlideTheme.ToSnapshot()</c> without
/// needing a live theme: line height is <c>(int)(FontSize * LineHeightEm)</c>, anything that is not Left/Right/Justify is centred.
/// A picture background (media kind Server) becomes the path <c>media://{id}</c>, which <see cref="WebAssets"/> serves once the page has
/// handed the image over; motion video is not wired in the web slice yet.
/// </summary>
public static class ThemeRecordSnapshot
{
    public static ThemeSnapshot ToSnapshot(this ThemeRecord t)
    {
        DropShadowSpec? shadow = t.DropShadowEnabled
            ? new DropShadowSpec((float)t.DropShadowOffsetX, (float)t.DropShadowOffsetY, (float)t.DropShadowBlurRadius, Colour(t.DropShadowColour))
            : null;

        return new ThemeSnapshot(
            FontFamily: t.FontFamily,
            FontWeight: t.FontWeight,
            Italic: t.FontStyle == SlideFontStyle.Italic,
            FontSize: t.FontSize,
            LineHeight: (int)(t.FontSize * t.LineHeightEm),
            LineHeightEm: (float)t.LineHeightEm,
            TextColor: Colour(t.TextColour),
            TextAlign: Align(t.TextAlignment),
            AutofitEnabled: t.AutofitEnabled,
            AutofitMinFontSizeRatio: (float)t.AutofitMinFontSizeRatio,
            TitleFontSize: t.TitleFontSize,
            CopyrightFontSize: t.CopyrightFontSize,
            TitleVerticalAlign: t.TitleVerticalAlignment switch
            {
                SlideVerticalAlignment.Top => VerticalAlign.Top,
                SlideVerticalAlignment.Bottom => VerticalAlign.Bottom,
                SlideVerticalAlignment.Stretch => VerticalAlign.Stretch,
                _ => VerticalAlign.Center,
            },
            TitleTextAlign: Align(t.TitleTextAlignment),
            CopyrightTextAlign: Align(t.CopyrightTextAlignment),
            Shadow: shadow,
            BackgroundColor: Colour(t.BackgroundColour),
            BackgroundOpacity: t.BackgroundOpacity,
            BackgroundGraphicPath: WebAssets.PathOf(t.BackgroundGraphic));
    }

    private static SKColor Colour(string hex)
    {
        var c = ArgbColor.Parse(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }

    private static TextAlign Align(SlideTextAlignment a) => a switch
    {
        SlideTextAlignment.Left => TextAlign.Left,
        SlideTextAlignment.Right => TextAlign.Right,
        SlideTextAlignment.Justify => TextAlign.Justify,
        _ => TextAlign.Center,
    };
}

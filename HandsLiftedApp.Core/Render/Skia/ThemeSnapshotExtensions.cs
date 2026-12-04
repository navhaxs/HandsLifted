// HandsLiftedApp.Core/Render/Skia/ThemeSnapshotExtensions.cs
// The Avalonia/app-facing half of ThemeSnapshot: stays in Core when the snapshot model moves to the rendering library.
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;
using SkiaSharp;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Render.Skia;

public static class ThemeSnapshotExtensions
{
    /// <summary>
    /// Reads the theme's rendering-relevant values. Derived values (<c>LineHeight</c>, <c>CalculatedTextFontItalic</c>)
    /// are read as the builders always read them, so what a snapshot holds is exactly what the builders used to see.
    /// </summary>
    public static ThemeSnapshot ToSnapshot(this BaseSlideTheme theme)
    {
        DropShadowSpec? shadow = null;
        if (theme.DropShadowEnabled)
        {
            ArgbColor shadowColour = theme.DropShadowColour;
            shadow = new DropShadowSpec(
                (float)theme.DropShadowOffsetX,
                (float)theme.DropShadowOffsetY,
                (float)theme.DropShadowBlurRadius,
                ToSkColor(shadowColour));
        }

        return new ThemeSnapshot(
            FontFamily: theme.FontFamilyAsText,
            FontWeight: (int)theme.FontWeight,
            Italic: theme.CalculatedTextFontItalic,
            FontSize: theme.FontSize,
            LineHeight: theme.LineHeight,
            LineHeightEm: (float)theme.LineHeightEm,
            TextColor: ToSkColor(theme.TextArgb),
            TextAlign: ToTextAlign(theme.TextAlignment),
            AutofitEnabled: theme.AutofitEnabled,
            AutofitMinFontSizeRatio: (float)theme.AutofitMinFontSizeRatio,
            TitleFontSize: theme.TitleFontSize,
            CopyrightFontSize: theme.CopyrightFontSize,
            TitleVerticalAlign: ToVerticalAlign(theme.TitleVerticalAlignment),
            TitleTextAlign: ToTextAlign(theme.TitleTextAlignment),
            CopyrightTextAlign: ToTextAlign(theme.CopyrightTextAlignment),
            Shadow: shadow,
            BackgroundColor: ToSkColor(theme.BackgroundArgb),
            BackgroundOpacity: theme.BackgroundOpacity,
            BackgroundGraphicPath: theme.BackgroundGraphicFilePath);
    }

    public static SKColor ToSkColor(ArgbColor c) => new(c.R, c.G, c.B, c.A);

    public static SKColor ToSkColor(Color c) => new(c.R, c.G, c.B, c.A);

    // Anything other than Left/Right/Justify (Center, and Avalonia's Start/End) was laid out centred by the builders.
    public static TextAlign ToTextAlign(SlideTextAlignment a) => a switch
    {
        SlideTextAlignment.Left => TextAlign.Left,
        SlideTextAlignment.Right => TextAlign.Right,
        SlideTextAlignment.Justify => TextAlign.Justify,
        _ => TextAlign.Center,
    };

    public static VerticalAlign ToVerticalAlign(SlideVerticalAlignment a) => a switch
    {
        SlideVerticalAlignment.Top => VerticalAlign.Top,
        SlideVerticalAlignment.Bottom => VerticalAlign.Bottom,
        SlideVerticalAlignment.Stretch => VerticalAlign.Stretch,
        _ => VerticalAlign.Center,
    };
}

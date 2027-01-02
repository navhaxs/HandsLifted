// HandsLiftedApp.Core/Render/Skia/ThemeSnapshotExtensions.cs
// The Avalonia/app-facing half of ThemeSnapshot: stays in Core when the snapshot model moves to the rendering library.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using SkiaSharp;
using HandsLiftedApp.Rendering;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;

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
            BackgroundGraphicPath: theme.BackgroundGraphicFilePath,
            Layouts: ToLayouts(theme),
            IsGeneral: theme.Type == SlideThemeType.General);
    }

    /// <summary>The theme's five layout slides, saved or not.</summary>
    internal static (ThemeLayoutKind Kind, CustomSlideModel? Slide)[] LayoutSlides(this BaseSlideTheme theme) => new[]
    {
        (ThemeLayoutKind.Slide, theme.SlideLayout),
        (ThemeLayoutKind.SongTitle, theme.SongTitleLayout),
        (ThemeLayoutKind.Stanza, theme.StanzaLayout),
        (ThemeLayoutKind.FirstSlide, theme.FirstSlideLayout),
        (ThemeLayoutKind.FollowingSlides, theme.FollowingSlidesLayout),
    };

    private static ThemeLayoutSet? ToLayouts(BaseSlideTheme theme)
    {
        var set = new ThemeLayoutSet(
            ToLayout(theme.SlideLayout),
            ToLayout(theme.SongTitleLayout),
            ToLayout(theme.StanzaLayout),
            ToLayout(theme.FirstSlideLayout),
            ToLayout(theme.FollowingSlidesLayout));
        return set.IsEmpty ? null : set;
    }

    // A box with a role is a placeholder, everything else art. A layout has one box per role: in list order (index 0
    // is frontmost) a later one with the same role is art.
    private static LayoutSnapshot? ToLayout(CustomSlideModel? slide)
    {
        if (slide == null) return null;

        var roles = new HashSet<TextRole>();
        var items = new List<LayoutItem>();
        foreach (var element in CopyElements(slide))
        {
            if (element is not TextElement text)
            {
                items.Add(new ArtItem(element.ToSnapshot()));
                continue;
            }

            // computed here: TextElement.LineHeight is filled in asynchronously
            var style = text.ToSnapshot() with { LineHeight = (int)(text.FontSize * text.LineHeightEm) };
            if (ToRole(text.Role) is not { } role || !roles.Add(text.Role))
            {
                items.Add(new ArtItem(style));
                continue;
            }

            items.Add(new PlaceholderItem(role, SKRect.Create(style.X, style.Y, style.Width, style.Height),
                style with
                {
                    Text = "", // only sample text, for the editor
                    TextAlign = style.TextAlign == TextAlign.Justify ? TextAlign.Center : style.TextAlign,
                },
                style.FontSize, (float)text.LineHeightEm));
        }

        items.Reverse(); // draw order: back to front
        return new LayoutSnapshot(ToSkColor(slide.BackgroundArgb), slide.BackgroundOpacity,
            slide.BackgroundGraphicFilePath, items);
    }

    private static PlaceholderRole? ToRole(TextRole role) => role switch
    {
        TextRole.Body => PlaceholderRole.Body,
        TextRole.Title => PlaceholderRole.Title,
        TextRole.Copyright => PlaceholderRole.Copyright,
        TextRole.Header => PlaceholderRole.Header,
        _ => null,
    };

    // Render threads take snapshots while the UI thread may be editing the layout.
    private static IEnumerable<SlideElement> CopyElements(CustomSlideModel slide)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // a removal during the copy can leave empty slots
                return slide.SlideElements.ToArray().Where(e => e != null);
            }
            catch (Exception ex) when (attempt < 3 && ex is InvalidOperationException or ArgumentException)
            {
            }
        }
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

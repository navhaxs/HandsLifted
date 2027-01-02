// HandsLiftedApp.Core/Render/Skia/CustomSlideSnapshotExtensions.cs
// The Avalonia/app-facing half of CustomSlideSnapshot: stays in Core when the rendering library is split out.
using System.Linq;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Render.Skia;

public static class CustomSlideSnapshotExtensions
{
    public static CustomSlideSnapshot ToSnapshot(this CustomSlideModel slide) => new(
        Background: ThemeSnapshotExtensions.ToSkColor(slide.BackgroundArgb),
        BackgroundGraphicPath: slide.BackgroundGraphicFilePath,
        Elements: slide.SlideElements.Select(ToSnapshot).ToArray(),
        BackgroundOpacity: slide.BackgroundOpacity);

    public static ElementSnapshot ToSnapshot(this SlideElement element) => element switch
    {
        TextElement t => t.ToSnapshot(),
        ImageElement i => new ImageElementSnapshot(i.X, i.Y, i.Width, i.Height, i.FilePath),
        // Unknown element kinds were skipped by the drawer; an empty image element is skipped the same way.
        _ => new ImageElementSnapshot(element.X, element.Y, element.Width, element.Height, ""),
    };

    public static TextElementSnapshot ToSnapshot(this TextElement el) => new(
        el.X, el.Y, el.Width, el.Height,
        Text: el.Text,
        FontFamily: el.FontFamilyAsText,
        FontWeight: (int)el.FontWeight,
        Italic: el.Italic,
        Underline: el.Underline,
        FontSize: el.FontSize,
        LineHeight: el.LineHeight,
        TextAlign: ToTextAlign(el.TextAlignment),
        VerticalAlign: ThemeSnapshotExtensions.ToVerticalAlign(el.VerticalAlignment),
        Foreground: ThemeSnapshotExtensions.ToSkColor(el.ForegroundArgb),
        Background: ThemeSnapshotExtensions.ToSkColor(el.BackgroundArgb),
        Shadow: el.ShadowEnabled
            ? new DropShadowSpec((float)el.ShadowOffsetX, (float)el.ShadowOffsetY, (float)el.ShadowBlurRadius,
                ThemeSnapshotExtensions.ToSkColor(el.ShadowArgb))
            : null,
        AutofitMinRatio: el.AutofitEnabled ? (float)el.AutofitMinFontSizeRatio : 0);

    // Custom text laid out anything but Center/Right/Justify (Left, and Avalonia's Start/End) at the left edge. The theme
    // builders centre those instead, so this is deliberately not ThemeSnapshotExtensions.ToTextAlign.
    private static TextAlign ToTextAlign(SlideTextAlignment a) => a switch
    {
        SlideTextAlignment.Center => TextAlign.Center,
        SlideTextAlignment.Right => TextAlign.Right,
        SlideTextAlignment.Justify => TextAlign.Justify,
        _ => TextAlign.Left,
    };
}

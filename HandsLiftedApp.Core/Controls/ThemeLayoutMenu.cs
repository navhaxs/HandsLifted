using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Controls;

/// <summary>
/// The rows of a menu of theme layout previews: a <see cref="MenuWrapPanel"/> of tiles, two to a row, under full-width
/// headings (Views/LayoutMenuStyles.axaml).
/// </summary>
public static class ThemeLayoutMenu
{
    /// <summary>Width of a preview, as in the theme pickers.</summary>
    private const double TileWidth = 150;

    // A separator, as keyboard navigation stops dead at a disabled menu item.
    public static Separator Heading(string text)
    {
        var heading = new Separator { Tag = text };
        heading.Classes.Add("layoutHeading");
        return heading;
    }

    /// <summary>A preview of one layout over <paramref name="caption"/>. Its Tag is (theme, kind).</summary>
    public static MenuItem Tile(BaseSlideTheme theme, ThemeLayoutKind kind, string caption)
    {
        var tile = new MenuItem
        {
            Header = new StackPanel
            {
                Spacing = 3,
                Width = TileWidth,
                Children =
                {
                    new ThemePreviewImage { SlideTheme = theme, LayoutKind = kind },
                    new TextBlock
                    {
                        Text = caption,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            },
            Tag = (theme, kind),
        };
        tile.Classes.Add("layoutTile");
        return tile;
    }
}

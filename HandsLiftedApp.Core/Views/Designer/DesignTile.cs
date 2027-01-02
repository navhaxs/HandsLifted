using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Converters;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Core.Views.Designer;

/// <summary>One design of the gallery: its thumbnail, the "default (...)" captions and its name.</summary>
public class DesignTile : UserControl
{
    private readonly ThemePreviewImage _picture = new();
    private readonly TextBlock _name;
    private readonly StackPanel _captions = new();

    public DesignTile(BaseSlideTheme design)
    {
        Design = design;
        Focusable = true;

        _name = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Content = new Border
        {
            Name = "TileBorder",
            // transparent, so that the gaps between the parts are the tile too
            Background = Brushes.Transparent,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(6),
            Child = new StackPanel { Spacing = 2, Children = { _picture, _name, _captions } },
        };
        ThumbnailHeight = 72;
        RefreshName();
    }

    public BaseSlideTheme Design { get; }

    /// <summary>The height of the thumbnail; the width of the tile follows (16:9).</summary>
    internal double ThumbnailHeight
    {
        set
        {
            var width = Math.Round(value * 16 / 9);
            if (_picture.Width == width) return;
            _picture.Width = width;
            _picture.Height = value;
            _name.MaxWidth = width;
            _captions.Width = width;
        }
    }

    internal int CaptionCount => _captions.Children.Count;

    internal void RefreshName()
    {
        _name.Text = Design.Name;
        ToolTip.SetTip(this, Design.Name);
    }

    /// <summary>The star badge and captions, by the same rules as the designer window's lists.</summary>
    internal void RefreshDefaults(PlaylistInstance playlist)
    {
        var prefs = Globals.Instance.AppPreferences;
        var culture = System.Globalization.CultureInfo.CurrentCulture;

        bool Is(Avalonia.Data.Converters.IMultiValueConverter converter, Guid? appDefault, Guid? playlistDefault) =>
            converter.Convert(new List<object?> { Design, appDefault, playlistDefault }, typeof(bool), null, culture)
                is true;

        var captions = new List<string>();
        if (new IsDefaultThemeConverter().Convert(Design, typeof(bool), null, culture) is true)
            captions.Add("default");
        if (Is(new IsDefaultSongThemeConverter(), prefs?.DefaultSongThemeId, playlist.DefaultSongThemeId))
            captions.Add("default (songs)");
        if (Is(new IsDefaultSongMotionThemeConverter(), prefs?.DefaultSongMotionThemeId,
                playlist.DefaultSongMotionThemeId))
            captions.Add("default (songs, motion)");
        if (Is(new IsDefaultScriptureThemeConverter(), prefs?.DefaultScriptureThemeId,
                playlist.DefaultScriptureThemeId))
            captions.Add("default (scripture)");

        _picture.IsDefault = captions.Count > 0;
        if (captions.SequenceEqual(_captions.Children.Cast<TextBlock>().Select(c => c.Text!))) return;

        _captions.Children.Clear();
        _captions.Children.AddRange(captions.Select(text => new TextBlock
        {
            Text = text,
            FontSize = 10,
            Opacity = 0.7,
            HorizontalAlignment = HorizontalAlignment.Center,
        }));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // only a tile that gets to be seen renders a thumbnail: the panel starts hidden
        _picture.SlideTheme = Design;
        return base.MeasureOverride(availableSize);
    }
}

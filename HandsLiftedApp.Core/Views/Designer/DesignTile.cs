using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Converters;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using Serilog;

namespace HandsLiftedApp.Core.Views.Designer;

/// <summary>
/// One design of the gallery: its thumbnail, the "default (...)" captions and its name. While the mouse is over a
/// design with more than one layout, the thumbnail cycles through them.
/// </summary>
public class DesignTile : UserControl
{
    private static readonly TimeSpan ProgressTick = TimeSpan.FromMilliseconds(33);

    private readonly ThemePreviewImage _picture = new();
    private readonly Panel _preview;
    private readonly ProgressBar _progress;
    private readonly TextBlock _layoutName;
    private readonly Border _layoutNameBadge;
    private readonly DispatcherTimer _hoverTimer = new() { Interval = ProgressTick };
    private readonly Stopwatch _stepClock = new();
    private int _step;

    private const double DragDeadzone = 6;
    private PointerPressedEventArgs? _dragPress;
    private Point _dragStart;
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
        // drawn over the thumbnail, so playing does not change the tile's size; the badges use the right hand corners
        _progress = new ProgressBar
        {
            Name = "HoverProgress",
            Minimum = 0,
            Maximum = 1,
            MinWidth = 0,
            MinHeight = 0,
            Height = 3,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false,
        };
        _layoutName = new TextBlock { Name = "HoverCaption", FontSize = 10, Foreground = Brushes.White };
        _layoutNameBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 1),
            Margin = new Thickness(3, 3, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
            Child = _layoutName,
        };
        _preview = new Panel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _picture, _layoutNameBadge, _progress },
        };
        _hoverTimer.Tick += (_, _) => AdvancePreview();

        Content = new Border
        {
            Name = "TileBorder",
            // transparent, so that the gaps between the parts are the tile too
            Background = Brushes.Transparent,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(6),
            Child = new StackPanel { Spacing = 2, Children = { _preview, _name, _captions } },
        };
        ThumbnailHeight = 72;
        RefreshName();
    }

    public BaseSlideTheme Design { get; }

    /// <summary>How long each layout is shown during the hover preview.</summary>
    internal static TimeSpan HoverStep { get; set; } = TimeSpan.FromSeconds(1.5);

    internal bool IsPreviewPlaying => _hoverTimer.IsEnabled;

    /// <summary>The height of the thumbnail; the width of the tile follows (16:9).</summary>
    internal double ThumbnailHeight
    {
        set
        {
            var width = Math.Round(value * 16 / 9);
            if (_picture.Width == width) return;
            _preview.Width = width;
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
        // on the name only: over the whole tile it could cover the hover preview
        ToolTip.SetTip(_name, Design.Name);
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

    // ---------------- hover preview ----------------

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        StartPreview();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        StopPreview();
    }

    // ---------------- dragging ----------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragPress = e; // the drag has to be started with the press
        _dragStart = e.GetPosition(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragPress = null;
    }

    protected override async void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragPress is not { } press) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            // released where this tile did not see it
            _dragPress = null;
            return;
        }

        var moved = e.GetPosition(this) - _dragStart;
        if (Math.Abs(moved.X) < DragDeadzone && Math.Abs(moved.Y) < DragDeadzone) return;

        _dragPress = null;
        StopPreview();
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DesignDragData.Format, new DesignDragData(Design.Id)));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Dragging design {Design} failed", Design.Name);
        }
        finally
        {
            // however the drag ended, cancelled included
            DesignDropOverlay.ClearAll();
        }
    }

    // a removed design, or a tile moved to rebuilt sections: no exit is certain to follow
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _dragPress = null;
        StopPreview();
    }

    private void StartPreview()
    {
        var kinds = ThemeLayoutDrafts.KindsOf(Design.Type);
        if (kinds.Count < 2) return;

        _step = 0;
        ShowStep(kinds[0]);
        _progress.IsVisible = true;
        _layoutNameBadge.IsVisible = true;
        _hoverTimer.Start();
    }

    /// <summary>Stops the hover preview, if one is playing, and goes back to the design's usual picture.</summary>
    internal void StopPreview()
    {
        _hoverTimer.Stop();
        _stepClock.Reset();
        _progress.IsVisible = false;
        _layoutNameBadge.IsVisible = false;
        _picture.LayoutKind = null;
    }

    private void ShowStep(ThemeLayoutKind kind)
    {
        _picture.LayoutKind = kind;
        _layoutName.Text = SlideThemeDesigner.TabHeader(kind);
        _progress.Value = 0;
        _stepClock.Restart();
    }

    private void AdvancePreview()
    {
        var kinds = ThemeLayoutDrafts.KindsOf(Design.Type);
        // hidden by the keyboard under a still mouse, or no longer a design with layouts to cycle
        if (!IsEffectivelyVisible || kinds.Count < 2)
        {
            StopPreview();
            return;
        }

        var done = _stepClock.Elapsed / HoverStep;
        if (done < 1)
        {
            _progress.Value = done;
            return;
        }

        _step = (_step + 1) % kinds.Count;
        ShowStep(kinds[_step]);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // only a tile that gets to be seen renders a thumbnail: the panel starts hidden
        _picture.SlideTheme = Design;
        return base.MeasureOverride(availableSize);
    }
}

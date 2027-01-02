using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Views.Editor;
using Material.Icons;
using Material.Icons.Avalonia;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Views.Designer;

/// <summary>
/// The main window's designs: one row of thumbnails, grouped by type. Every change made here is a step of the
/// playlist's history (<see cref="DesignActions"/>); editing a design itself happens in the designer window.
/// Themes, the playlist and the preferences outlive the view, so it listens to them only while it is on screen.
/// </summary>
public partial class DesignGallery : UserControl
{
    private const double MinThumbnailHeight = 72;
    private const double MaxThumbnailHeight = 180;
    // what a tile's column needs besides its thumbnail: section title, name, borders and the scroll bar
    private const double ChromeHeight = 72;
    private const double CaptionHeight = 16;

    private readonly Dictionary<BaseSlideTheme, DesignTile> _tiles = new(ReferenceEqualityComparer.Instance);
    private double _thumbnailHeight = MinThumbnailHeight;

    private bool _attached;
    private MainViewModel? _viewModel;
    private PlaylistInstance? _playlist;
    private ObservableCollection<BaseSlideTheme>? _designs;
    private AppPreferencesViewModel? _preferences;
    private readonly HashSet<BaseSlideTheme> _watchedThemes = new(ReferenceEqualityComparer.Instance);

    /// <summary>The designer window last opened from here.</summary>
    internal SlideDesignerWindow? OpenedDesigner { get; private set; }

    public DesignGallery()
    {
        InitializeComponent();

        GalleryScroller.AddHandler(PointerWheelChangedEvent, Scroller_OnPointerWheelChanged,
            RoutingStrategies.Tunnel);

        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            // closing a window does not take its content off the visual tree
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                window.Closed -= OnWindowClosed;
                window.Closed += OnWindowClosed;
            }

            Watch();
        };
        DetachedFromVisualTree += (_, _) => Unwatch();
        DataContextChanged += (_, _) => Watch();
    }

    private void OnWindowClosed(object? sender, EventArgs e) => Unwatch();

    // ---------------- following the playlist and the themes ----------------

    private void Watch()
    {
        StopListening();
        if (!_attached) return;

        _viewModel = DataContext as MainViewModel;
        if (_viewModel != null) _viewModel.PropertyChanged += OnViewModelChanged;
        _playlist = _viewModel?.Playlist;
        if (_playlist != null) _playlist.PropertyChanged += OnPlaylistChanged;
        _designs = _playlist?.Designs;
        if (_designs != null) _designs.CollectionChanged += OnDesignsChanged;
        _preferences = Globals.Instance.AppPreferences;
        if (_preferences != null) _preferences.PropertyChanged += OnPreferencesChanged;

        Sync();
    }

    private void Unwatch()
    {
        _attached = false;
        StopListening();
    }

    private void StopListening()
    {
        if (_viewModel != null) _viewModel.PropertyChanged -= OnViewModelChanged;
        if (_playlist != null) _playlist.PropertyChanged -= OnPlaylistChanged;
        if (_designs != null) _designs.CollectionChanged -= OnDesignsChanged;
        if (_preferences != null) _preferences.PropertyChanged -= OnPreferencesChanged;
        foreach (var theme in _watchedThemes) theme.PropertyChanged -= OnThemeChanged;
        _watchedThemes.Clear();
        _viewModel = null;
        _playlist = null;
        _designs = null;
        _preferences = null;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Playlist)) OnUiThread(Watch);
    }

    private void OnPlaylistChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaylistInstance.Designs)) OnUiThread(Watch);
        else if (IsDefaultId(e.PropertyName)) OnUiThread(RefreshDefaults);
    }

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsDefaultId(e.PropertyName)) OnUiThread(RefreshDefaults);
    }

    private static bool IsDefaultId(string? property) =>
        property != null && property.StartsWith("Default", StringComparison.Ordinal) &&
        property.Contains("Theme", StringComparison.Ordinal);

    private void OnDesignsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Sync();

    private void OnThemeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BaseSlideTheme.Type)) OnUiThread(Sync);
        else if (e.PropertyName == nameof(BaseSlideTheme.Name) && sender is BaseSlideTheme theme)
            OnUiThread(() => _tiles.GetValueOrDefault(theme)?.RefreshName());
    }

    private static void OnUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    // ---------------- tiles ----------------

    /// <summary>Brings the sections in line with the designs. A design keeps its tile.</summary>
    private void Sync()
    {
        var themes = _designs?.ToList() ?? new List<BaseSlideTheme>();

        foreach (var gone in _watchedThemes.Except(themes).ToList())
        {
            gone.PropertyChanged -= OnThemeChanged;
            _watchedThemes.Remove(gone);
        }

        foreach (var theme in themes)
            if (_watchedThemes.Add(theme))
                theme.PropertyChanged += OnThemeChanged;

        foreach (var gone in _tiles.Keys.Except(themes).ToList()) _tiles.Remove(gone);
        // a kept tile may have missed a rename while the gallery was off screen
        foreach (var tile in _tiles.Values) tile.RefreshName();

        var wanted = ThemePickerItems.GroupOrder
            .Select(type => (Type: type, Tiles: themes.Where(t => t.Type == type).Select(TileFor).ToList()))
            .Where(group => group.Tiles.Count > 0)
            .ToList();

        var shown = Sections.Children.Cast<StackPanel>().ToList();
        if (!wanted.Select(g => g.Type).SequenceEqual(shown.Select(s => (SlideThemeType)s.Tag!))
            || !wanted.SelectMany(g => g.Tiles).SequenceEqual(shown.SelectMany(s => Row(s).Children.Cast<DesignTile>())))
        {
            foreach (var section in shown) Row(section).Children.Clear();
            Sections.Children.Clear();
            foreach (var (type, tiles) in wanted) Sections.Children.Add(Section(type, tiles));
        }

        RefreshDefaults();
    }

    private static StackPanel Row(StackPanel section) => (StackPanel)section.Children[1];

    private static StackPanel Section(SlideThemeType type, IEnumerable<DesignTile> tiles)
    {
        var title = new TextBlock { Text = ThemePickerItems.GroupTitle(type) };
        title.Classes.Add("SectionHeader");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.AddRange(tiles);
        return new StackPanel { Tag = type, Children = { title, row } };
    }

    private DesignTile TileFor(BaseSlideTheme theme)
    {
        if (_tiles.TryGetValue(theme, out var tile)) return tile;

        tile = new DesignTile(theme) { ThumbnailHeight = _thumbnailHeight };
        tile.ContextMenu = MenuFor(tile);
        tile.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            OpenDesigner(theme);
        };
        tile.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || e.Handled) return;
            e.Handled = true;
            OpenDesigner(theme);
        };
        return _tiles[theme] = tile;
    }

    private void RefreshDefaults()
    {
        if (_playlist == null) return;
        foreach (var tile in _tiles.Values) tile.RefreshDefaults(_playlist);
        InvalidateMeasure(); // the captions take height from the thumbnails
    }

    // The thumbnails are as tall as the panel leaves room for.
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsInfinity(availableSize.Height))
        {
            var captions = _tiles.Values.Select(t => t.CaptionCount).DefaultIfEmpty(0).Max();
            _thumbnailHeight = Math.Floor(Math.Clamp(availableSize.Height - ChromeHeight - captions * CaptionHeight,
                MinThumbnailHeight, MaxThumbnailHeight));
            foreach (var tile in _tiles.Values) tile.ThumbnailHeight = _thumbnailHeight;
        }

        return base.MeasureOverride(availableSize);
    }

    private void Scroller_OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.X != 0 || e.Delta.Y == 0) return; // a sideways wheel or touchpad scrolls by itself
        var end = Math.Max(0, GalleryScroller.Extent.Width - GalleryScroller.Viewport.Width);
        GalleryScroller.Offset = new Vector(Math.Clamp(GalleryScroller.Offset.X - e.Delta.Y * 60, 0, end), 0);
        e.Handled = true;
    }

    /// <summary>Scrolls a new design into view, clear of the + button.</summary>
    private void Reveal(BaseSlideTheme theme) => Dispatcher.UIThread.Post(() =>
    {
        if (!_tiles.TryGetValue(theme, out var tile)) return;
        UpdateLayout();
        tile.BringIntoView(new Rect(0, 0, tile.Bounds.Width + Sections.Margin.Right, tile.Bounds.Height));
    }, DispatcherPriority.Background);

    // ---------------- actions ----------------

    private ContextMenu MenuFor(DesignTile tile)
    {
        var theme = tile.Design;

        var moveTo = Item("Move to", MaterialIconKind.SwapHorizontal);
        var types = new[]
        {
            (SlideThemeType.General, "General"),
            (SlideThemeType.SongTheme, "Song Theme"),
            (SlideThemeType.ScriptureTheme, "Scripture Theme"),
        }.Select(t =>
        {
            var item = Item(t.Item2, MaterialIconKind.RadioboxBlank, vm => new DesignActions(vm.Playlist).MoveTo(theme, t.Item1));
            item.Tag = t.Item1;
            return item;
        }).ToList();
        foreach (var item in types) moveTo.Items.Add(item);

        var menu = new ContextMenu
        {
            Items =
            {
                Item("Open in designer", MaterialIconKind.OpenInNew, _ => OpenDesigner(theme)),
                Item("Export", MaterialIconKind.ContentSave, _ => Export(theme)),
                Item("Duplicate", MaterialIconKind.ContentCopy,
                    vm => Reveal(new DesignActions(vm.Playlist).Duplicate(theme))),
                Item("Remove", MaterialIconKind.Times, vm =>
                {
                    if (new DesignActions(vm.Playlist).Remove(theme) is { } refusal)
                        MessageBus.Current.SendMessage(new MessageWindowViewModel { Title = refusal });
                }),
                moveTo,
                SetDefaultItem("Set as default for Songs", theme, DefaultThemeKind.Song),
                SetDefaultItem("Set as default for Songs (motion bg)", theme, DefaultThemeKind.SongMotionBackground),
                SetDefaultItem("Set as default for Scripture", theme, DefaultThemeKind.Scripture),
            },
        };
        menu.Opening += (_, _) =>
        {
            foreach (var item in types)
            {
                var current = (SlideThemeType)item.Tag! == theme.Type;
                item.IsEnabled = !current;
                item.Icon = Icon(current ? MaterialIconKind.RadioboxMarked : MaterialIconKind.RadioboxBlank);
            }
        };
        return menu;
    }

    private MenuItem SetDefaultItem(string header, BaseSlideTheme theme, DefaultThemeKind kind) =>
        Item(header, MaterialIconKind.Star, vm => new DesignActions(vm.Playlist).SetDefault(theme, kind));

    private MenuItem Item(string header, MaterialIconKind icon, Action<MainViewModel>? click = null)
    {
        var item = new MenuItem { Header = header, Icon = Icon(icon) };
        if (click != null)
            item.Click += (_, _) =>
            {
                if (DataContext is MainViewModel vm) click(vm);
            };
        return item;
    }

    private static MaterialIcon Icon(MaterialIconKind kind) =>
        new() { Kind = kind, Foreground = Brush.Parse("#888888") };

    private void AddDesign_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is MenuItem { Tag: string tag } &&
            Enum.TryParse<SlideThemeType>(tag, out var type))
            Reveal(new DesignActions(vm.Playlist).Add(type));
    }

    private async void Import_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || TopLevel.GetTopLevel(this) is not { } topLevel) return;
        if (await DesignActions.PickImportAsync(topLevel) is not { } theme) return;

        new DesignActions(vm.Playlist).AddImported(theme);
        Reveal(theme);
    }

    private async void Export(BaseSlideTheme theme)
    {
        if (TopLevel.GetTopLevel(this) is { } topLevel) await DesignActions.ExportAsync(topLevel, theme);
    }

    private void OpenDesigner(BaseSlideTheme theme)
    {
        if (DataContext is not MainViewModel vm) return;
        var window = new SlideDesignerWindow { DataContext = vm };
        window.Show();
        window.ShowTheme(theme);
        OpenedDesigner = window;
    }
}

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.UiTests.Support;
using HandsLiftedApp.Views.Designer;
using HandsLiftedApp.Views.Editor;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

/// <summary>The "Designer" panel at the bottom of the main window: a gallery of designs.</summary>
[TestClass]
public class DesignerPanelUiTests
{
    private static BaseSlideTheme Theme(string name, SlideThemeType type) =>
        new() { Name = name, Type = type, FontFamilyAsText = "Arial", FontSize = 90 };

    private static (MainWindow Main, DesignGallery Gallery) OpenPanel(params BaseSlideTheme[] themes)
    {
        var main = UiTestHelpers.OpenMainWindow(1536, 912);
        var vm = Globals.Instance.MainViewModel;
        vm.Playlist.Designs.Clear();
        foreach (var theme in themes) vm.Playlist.Designs.Add(theme);
        vm.Playlist.UndoStack.Clear();
        UiTestHelpers.Settle();

        var toggle = main.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "DesignerToggleButton");
        main.Click(toggle);
        var gallery = main.GetVisualDescendants().OfType<DesignerView>().Single()
            .GetVisualDescendants().OfType<DesignGallery>().Single();
        Assert.IsTrue(gallery.IsEffectivelyVisible);
        return (main, gallery);
    }

    private static string[] Headers(DesignGallery gallery) => gallery.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.Classes.Contains("SectionHeader")).Select(t => t.Text!).ToArray();

    private static DesignTile[] Tiles(DesignGallery gallery) =>
        gallery.GetVisualDescendants().OfType<DesignTile>().ToArray();

    private static DesignTile Tile(DesignGallery gallery, BaseSlideTheme theme) =>
        Tiles(gallery).Single(t => ReferenceEquals(t.Design, theme));

    private static string[] Texts(Control control) => control.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible).Select(t => t.Text!).ToArray();

    private static TextBlock Name(DesignTile tile, string name) =>
        tile.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == name);

    private static Rect BoundsIn(Control control, Visual root) =>
        new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);

    [TestMethod]
    public Task Gallery_ShowsSectionsInOrder_EmptyOnesHidden() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var second = Theme("A very long design name that cannot possibly fit under one thumbnail", SlideThemeType.SongTheme);
        var general = Theme("Plain", SlideThemeType.General);
        var (main, gallery) = OpenPanel(song, general, second);
        Globals.Instance.AppPreferences.DefaultSongThemeId = song.Id;
        UiTestHelpers.Settle();

        CollectionAssert.AreEqual(new[] { "General", "Song Themes" }, Headers(gallery));
        var tiles = Tiles(gallery);
        CollectionAssert.AreEqual(new[] { general, song, second }, tiles.Select(t => t.Design).ToArray());

        var scroller = gallery.FindControl<ScrollViewer>("GalleryScroller")!;
        var left = BoundsIn(tiles[0], scroller).X;
        Assert.IsTrue(left >= 0 && left <= 24, $"first tile at {left}");
        Assert.AreEqual(1, tiles.Select(t => BoundsIn(t, scroller).Y).Distinct().Count(), "one row");
        foreach (var tile in tiles)
        {
            Assert.IsTrue(BoundsIn(tile, scroller).Bottom <= scroller.Bounds.Height, "the tile is cut off");
            var picture = tile.GetVisualDescendants().OfType<ThemePreviewImage>().Single();
            Assert.IsNotNull(picture.Source);
            Assert.IsTrue(picture.Bounds.Height >= 72 && picture.Bounds.Height <= 180, $"thumbnail {picture.Bounds.Size}");
        }

        CollectionAssert.Contains(Texts(Tile(gallery, song)), "default (songs)");
        CollectionAssert.DoesNotContain(Texts(Tile(gallery, second)), "default (songs)");
        Assert.IsTrue(Tile(gallery, song).GetVisualDescendants().OfType<ThemePreviewImage>().Single().IsDefault);
        Assert.AreEqual(second.Name, ToolTip.GetTip(Name(Tile(gallery, second), second.Name)));
        Assert.IsNull(ToolTip.GetTip(Tile(gallery, second)), "a tooltip over the tile could cover the hover preview");
        main.Screenshot("design-gallery");
        main.Close();
    });

    [TestMethod]
    public Task Gallery_HasNoUndoButtons() => HeadlessSession.Run(() =>
    {
        var (main, gallery) = OpenPanel(Theme("Worship", SlideThemeType.SongTheme));
        var view = main.GetVisualDescendants().OfType<DesignerView>().Single();
        Assert.IsFalse(view.GetVisualDescendants().OfType<SlideThemeDesigner>().Any());
        var tips = gallery.GetVisualDescendants().OfType<Button>()
            .Select(b => $"{b.Name} {ToolTip.GetTip(b)}").ToList();
        Assert.IsFalse(tips.Any(t => t.Contains("Undo") || t.Contains("Redo")), string.Join(", ", tips));
        main.Close();
    });

    [TestMethod]
    public Task Fab_AddsAScriptureDesign_AndScrollsItIntoView() => HeadlessSession.Run(() =>
    {
        var themes = Enumerable.Range(1, 10).Select(i => Theme($"Reading {i}", SlideThemeType.ScriptureTheme)).ToArray();
        var (main, gallery) = OpenPanel(themes);
        var stack = Globals.Instance.MainViewModel.Playlist.UndoStack;
        Assert.IsFalse(stack.CanUndo);

        var add = gallery.FindControl<Button>("AddDesignButton")!;
        var scroller = gallery.FindControl<ScrollViewer>("GalleryScroller")!;
        var corner = BoundsIn(add, gallery);
        Assert.IsTrue(corner.Right > gallery.Bounds.Width - 30 && corner.Bottom > gallery.Bounds.Height - 30, $"{corner}");
        main.Click(add);
        add.FindFlyoutMenuItem("Scripture design")!.ClickInPopup();
        UiTestHelpers.Settle();

        var designs = Globals.Instance.MainViewModel.Playlist.Designs;
        Assert.AreEqual(11, designs.Count);
        var added = designs[10];
        Assert.AreEqual(SlideThemeType.ScriptureTheme, added.Type);
        var bounds = BoundsIn(Tile(gallery, added), scroller);
        Assert.IsTrue(scroller.Offset.X > 0);
        Assert.IsTrue(bounds.X >= 0 && bounds.Right <= BoundsIn(add, scroller).X, $"tile {bounds} is not in view");
        Assert.IsTrue(stack.CanUndo);

        stack.Undo();
        UiTestHelpers.Settle();
        Assert.AreEqual(10, Tiles(gallery).Length);
        main.Close();
    });

    [TestMethod]
    public Task Gallery_WheelScrollsSideways() => HeadlessSession.Run(() =>
    {
        var themes = Enumerable.Range(1, 12).Select(i => Theme($"Reading {i}", SlideThemeType.ScriptureTheme)).ToArray();
        var (main, gallery) = OpenPanel(themes);
        var scroller = gallery.FindControl<ScrollViewer>("GalleryScroller")!;
        main.MouseWheel(scroller.CentreIn(main), new Vector(0, -1));
        UiTestHelpers.Settle();
        Assert.IsTrue(scroller.Offset.X > 0, "not scrolled");
        main.MouseWheel(scroller.CentreIn(main), new Vector(0, 1));
        UiTestHelpers.Settle();
        Assert.AreEqual(0, scroller.Offset.X);
        main.Close();
    });

    [TestMethod]
    public Task Gallery_FollowsRenameAndTypeChange() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var other = Theme("Other", SlideThemeType.SongTheme);
        var (main, gallery) = OpenPanel(song, other);

        song.Name = "Renamed";
        UiTestHelpers.Settle();
        CollectionAssert.Contains(Texts(Tile(gallery, song)), "Renamed");

        song.Type = SlideThemeType.General;
        UiTestHelpers.Settle();
        CollectionAssert.AreEqual(new[] { "General", "Song Themes" }, Headers(gallery));
        CollectionAssert.AreEqual(new[] { song, other }, Tiles(gallery).Select(t => t.Design).ToArray());

        other.Type = SlideThemeType.General;
        UiTestHelpers.Settle();
        CollectionAssert.AreEqual(new[] { "General" }, Headers(gallery));

        main.Close();
    });

    // MainWindow only closes after asking, so the gallery gets a window of its own here
    [TestMethod]
    public Task ClosingItsWindow_StopsFollowingTheThemes() => HeadlessSession.Run(() =>
    {
        var main = UiTestHelpers.OpenMainWindow();
        var vm = Globals.Instance.MainViewModel;
        var song = Theme("Worship", SlideThemeType.SongTheme);
        vm.Playlist.Designs.Clear();
        vm.Playlist.Designs.Add(song);
        var gallery = new DesignGallery();
        var window = new Window { Content = gallery, DataContext = vm, Width = 600, Height = 260 };
        window.Show();
        UiTestHelpers.Settle();
        var sections = gallery.FindControl<StackPanel>("Sections")!.Children;
        Assert.AreEqual(SlideThemeType.SongTheme, sections.Single().Tag);

        window.Close();
        song.Type = SlideThemeType.General;
        vm.Playlist.Designs.Add(Theme("Reading", SlideThemeType.ScriptureTheme));
        UiTestHelpers.Settle();

        Assert.AreEqual(SlideThemeType.SongTheme, sections.Single().Tag);
        main.Close();
    });

    // another tab of the panel is shown while the design is renamed in the designer window. A tab switch takes the
    // gallery off screen but keeps its DataContext, so its tiles are kept
    [TestMethod]
    public Task Reattached_ShowsNamesChangedMeanwhile() => HeadlessSession.Run(() =>
    {
        var main = UiTestHelpers.OpenMainWindow();
        var vm = Globals.Instance.MainViewModel;
        var song = Theme("Worship", SlideThemeType.SongTheme);
        vm.Playlist.Designs.Clear();
        vm.Playlist.Designs.Add(song);
        var gallery = new DesignGallery();
        var tabs = new TabControl
        {
            Items = { new TabItem { Header = "Design", Content = gallery }, new TabItem { Header = "Logo" } },
        };
        var window = new Window { Content = tabs, DataContext = vm, Width = 600, Height = 260 };
        window.Show();
        UiTestHelpers.Settle();
        var before = Tile(gallery, song);

        tabs.SelectedIndex = 1;
        window.UpdateLayout();
        UiTestHelpers.Settle();
        Assert.IsNull(gallery.GetVisualParent(), "still on screen");
        song.Name = "Renamed";
        tabs.SelectedIndex = 0;
        window.UpdateLayout();
        UiTestHelpers.Settle();

        var tile = Tile(gallery, song);
        Assert.AreSame(before, tile, "the tile is reused");
        CollectionAssert.Contains(Texts(tile), "Renamed");
        Assert.AreEqual("Renamed", ToolTip.GetTip(Name(tile, "Renamed")));
        window.Close();
        main.Close();
    });

    [TestMethod]
    public async Task DoubleClick_OpensDesignerOnThatDesign()
    {
        await HeadlessSession.Run(async () =>
        {
            var song = Theme("Worship", SlideThemeType.SongTheme);
            var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
            var (main, gallery) = OpenPanel(song, scripture);

            main.Click(Tile(gallery, scripture));
            Assert.IsNull(gallery.OpenedDesigner, "a single click opens nothing");
            main.Click(Tile(gallery, scripture));
            var window = AssertDesignerOn(gallery, scripture, "scriptureDesignsListBox");
            Assert.IsNull(scripture.LayoutsXml);

            // the slide follows the window's size (it is maximized after the editor's first layout)
            var zoomed = window.GetVisualDescendants().OfType<CustomSlideEditor>().Single();
            Assert.IsTrue(zoomed.Bounds.Width > 700 && zoomed.Bounds.Height > 600, $"editor {zoomed.Bounds.Size}");
            var canvas = zoomed.FindControl<CustomSlideDesigner>("VisualEditor")!;
            var zoom = canvas.ZoomPercent;
            window.WindowState = WindowState.Normal;
            window.Width = 1900;
            window.Height = 1100;
            var clock = Stopwatch.StartNew();
            while (canvas.ZoomPercent <= zoom * 1.3)
            {
                Assert.IsTrue(clock.ElapsedMilliseconds < 10000,
                    $"the slide was not refitted (zoom {canvas.ZoomPercent} of {zoom})");
                await Task.Delay(20);
                UiTestHelpers.Settle();
            }

            window.Close();
            main.Close();
        });
    }

    [TestMethod]
    public Task Enter_OnAFocusedTile_OpensTheDesigner() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var (main, gallery) = OpenPanel(Theme("Plain", SlideThemeType.General), song);

        Assert.IsTrue(Tile(gallery, song).Focus());
        main.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        UiTestHelpers.Settle();

        AssertDesignerOn(gallery, song, "songDesignsListBox").Close();
        main.Close();
    });

    private static SlideDesignerWindow AssertDesignerOn(DesignGallery gallery, BaseSlideTheme theme, string list)
    {
        UiTestHelpers.Settle();
        var window = gallery.OpenedDesigner;
        Assert.IsNotNull(window, "no designer window");
        Assert.IsTrue(window.IsVisible);
        Assert.AreEqual(WindowState.Maximized, window.WindowState);
        var designer = window.GetVisualDescendants().OfType<SlideThemeDesigner>().Single();
        Assert.AreSame(theme, designer.FindControl<ListBox>(list)!.SelectedItem);
        Assert.IsTrue(designer.FindControl<CustomSlideEditor>("LayoutEditor")!.IsEffectivelyVisible);
        return window;
    }

    [TestMethod]
    public Task ContextMenu_Remove_RefusesADefault() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var other = Theme("Other", SlideThemeType.SongTheme);
        var (main, gallery) = OpenPanel(song, other);
        Globals.Instance.AppPreferences.DefaultSongThemeId = song.Id;
        var messages = new List<string>();
        using var subscription = MessageBus.Current.Listen<MessageWindowViewModel>()
            .Subscribe(m => messages.Add(m.Title));

        var menu = Open(main, Tile(gallery, song));
        CollectionAssert.AreEqual(
            new[] { "Open in designer", "Export", "Duplicate", "Remove", "Set as default for Songs",
                "Set as default for Songs (motion bg)", "Set as default for Scripture" },
            menu.Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray());
        Item(menu, "Remove").ClickInPopup();

        CollectionAssert.AreEqual(new[] { "Cannot remove a theme that is set as a default" }, messages);
        CollectionAssert.AreEqual(new[] { song, other }, Globals.Instance.MainViewModel.Playlist.Designs.ToArray());
        Assert.IsFalse(Globals.Instance.MainViewModel.Playlist.UndoStack.CanUndo);
        main.Close();
    });

    [TestMethod]
    public Task ContextMenu_SetsDefault_Duplicates_AndRemoves() => HeadlessSession.Run(() =>
    {
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var other = Theme("Other", SlideThemeType.SongTheme);
        var (main, gallery) = OpenPanel(song, other);
        var designs = Globals.Instance.MainViewModel.Playlist.Designs;

        Item(Open(main, Tile(gallery, other)), "Set as default for Songs").ClickInPopup();
        CollectionAssert.Contains(Texts(Tile(gallery, other)), "default (songs)");

        Item(Open(main, Tile(gallery, song)), "Duplicate").ClickInPopup();
        var cancelled = main.OwnedWindows.OfType<DuplicateDesignDialog>().Single();
        Assert.IsTrue(cancelled.FindControl<RadioButton>("SongChoice")!.IsChecked, "the source's type is preselected");
        cancelled.Click(cancelled.FindControl<Button>("CancelButton")!);
        UiTestHelpers.Settle();
        Assert.AreEqual(2, designs.Count, "cancel added a theme");

        Item(Open(main, Tile(gallery, song)), "Duplicate").ClickInPopup();
        var dialog = main.OwnedWindows.OfType<DuplicateDesignDialog>().Single();
        dialog.Click(dialog.FindControl<RadioButton>("ScriptureChoice")!);
        UiTestHelpers.Settle();
        dialog.Screenshot("duplicate-design-dialog");
        dialog.Click(dialog.FindControl<Button>("ConfirmButton")!);
        UiTestHelpers.Settle();
        Assert.AreEqual(SlideThemeType.ScriptureTheme, designs[2].Type);
        CollectionAssert.AreEqual(new[] { "Worship", "Other", "Worship (Copy)" },
            Tiles(gallery).Select(t => t.Design.Name).ToArray());

        Item(Open(main, Tile(gallery, song)), "Remove").ClickInPopup();
        CollectionAssert.AreEqual(new[] { other, designs[1] }, Tiles(gallery).Select(t => t.Design).ToArray());
        main.Close();
    });

    [TestMethod]
    public Task ContextMenu_OffersOnlyTheDefaultsTheThemeTypeCanBe() => HeadlessSession.Run(() =>
    {
        var general = Theme("Plain", SlideThemeType.General);
        var song = Theme("Worship", SlideThemeType.SongTheme);
        var scripture = Theme("Reading", SlideThemeType.ScriptureTheme);
        var (main, gallery) = OpenPanel(general, song, scripture);
        const string songs = "Set as default for Songs";
        const string motion = "Set as default for Songs (motion bg)";
        const string readings = "Set as default for Scripture";

        foreach (var (theme, offered) in new[]
                 {
                     (general, new[] { songs, motion, readings }),
                     (song, new[] { songs, motion }),
                     (scripture, new[] { readings }),
                 })
        {
            var menu = Open(main, Tile(gallery, theme));
            CollectionAssert.AreEqual(offered, menu.Items.OfType<MenuItem>()
                .Where(i => i.IsVisible && ((string)i.Header!).StartsWith("Set as default"))
                .Select(i => (string)i.Header!).ToArray(), theme.Name);
            menu.Close();
            UiTestHelpers.Settle();
        }

        main.Close();
    });

    private static ContextMenu Open(MainWindow main, DesignTile tile)
    {
        main.RightClick(tile);
        var menu = tile.ContextMenu!;
        Assert.IsTrue(menu.IsOpen, "no context menu");
        return menu;
    }

    private static MenuItem Item(ContextMenu menu, string header) =>
        menu.Items.OfType<MenuItem>().Single(i => (string)i.Header! == header);

    [TestMethod]
    public Task Panel_KeepsTheLogoAndCaptionsTabs() => HeadlessSession.Run(() =>
    {
        var (main, _) = OpenPanel(Theme("Worship", SlideThemeType.SongTheme));
        var tabs = main.GetVisualDescendants().OfType<DesignerView>().Single()
            .GetVisualDescendants().OfType<TabControl>().First();
        CollectionAssert.AreEqual(new[] { "Design", "Logo", "Captions" },
            tabs.Items.Cast<TabItem>().Select(t => ((TextBlock)t.Header!).Text).ToArray());
        main.Close();
    });
}

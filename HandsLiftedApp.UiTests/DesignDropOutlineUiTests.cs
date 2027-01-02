using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Controls.Navigation;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>Dragging a design from the gallery, and dropping it on a row of the playlist outline.</summary>
[TestClass]
public class DesignDropOutlineUiTests
{
    private sealed record Setup(MainWindow Window, MainViewModel Vm, BaseSlideTheme Theme, SongItemInstance Song,
        MediaGroupItemInstance Group);

    // the rows, in order: song, group, section heading
    private static Setup Open()
    {
        DesignDropOverlay.ClearAll();
        var window = UiTestHelpers.OpenMainWindow(1536, 912);
        var vm = (MainViewModel)window.DataContext!;

        var layout = new CustomSlide();
        layout.SlideElements.Add(new TextElement
            { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 });
        var theme = new BaseSlideTheme { Name = "Blue", Type = SlideThemeType.General };
        theme.SetLayouts(layout, null, null, null, null);
        vm.Playlist.Designs.Clear();
        vm.Playlist.Designs.Add(theme);

        var dir = Path.Combine(HeadlessSession.DataDir, "DesignDropOutline", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var librarySong = new SongItem { Title = "A song" };
        Globals.Instance.SongLibraryIndex.Register(librarySong, Path.Combine(dir, "song.xml"), dir);
        var song = new SongItemInstance(vm.Playlist) { SongId = librarySong.UUID };
        vm.Playlist.Items.Add(song);

        var group = new MediaGroupItemInstance(vm.Playlist) { Title = "Notices" };
        for (var i = 0; i < 2; i++)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement
                { Text = "text " + i, X = 10, Y = 20, Width = 400, Height = 200, FontSize = 40 });
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        vm.Playlist.Items.Add(group);
        group.GenerateSlides();
        vm.Playlist.Items.Add(new SectionHeadingItem { Title = "Heading" });
        UiTestHelpers.Settle();
        vm.Playlist.UndoStack.Clear();
        return new Setup(window, vm, theme, song, group);
    }

    private static PlaylistOutlineView Outline(Window window) =>
        window.GetVisualDescendants().OfType<PlaylistOutlineView>().First();

    private static ListBoxItem Row(Window window, int index) =>
        (ListBoxItem)Outline(window).GetVisualDescendants().OfType<ListBox>().First().ContainerFromIndex(index)!;

    /// <summary>What a real drag is over: something inside the row.</summary>
    private static Control In(ListBoxItem row) =>
        row.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible);

    private static DragEventArgs Drag(RoutedEvent<DragEventArgs> routedEvent, Control target, Guid themeId,
        Point? at = null)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DesignDragData.Format, new DesignDragData(themeId)));
        var args = new DragEventArgs(routedEvent, data, target, at ?? new Point(5, 5), KeyModifiers.None)
            { DragEffects = DragDropEffects.Copy };
        target.RaiseEvent(args);
        UiTestHelpers.Settle();
        return args;
    }

    /// <summary>Everything drawn over the outline: design overlays and insert lines alike.</summary>
    private static Control[] Adorners(Window window)
    {
        var layers = Outline(window).GetVisualDescendants().OfType<ListBoxItem>()
            .Select(r => AdornerLayer.GetAdornerLayer(r)).OfType<AdornerLayer>().Distinct();
        return layers.SelectMany(l => l.Children).ToArray();
    }

    private static TextElement Body(MediaGroupItemInstance group, int index) =>
        ((MediaGroupItem.SlideItem)group.Items[index]).SlideData.SlideElements.OfType<TextElement>().Single();

    private static void AssertRefused(Window window, DragEventArgs args, string what)
    {
        Assert.AreEqual(DragDropEffects.None, args.DragEffects, what);
        Assert.AreEqual(0, DesignDropOverlay.Texts.Count, what);
        Assert.AreEqual(0, Adorners(window).Length, what);
    }

    [TestMethod]
    public Task DragOverSongRow_ShowsLinkText() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var row = Row(s.Window, 0);

        var over = Drag(DragDrop.DragOverEvent, In(row), s.Theme.Id);
        Drag(DragDrop.DragOverEvent, In(row), s.Theme.Id);

        Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
        CollectionAssert.AreEqual(new[] { "Link \"Blue\" to song" }, DesignDropOverlay.Texts.ToArray());
        var overlay = Adorners(s.Window).Single();
        Assert.IsFalse(overlay.IsHitTestVisible, "the overlay takes the pointer");
        var label = overlay.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.IsTrue(label.Bounds.Width >= label.DesiredSize.Width - 0.5 && label.Bounds.Width > 0,
            "the label is cut off");
        var at = label.TranslatePoint(default, s.Window)!.Value;
        Assert.IsTrue(at.X >= 0, $"the label starts off screen at {at.X}");
        var rowMiddle = row.TranslatePoint(new Point(0, row.Bounds.Height / 2), s.Window)!.Value.Y;
        Assert.AreEqual(rowMiddle, at.Y + label.Bounds.Height / 2, 2, "the label is not in the middle of the row");
        s.Window.Screenshot("design-drop-outline");
        DesignDropOverlay.ClearAll();
        s.Window.Close();
    });

    [TestMethod]
    public Task DragToAnotherRow_MovesTheOverlay_AndDragLeaveRemovesIt() => HeadlessSession.Run(() =>
    {
        var s = Open();
        Drag(DragDrop.DragOverEvent, In(Row(s.Window, 0)), s.Theme.Id);

        // Avalonia raises DragEnter, not DragOver, when the pointer reaches a new control
        var enter = Drag(DragDrop.DragEnterEvent, In(Row(s.Window, 1)), s.Theme.Id);

        Assert.AreEqual(DragDropEffects.Copy, enter.DragEffects);
        CollectionAssert.AreEqual(new[] { "Apply \"Blue\" to 2 slides" }, DesignDropOverlay.Texts.ToArray());
        Assert.AreEqual(1, Adorners(s.Window).Length);

        Drag(DragDrop.DragLeaveEvent, In(Row(s.Window, 1)), s.Theme.Id);

        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.AreEqual(0, Adorners(s.Window).Length);
        s.Window.Close();
    });

    [TestMethod]
    public Task DropOnSongRow_LinksAndInsertsNothing() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var row = Row(s.Window, 0);
        var was = s.Song.Design;

        Drag(DragDrop.DragOverEvent, In(row), s.Theme.Id);
        Drag(DragDrop.DropEvent, In(row), s.Theme.Id);

        Assert.AreEqual(s.Theme.Id, s.Song.Design);
        Assert.AreEqual(3, s.Vm.Playlist.Items.Count);
        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.AreEqual(0, Adorners(s.Window).Length);
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        Assert.AreEqual(was, s.Song.Design);
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        s.Window.Close();
    });

    [TestMethod]
    public Task DropOnGroupRow_AppliesToAllSlides() => HeadlessSession.Run(() =>
    {
        var s = Open();

        Drag(DragDrop.DropEvent, In(Row(s.Window, 1)), s.Theme.Id);

        Assert.AreEqual(3, s.Vm.Playlist.Items.Count);
        Assert.AreEqual(72, Body(s.Group, 0).FontSize);
        Assert.AreEqual(72, Body(s.Group, 1).FontSize);
        Assert.IsTrue(s.Vm.Playlist.UndoStack.Undo());
        Assert.AreEqual(40, Body(s.Group, 0).FontSize);
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo, "one step");
        s.Window.Close();
    });

    [TestMethod]
    public Task DragOverHeadingOrBelowLastRow_IsRefused() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var outline = Outline(s.Window);
        var below = new Point(outline.Bounds.Width / 2, outline.Bounds.Height - 5);
        var heading = In(Row(s.Window, 2));

        // from an accepted row, so there is an overlay to take away
        Drag(DragDrop.DragOverEvent, In(Row(s.Window, 0)), s.Theme.Id);
        AssertRefused(s.Window, Drag(DragDrop.DragOverEvent, heading, s.Theme.Id), "heading");

        Drag(DragDrop.DragOverEvent, In(Row(s.Window, 0)), s.Theme.Id);
        AssertRefused(s.Window, Drag(DragDrop.DragOverEvent, outline, s.Theme.Id, below), "below the last row");

        Drag(DragDrop.DropEvent, heading, s.Theme.Id);
        Drag(DragDrop.DropEvent, outline, s.Theme.Id, below);

        Assert.AreEqual(3, s.Vm.Playlist.Items.Count);
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo);
        s.Window.Close();
    });

    [TestMethod]
    public Task UnknownThemeId_IsRefused() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var row = In(Row(s.Window, 0));
        var was = s.Song.Design;

        AssertRefused(s.Window, Drag(DragDrop.DragOverEvent, row, Guid.NewGuid()), "unknown");

        // removed while it was being dragged
        Drag(DragDrop.DragOverEvent, row, s.Theme.Id);
        s.Vm.Playlist.Designs.Remove(s.Theme);
        UiTestHelpers.Settle();
        Drag(DragDrop.DropEvent, row, s.Theme.Id);

        Assert.AreEqual(was, s.Song.Design);
        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.AreEqual(3, s.Vm.Playlist.Items.Count);
        Assert.IsFalse(s.Vm.Playlist.UndoStack.CanUndo);
        s.Window.Close();
    });

    [TestMethod]
    public Task ClearAll_LeavesNoOverlay() => HeadlessSession.Run(() =>
    {
        var s = Open();
        DesignDropOverlay.Show(Row(s.Window, 0), "one");
        DesignDropOverlay.Show(Row(s.Window, 1), "two");
        DesignDropOverlay.Show(Row(s.Window, 1), "three");
        UiTestHelpers.Settle();
        CollectionAssert.AreEquivalent(new[] { "one", "three" }, DesignDropOverlay.Texts.ToArray());
        Assert.AreEqual(2, Adorners(s.Window).Length);

        DesignDropOverlay.ClearAll();

        Assert.AreEqual(0, DesignDropOverlay.Texts.Count);
        Assert.AreEqual(0, Adorners(s.Window).Length);
        s.Window.Close();
    });

    [TestMethod]
    public Task AddItemButton_IgnoresADesign() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var button = s.Window.GetVisualDescendants().OfType<AddItemButton>().First(b => b.IsEffectivelyVisible);
        var background = button.Background;

        var over = Drag(DragDrop.DragOverEvent, button, s.Theme.Id);

        Assert.AreEqual(DragDropEffects.None, over.DragEffects);
        Assert.AreSame(background, button.Background, "the button was highlighted");
        s.Window.Close();
    });

    // the live output takes dropped files and text: a design released on it must not blank it
    [TestMethod]
    public Task LivePane_IgnoresADesign() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var target = s.Window.GetVisualDescendants().OfType<LivePane>().Single()
            .GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "DragTarget");
        var state = s.Vm.Playlist.PresentationState;
        var quickShow = new LogoSlide();
        s.Vm.Playlist.QuickShowItem = quickShow;

        Assert.AreEqual(DragDropEffects.None, Drag(DragDrop.DragEnterEvent, target, s.Theme.Id).DragEffects);
        Assert.AreEqual(DragDropEffects.None, Drag(DragDrop.DragOverEvent, target, s.Theme.Id).DragEffects);
        var drop = Drag(DragDrop.DropEvent, target, s.Theme.Id);

        Assert.AreEqual(DragDropEffects.None, drop.DragEffects);
        Assert.AreEqual(state, s.Vm.Playlist.PresentationState, "the live output was switched");
        Assert.AreSame(quickShow, s.Vm.Playlist.QuickShowItem);
        s.Vm.Playlist.QuickShowItem = null;
        s.Window.Close();
    });

    // a hand that moves a little while clicking must not start a drag, which would swallow the double-click
    [TestMethod]
    public Task ClickingATileWithASmallMovement_StartsNoDrag() => HeadlessSession.Run(() =>
    {
        var s = Open();
        var window = s.Window;
        window.Click(window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(b => b.Name == "DesignerToggleButton"));
        var gallery = window.GetVisualDescendants().OfType<DesignGallery>().Single();
        var from = window.GetVisualDescendants().OfType<DesignTile>().Single(t => t.Design == s.Theme)
            .CentreIn(window);
        var moved = from + new Vector(2, 2);

        for (var i = 0; i < 2; i++)
        {
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
            UiTestHelpers.Settle();
            window.MouseUp(moved, MouseButton.Left);
            UiTestHelpers.Settle();
        }

        Assert.IsNotNull(gallery.OpenedDesigner, "the double-click did not open the designer");
        gallery.OpenedDesigner!.Close();
        window.Close();
    });

    // the whole drag, through Avalonia's own drag and drop
    [TestMethod]
    public Task DraggingATile_ToASongRow_LinksIt_AndEscapeCancels() => HeadlessSession.Run(async () =>
    {
        var s = Open();
        var window = s.Window;
        window.Click(window.GetVisualDescendants().OfType<ToggleButton>()
            .Single(b => b.Name == "DesignerToggleButton"));
        var tile = window.GetVisualDescendants().OfType<DesignTile>().Single(t => t.Design == s.Theme);
        var was = s.Song.Design;

        var from = tile.CentreIn(window);
        var to = In(Row(window, 0)).CentreIn(window);

        async Task DragToRow()
        {
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Vector(2, 2), RawInputModifiers.LeftMouseButton);
            UiTestHelpers.Settle();
            window.MouseMove(from + new Vector(0, -20), RawInputModifiers.LeftMouseButton);
            UiTestHelpers.Settle();
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseMove(to + new Vector(1, 0), RawInputModifiers.LeftMouseButton);
            await WaitFor(() => DesignDropOverlay.Texts.Count == 1, "no overlay over the row");
            CollectionAssert.AreEqual(new[] { "Link \"Blue\" to song" }, DesignDropOverlay.Texts.ToArray());
        }

        await DragToRow();
        window.KeyPress(Key.Escape, RawInputModifiers.LeftMouseButton, PhysicalKey.Escape, null);
        await WaitFor(() => DesignDropOverlay.Texts.Count == 0, "the overlay stayed after Escape");
        window.MouseUp(to, MouseButton.Left);
        UiTestHelpers.Settle();
        Assert.AreEqual(was, s.Song.Design, "cancelled");

        await DragToRow();
        window.MouseUp(to, MouseButton.Left);
        await WaitFor(() => s.Song.Design == s.Theme.Id, "not linked");
        await WaitFor(() => DesignDropOverlay.Texts.Count == 0, "the overlay stayed after the drop");
        Assert.AreEqual(3, s.Vm.Playlist.Items.Count);
        window.Close();
    });

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        UiTestHelpers.Settle();
        while (!condition())
        {
            Assert.IsTrue(clock.ElapsedMilliseconds < 10000, what);
            await Task.Delay(20);
            UiTestHelpers.Settle();
        }
    }
}

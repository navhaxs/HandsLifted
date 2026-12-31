using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Controls.Navigation;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>Dropping a dragged slide on an add-item button or on the playlist outline makes it a new group there.</summary>
[TestClass]
public class SlideExtractDropTests
{
    private static (Window Window, MainViewModel Vm, MediaGroupItemInstance Group) Open()
    {
        SlideMarks.Instance.Clear();
        var window = UiTestHelpers.OpenMainWindow();
        var vm = (MainViewModel)window.DataContext!;
        var g = new MediaGroupItemInstance(vm.Playlist) { Title = "G" };
        for (var i = 0; i < 3; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        vm.Playlist.Items.Add(g);
        g.GenerateSlides();
        vm.Playlist.UndoStack.Clear();
        UiTestHelpers.Settle();
        return (window, vm, g);
    }

    private static DragEventArgs Drag(RoutedEvent<DragEventArgs> routedEvent, Control target, Point at, Guid source,
        int slide)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(SlideDragDropCustomDataFormat.Format, new SlideDragDropCustomDataFormat
        {
            SourceItemUUID = source,
            SourceSlideIndex = slide,
            SourceSlideIndices = new[] { slide },
        }));
        var args = new DragEventArgs(routedEvent, data, target, at, KeyModifiers.None)
            { DragEffects = DragDropEffects.Copy };
        target.RaiseEvent(args);
        UiTestHelpers.Settle();
        return args;
    }

    private static AddItemButton Button(Window window, int insertIndex) =>
        window.GetVisualDescendants().OfType<AddItemButton>()
            .First(b => b.ItemInsertIndex == insertIndex && b.IsEffectivelyVisible);

    private static PlaylistOutlineView Outline(Window window) =>
        window.GetVisualDescendants().OfType<PlaylistOutlineView>().First();

    private static int Indicators(Control view) =>
        view.GetVisualDescendants().OfType<ListBoxItem>()
            .Select(c => AdornerLayer.GetAdornerLayer(c))
            .OfType<AdornerLayer>()
            .Distinct()
            .Sum(layer => layer.Children.Count);

    private static Point BelowLastEntry(PlaylistOutlineView outline) =>
        new(outline.Bounds.Width / 2, outline.Bounds.Height - 5);

    [TestMethod]
    public async Task DropOnAddItemButton_MakesNewGroupThere()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, vm, g) = Open();
            var dragged = g.Items[1];

            var button = Button(window, 1);
            var over = Drag(DragDrop.DragOverEvent, button, new Point(10, 10), g.UUID, 1);
            Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);

            Drag(DragDrop.DropEvent, button, new Point(10, 10), g.UUID, 1);

            Assert.AreEqual(2, vm.Playlist.Items.Count);
            var created = (MediaGroupItemInstance)vm.Playlist.Items[1];
            Assert.AreSame(dragged, created.Items.Single());
            Assert.AreEqual(2, g.Items.Count);
            window.Screenshot("slide-extract-button");
            window.Close();
        });
    }

    [TestMethod]
    public async Task DropBelowLastOutlineEntry_AppendsNewGroup()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, vm, g) = Open();
            vm.Playlist.Items.Add(new MediaGroupItemInstance(vm.Playlist) { Title = "Last" });
            UiTestHelpers.Settle();
            var dragged = g.Items[0];
            var outline = Outline(window);

            var over = Drag(DragDrop.DragOverEvent, outline, BelowLastEntry(outline), g.UUID, 0);
            Assert.AreEqual(DragDropEffects.Copy, over.DragEffects);
            Assert.AreEqual(1, Indicators(outline), "no insert indicator");
            window.Screenshot("slide-extract-outline-indicator");

            Drag(DragDrop.DropEvent, outline, BelowLastEntry(outline), g.UUID, 0);

            Assert.AreEqual(3, vm.Playlist.Items.Count);
            Assert.AreSame(dragged, ((MediaGroupItemInstance)vm.Playlist.Items[2]).Items.Single());
            Assert.AreEqual(0, Indicators(outline), "indicator left behind");
            window.Close();
        });
    }

    [TestMethod]
    public async Task DropOnScrolledOutline_InsertsAtThePointedGap()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, vm, g) = Open();
            for (var i = 0; i < 60; i++)
                vm.Playlist.Items.Add(new MediaGroupItemInstance(vm.Playlist) { Title = "Item " + i });
            UiTestHelpers.Settle();
            var dragged = g.Items[0];
            var outline = Outline(window);
            var scroll = outline.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(0, 600);
            UiTestHelpers.Settle();
            Assert.IsTrue(scroll.Offset.Y > 500, "the outline did not scroll");

            var list = outline.GetVisualDescendants().OfType<ListBox>().First();
            var entry = list.GetRealizedContainers()
                .First(c => c.TranslatePoint(default, outline)!.Value.Y > 100);
            var index = list.IndexFromContainer(entry);
            var upperHalf = entry.TranslatePoint(new Point(10, 3), outline)!.Value;

            Drag(DragDrop.DropEvent, outline, upperHalf, g.UUID, 0);

            Assert.AreSame(dragged, ((MediaGroupItemInstance)vm.Playlist.Items[index]).Items.Single(),
                "new group is not at index " + index);
            window.Close();
        });
    }

    [TestMethod]
    public async Task DragOverWithSongSource_IsRefusedOnBoth()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, vm, g) = Open();
            var song = new SongItemInstance(vm.Playlist);
            vm.Playlist.Items.Add(song);
            UiTestHelpers.Settle();
            var outline = Outline(window);
            var button = Button(window, 1);

            // an indicator from an allowed drag must go when a refused one moves over the same target
            Drag(DragDrop.DragOverEvent, outline, BelowLastEntry(outline), g.UUID, 0);
            var overOutline = Drag(DragDrop.DragOverEvent, outline, BelowLastEntry(outline), song.UUID, 0);
            var background = button.Background;
            var overButton = Drag(DragDrop.DragOverEvent, button, new Point(10, 10), song.UUID, 0);

            Assert.AreEqual(DragDropEffects.None, overOutline.DragEffects);
            Assert.AreEqual(DragDropEffects.None, overButton.DragEffects);
            Assert.AreEqual(0, Indicators(outline));
            Assert.AreSame(background, button.Background, "the button was highlighted");
            window.Close();
        });
    }
}

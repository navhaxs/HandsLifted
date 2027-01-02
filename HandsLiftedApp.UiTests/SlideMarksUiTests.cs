using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

/// <summary>Shift/ctrl/right clicks on a media group's slide thumbnails mark slides without navigating.</summary>
[TestClass]
public class SlideMarksUiTests
{
    private static (Window Window, MediaGroupItemInstance Group) Open()
    {
        SlideMarks.Instance.Clear();
        var window = UiTestHelpers.OpenMainWindow();
        var vm = (MainViewModel)window.DataContext!;
        var g = new MediaGroupItemInstance(vm.Playlist) { Title = "G" };
        for (var i = 0; i < 5; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        vm.Playlist.Items.Add(g);
        g.GenerateSlides();
        vm.Playlist.UndoStack.Clear();
        UiTestHelpers.Settle();
        Assert.AreEqual(5, g.Slides.Count, "test group did not generate its slides");
        return (window, g);
    }

    /// <summary>The slide list's ListBoxItems for <paramref name="g"/>, in slide order.</summary>
    private static List<ListBoxItem> Items(Window window, MediaGroupItemInstance g)
    {
        var list = window.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == g);
        return Enumerable.Range(0, g.Slides.Count).Select(i => (ListBoxItem)list.ContainerFromIndex(i)!).ToList();
    }

    private static Border Thumb(ListBoxItem item) =>
        item.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_Border");

    private static int[] MarkedClasses(List<ListBoxItem> items) =>
        items.Select((it, i) => (it, i)).Where(t => t.it.Classes.Contains("marked")).Select(t => t.i).ToArray();

    [TestMethod]
    public async Task ShiftClick_MarksRange_WithoutChangingActiveSlide()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);

            window.Click(Thumb(items[1]));
            Assert.AreEqual(1, g.SelectedSlideIndex, "plain click did not navigate");

            window.ClickWith(Thumb(items[3]), RawInputModifiers.Shift);

            Assert.AreEqual(3, SlideMarks.Instance.Count);
            Assert.AreEqual(1, g.SelectedSlideIndex, "shift-click changed the active slide");
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, MarkedClasses(items));

            window.Screenshot("slide-marks");
            window.Close();
        });
    }

    [TestMethod]
    public async Task ShiftClick_RangeChangeWithSameCount_ResyncsMarkedClasses()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[2]));
            window.ClickWith(Thumb(items[3]), RawInputModifiers.Shift);
            CollectionAssert.AreEqual(new[] { 2, 3 }, MarkedClasses(items));

            window.ClickWith(Thumb(items[1]), RawInputModifiers.Shift); // still 2 marks, different slides

            Assert.AreEqual(2, SlideMarks.Instance.Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, MarkedClasses(items));
            window.Close();
        });
    }

    [TestMethod]
    public async Task ShiftClick_OnSongSlide_StillNavigates_AndMarksNothing()
    {
        await HeadlessSession.Run(() =>
        {
            SlideMarks.Instance.Clear();
            var window = UiTestHelpers.OpenMainWindow();
            var vm = (MainViewModel)window.DataContext!;
            var data = new SongItem { Title = "Song" };
            foreach (var name in new[] { "Verse 1", "Verse 2", "Verse 3" })
            {
                data.Stanzas.Add(new SongStanza(Guid.NewGuid(), name, $"{name} line"));
                data.Arrangement.Add(data.Stanzas[^1].Id);
            }

            Globals.Instance.SongLibraryIndex.Register(data, "irrelevant.xml", "irrelevant");
            var song = new SongItemInstance(vm.Playlist) { SongId = data.UUID };
            vm.Playlist.Items.Add(song);

            // song slides are generated after a debounce
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (song.Slides.Count < 3 && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                Thread.Sleep(20);
            }

            UiTestHelpers.Settle();
            Assert.IsTrue(song.Slides.Count >= 3, $"song generated {song.Slides.Count} slides");
            var list = window.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == song);
            var items = Enumerable.Range(0, song.Slides.Count).Select(i => (ListBoxItem)list.ContainerFromIndex(i)!).ToList();

            window.Click(Thumb(items[0]));
            Assert.AreEqual(0, song.SelectedSlideIndex, "plain click did not navigate");

            window.ClickWith(Thumb(items[2]), RawInputModifiers.Shift);

            Assert.AreEqual(2, song.SelectedSlideIndex, "shift-click on a song slide must still navigate");
            Assert.AreEqual(0, SlideMarks.Instance.Count, "song slides are never marked");
            Assert.AreEqual(0, MarkedClasses(items).Length);
            window.Close();
        });
    }

    [TestMethod]
    public async Task CtrlClick_Toggles_NoNavigation()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            Assert.AreEqual(0, g.SelectedSlideIndex);

            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[4]), RawInputModifiers.Control);

            Assert.AreEqual(0, g.SelectedSlideIndex, "ctrl-click changed the active slide");
            Assert.AreEqual(2, SlideMarks.Instance.Count);
            CollectionAssert.AreEqual(new[] { 2, 4 }, MarkedClasses(items));

            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);

            Assert.AreEqual(0, g.SelectedSlideIndex);
            Assert.AreEqual(1, SlideMarks.Instance.Count);
            CollectionAssert.AreEqual(new[] { 4 }, MarkedClasses(items));
            window.Close();
        });
    }

    [TestMethod]
    public async Task PlainClick_NavigatesAndClearsMarks()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);
            Assert.AreEqual(2, SlideMarks.Instance.Count);

            window.Click(Thumb(items[4]));

            Assert.AreEqual(4, g.SelectedSlideIndex);
            Assert.AreEqual(0, SlideMarks.Instance.Count);
            Assert.AreEqual(0, MarkedClasses(items).Length);
            window.Close();
        });
    }

    [TestMethod]
    public async Task RightClick_OnUnmarkedSlide_ClearsMarks_AndDoesNotNavigate()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);
            Assert.AreEqual(2, SlideMarks.Instance.Count);

            // Right-click a marked slide: marks stay (the context menu acts on them), no navigation.
            window.RightClick(Thumb(items[1]));
            Assert.AreEqual(2, SlideMarks.Instance.Count, "right-click on a marked slide cleared the marks");
            Assert.AreEqual(0, g.SelectedSlideIndex, "right-click navigated");

            // Right-click an unmarked slide: marks clear, still no navigation.
            window.RightClick(Thumb(items[4]));
            Assert.AreEqual(0, SlideMarks.Instance.Count);
            Assert.AreEqual(0, MarkedClasses(items).Length);
            Assert.AreEqual(0, g.SelectedSlideIndex, "right-click navigated");
            window.Close();
        });
    }

    private static MenuItem[] MenuItems(ListBoxItem item) => item.ContextMenu!.Items.OfType<MenuItem>().ToArray();

    private static string HeaderOf(MenuItem m) => m.Header?.ToString() ?? "";

    [TestMethod]
    public async Task ContextMenu_OnMarkedSlide_ShowsCountHeader_AndDeletes()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[3]), RawInputModifiers.Control);
            Assert.AreEqual(3, SlideMarks.Instance.Count);

            // Right-click a marked slide (the menu then acts on all marks), and open its menu.
            window.RightClick(Thumb(items[2]));
            var menu = items[2].ContextMenu!;
            menu.Open(items[2]);
            UiTestHelpers.Settle();

            var all = MenuItems(items[2]);
            var delete = all.FirstOrDefault(m => HeaderOf(m) == "Delete 3 slides");
            Assert.IsNotNull(delete, "headers: " + string.Join(" | ", all.Select(HeaderOf)));
            Assert.IsTrue(delete!.IsVisible, "the slide Delete item is hidden");
            Assert.AreEqual("Duplicate 3 slides", all.Where(m => m.IsVisible).Select(HeaderOf).FirstOrDefault(h => h.StartsWith("Duplicate")));
            Assert.IsFalse(all.First(m => HeaderOf(m) == "Edit...").IsVisible, "Edit... must hide with several slides marked");
            Assert.IsFalse(all.First(m => HeaderOf(m) == "Change Media...").IsVisible, "Change Media... must hide with several slides marked");
            Assert.IsFalse(all.First(m => HeaderOf(m) == "Split media group from here").IsVisible, "Split media group from here must hide with several slides marked");
            window.Screenshot("slide-marks-context-menu");

            var before = g.Items.Count;
            delete.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.AreEqual(before - 3, g.Items.Count);
            Assert.AreEqual(0, SlideMarks.Instance.Count, "marks were not cleared after the action");
            window.Close();
        });
    }

    [TestMethod]
    public async Task ContextMenu_OnSingleSlide_KeepsPlainHeaders_AndShowsEdit()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);

            window.RightClick(Thumb(items[1]));
            items[1].ContextMenu!.Open(items[1]);
            UiTestHelpers.Settle();

            var all = MenuItems(items[1]);
            Assert.IsTrue(all.Any(m => HeaderOf(m) == "Delete item" && m.IsVisible));
            Assert.IsTrue(all.Any(m => HeaderOf(m) == "Duplicate" && m.IsVisible));
            Assert.IsTrue(all.First(m => HeaderOf(m) == "Edit...").IsVisible, "Edit... must show for a single custom slide");
            Assert.IsTrue(all.First(m => HeaderOf(m) == "Split media group from here").IsVisible, "Split media group from here must show for a single slide");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Advancing_ByMessage_LeavesMarksAlone()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[2]));
            window.ClickWith(Thumb(items[3]), RawInputModifiers.Shift);
            Assert.AreEqual(2, SlideMarks.Instance.Count);

            MessageBus.Current.SendMessage(new NavigateToSlideReferenceAction
                { SlideReference = new SlideReference { ItemUUID = g.UUID, SlideIndex = 0 } });
            UiTestHelpers.Settle();

            Assert.AreEqual(0, g.SelectedSlideIndex, "message did not navigate");
            Assert.AreEqual(2, SlideMarks.Instance.Count, "navigating by message changed the marks");
            CollectionAssert.AreEqual(new[] { 2, 3 }, MarkedClasses(items));
            window.Close();
        });
    }
}

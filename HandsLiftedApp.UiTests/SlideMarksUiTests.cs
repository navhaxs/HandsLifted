using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI;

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

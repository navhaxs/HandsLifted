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
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

/// <summary>The floating "N slides selected  [Clear]" bar over the slides pane.</summary>
[TestClass]
public class SlideMarksBarUiTests
{
    private static (Window Window, MediaGroupItemInstance Group, MainViewModel Vm) Open()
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
        return (window, g, vm);
    }

    private static List<ListBoxItem> Items(Window window, MediaGroupItemInstance g)
    {
        var list = window.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == g);
        return Enumerable.Range(0, g.Slides.Count).Select(i => (ListBoxItem)list.ContainerFromIndex(i)!).ToList();
    }

    private static Border Thumb(ListBoxItem item) =>
        item.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_Border");

    /// <summary>The visible Clear button, or null while the bar is hidden (FindByText only sees effectively visible text).</summary>
    private static Button? ClearButton(Window window) => window.FindByText<Button>("Clear");

    private static bool AnySelectedLabelVisible(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.IsEffectivelyVisible && t.Text != null && t.Text.EndsWith("selected", StringComparison.Ordinal));

    [TestMethod]
    public async Task Bar_Hidden_WithNoMarks()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, _, _) = Open();

            Assert.IsNull(ClearButton(window), "Clear must not be visible with nothing marked");
            Assert.IsFalse(AnySelectedLabelVisible(window), "no 'N slides selected' text with nothing marked");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Bar_Shows_CountLabel_AndUpdates()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, _) = Open();
            var items = Items(window, g);

            window.ClickWith(Thumb(items[0]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);

            Assert.IsNotNull(window.FindByText<TextBlock>("3 slides selected"), "label for three marked slides");
            Assert.IsNotNull(ClearButton(window), "Clear button visible");
            window.Screenshot("slide-marks-bar");

            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control); // 3 -> 2 while the bar stays visible
            Assert.IsNotNull(window.FindByText<TextBlock>("2 slides selected"), "label did not refresh to 2");

            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control); // 2 -> 1
            Assert.IsNotNull(window.FindByText<TextBlock>("1 slide selected"), "singular label at exactly one mark");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Clear_Unmarks_WithoutNavigating_AndLeavesActiveSlide()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, _) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[1]));
            window.ClickWith(Thumb(items[3]), RawInputModifiers.Shift);
            Assert.AreEqual(3, SlideMarks.Instance.Count);
            Assert.AreEqual(1, g.SelectedSlideIndex);

            var navigations = 0;
            using var sub = MessageBus.Current.Listen<NavigateToSlideReferenceAction>().Subscribe(_ => navigations++);

            var clear = ClearButton(window);
            Assert.IsNotNull(clear, "Clear button not found");
            window.Click(clear);

            Assert.AreEqual(0, SlideMarks.Instance.Count, "Clear did not unmark");
            Assert.AreEqual(1, g.SelectedSlideIndex, "Clear changed the active slide");
            Assert.AreEqual(0, navigations, "Clear must never navigate");
            Assert.IsFalse(items.Any(i => i.Classes.Contains("marked")), "thumbnails still show the marked class");
            Assert.IsNull(ClearButton(window), "the bar must hide after Clear");
            window.Close();
        });
    }

    [TestMethod]
    public async Task ClearButton_DoesNotTakeFocus()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, _) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Shift);

            var clear = ClearButton(window);
            Assert.IsNotNull(clear);
            Assert.IsFalse(clear.Focusable, "Clear must be Focusable=False so it cannot steal keys from MainView");

            window.Click(clear);

            Assert.AreNotSame(clear, window.FocusManager?.GetFocusedElement(), "Clear took keyboard focus");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Bar_Hides_WhenOwnerGroupLeavesThePlaylist()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, vm) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Shift);
            Assert.IsNotNull(ClearButton(window), "bar should be visible with 3 marked");

            vm.Playlist.Items.Remove(g);
            UiTestHelpers.Settle();

            Assert.IsNull(ClearButton(window), "bar must hide when the marked group is removed from the playlist");
            Assert.IsFalse(AnySelectedLabelVisible(window));
            window.Close();
        });
    }

    [TestMethod]
    public async Task Bar_Hides_WhenMarksAreClearedByCode()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, _) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            Assert.IsNotNull(ClearButton(window));

            SlideMarks.Instance.Clear(); // what Delete / Duplicate / a drop do after their action
            UiTestHelpers.Settle();

            Assert.IsNull(ClearButton(window), "bar must hide when marks are cleared without touching it");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Bar_DoesNotBlockThumbnailClicks()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g, _) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);
            Assert.IsNotNull(ClearButton(window));

            window.Click(Thumb(items[4])); // a plain click on a thumbnail still navigates while the bar is up

            Assert.AreEqual(4, g.SelectedSlideIndex);
            window.Close();
        });
    }
}

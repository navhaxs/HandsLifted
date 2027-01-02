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
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.UiTests;

/// <summary>Hide / Unhide in the slide context menu, the greyed thumbnail, and the click guard on hidden slides.</summary>
[TestClass]
public class HiddenSlideUiTests
{
    private static (Window Window, MediaGroupItemInstance Group) Open()
    {
        SlideMarks.Instance.Clear();
        var window = UiTestHelpers.OpenMainWindow();
        var vm = (MainViewModel)window.DataContext!;
        var g = new MediaGroupItemInstance(vm.Playlist) { Title = "G" };
        for (var i = 0; i < 3; i++)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = $"Slide {i + 1}", X = 20, Y = 20, Width = 600, Height = 200 });
            g.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        vm.Playlist.Items.Add(g);
        g.GenerateSlides();
        vm.Playlist.UndoStack.Clear();
        UiTestHelpers.Settle();
        Assert.AreEqual(3, g.Slides.Count, "test group did not generate its slides");
        return (window, g);
    }

    /// <summary>Hides/unhides one slide through the real (undoable) edit path, which also mirrors it onto the runtime slide.</summary>
    private static void SetHidden(MediaGroupItemInstance g, int index, bool hidden) =>
        HandsLiftedApp.Core.Undo.GroupSlideEdits.SetHidden(g, new[] { index }, hidden);

    private static List<ListBoxItem> Items(Window window, MediaGroupItemInstance g)
    {
        var list = window.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == g);
        return Enumerable.Range(0, g.Slides.Count).Select(i => (ListBoxItem)list.ContainerFromIndex(i)!).ToList();
    }

    private static Border Thumb(ListBoxItem item) =>
        item.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_Border");

    private static string HeaderOf(MenuItem m) => m.Header?.ToString() ?? "";

    /// <summary>Right-clicks the thumbnail, opens its menu, and returns the visible items' headers.</summary>
    private static string[] OpenMenu(Window window, ListBoxItem item)
    {
        window.RightClick(Thumb(item));
        item.ContextMenu!.Open(item);
        UiTestHelpers.Settle();
        return item.ContextMenu!.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(HeaderOf).ToArray();
    }

    private static MenuItem MenuItemNamed(ListBoxItem item, string header) =>
        item.ContextMenu!.Items.OfType<MenuItem>().First(m => m.IsVisible && HeaderOf(m) == header);

    [TestMethod]
    public async Task ContextMenu_OffersHide_ThenUnhide()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);

            var headers = OpenMenu(window, items[1]);
            CollectionAssert.Contains(headers, "Hide");
            CollectionAssert.DoesNotContain(headers, "Unhide");

            MenuItemNamed(items[1], "Hide").ClickInPopup();
            UiTestHelpers.Settle();
            items[1].ContextMenu!.Close();

            Assert.IsTrue(g.Items[1].IsHidden, "Hide did not hide the item");
            Assert.IsFalse(g.Items[0].IsHidden);
            Assert.IsFalse(g.Items[2].IsHidden);

            headers = OpenMenu(window, items[1]);
            CollectionAssert.Contains(headers, "Unhide");
            CollectionAssert.DoesNotContain(headers, "Hide");

            MenuItemNamed(items[1], "Unhide").ClickInPopup();
            UiTestHelpers.Settle();
            Assert.IsFalse(g.Items[1].IsHidden, "Unhide did not unhide the item");
            window.Close();
        });
    }

    [TestMethod]
    public async Task ContextMenu_OnMarkedSlides_ShowsCountHeader()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.ClickWith(Thumb(items[0]), RawInputModifiers.Control);
            window.ClickWith(Thumb(items[2]), RawInputModifiers.Control);

            var headers = OpenMenu(window, items[2]);
            CollectionAssert.Contains(headers, "Hide 2 slides");

            MenuItemNamed(items[2], "Hide 2 slides").ClickInPopup();
            UiTestHelpers.Settle();

            Assert.IsTrue(g.Items[0].IsHidden);
            Assert.IsFalse(g.Items[1].IsHidden);
            Assert.IsTrue(g.Items[2].IsHidden);
            Assert.AreEqual(0, SlideMarks.Instance.Count);
            window.Close();
        });
    }

    [TestMethod]
    public async Task HiddenThumbnail_HasHiddenClass_AndIsGreyed()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            Assert.IsFalse(items[1].Classes.Contains("hidden"));
            var before = items[1].Opacity;

            SetHidden(g, 1, true);
            UiTestHelpers.Settle();

            Assert.IsTrue(items[1].Classes.Contains("hidden"));
            Assert.IsFalse(items[0].Classes.Contains("hidden"));
            Assert.IsTrue(items[1].Opacity < before, $"hidden thumbnail opacity {items[1].Opacity} is not below {before}");
            window.Screenshot("hidden-slide");

            SetHidden(g, 1, false);
            UiTestHelpers.Settle();
            Assert.IsFalse(items[1].Classes.Contains("hidden"), "class stayed after unhide");
            Assert.AreEqual(before, items[1].Opacity);
            window.Close();
        });
    }

    [TestMethod]
    public async Task PlainClick_OnHiddenSlide_DoesNotNavigate_ButVisibleOneStillDoes()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            Assert.AreEqual(0, g.SelectedSlideIndex);
            SetHidden(g, 1, true);
            UiTestHelpers.Settle();

            // The click must not even ask to navigate (navigation also skips hidden slides, so the index alone
            // wouldn't prove the click guard works).
            var requests = new List<NavigateToSlideReferenceAction>();
            using var sub = MessageBus.Current.Listen<NavigateToSlideReferenceAction>().Subscribe(requests.Add);

            window.Click(Thumb(items[1]));
            Assert.AreEqual(0, g.SelectedSlideIndex, "clicking a hidden slide navigated to it");
            Assert.AreEqual(0, requests.Count, "clicking a hidden slide requested navigation");

            window.Click(Thumb(items[2]));
            Assert.AreEqual(2, g.SelectedSlideIndex, "clicking a visible slide stopped navigating");
            Assert.AreEqual(1, requests.Count);
            window.Close();
        });
    }

    [TestMethod]
    public async Task CtrlClick_OnHiddenSlide_StillMarks_WithoutNavigating()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            SetHidden(g, 1, true);
            UiTestHelpers.Settle();

            window.ClickWith(Thumb(items[1]), RawInputModifiers.Control);

            Assert.AreEqual(1, SlideMarks.Instance.Count);
            Assert.IsTrue(items[1].Classes.Contains("marked"));
            Assert.AreEqual(0, g.SelectedSlideIndex, "marking navigated");
            window.Close();
        });
    }

    [TestMethod]
    public async Task RightClick_OnHiddenSlide_DoesNotNavigate()
    {
        await HeadlessSession.Run(() =>
        {
            var (window, g) = Open();
            var items = Items(window, g);
            window.Click(Thumb(items[0]));
            SetHidden(g, 1, true);
            UiTestHelpers.Settle();

            var headers = OpenMenu(window, items[1]);

            CollectionAssert.Contains(headers, "Unhide");
            Assert.AreEqual(0, g.SelectedSlideIndex);
            window.Close();
        });
    }

    [TestMethod]
    public async Task SongSlides_HaveNoContextMenu_SoNoHide()
    {
        await HeadlessSession.Run(() =>
        {
            SlideMarks.Instance.Clear();
            var window = UiTestHelpers.OpenMainWindow();
            var vm = (MainViewModel)window.DataContext!;
            var data = new SongItem { Title = "Song" };
            foreach (var name in new[] { "Verse 1", "Verse 2" })
            {
                data.Stanzas.Add(new SongStanza(Guid.NewGuid(), name, $"{name} line"));
                data.Arrangement.Add(data.Stanzas[^1].Id);
            }

            Globals.Instance.SongLibraryIndex.Register(data, "irrelevant.xml", "irrelevant");
            var song = new SongItemInstance(vm.Playlist) { SongId = data.UUID };
            vm.Playlist.Items.Add(song);

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (song.Slides.Count < 2 && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                Thread.Sleep(20);
            }

            UiTestHelpers.Settle();
            Assert.IsTrue(song.Slides.Count >= 2, $"song generated {song.Slides.Count} slides");
            var list = window.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == song);
            var item = (ListBoxItem)list.ContainerFromIndex(0)!;

            var hasHide = item.ContextMenu?.Items.OfType<MenuItem>()
                .Any(m => HeaderOf(m) is "Hide" or "Unhide") ?? false;

            Assert.IsFalse(hasHide, "a song slide must not offer Hide");
            window.Close();
        });
    }
}

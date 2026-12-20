using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Models.UI;
using ReactiveUI;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The pinned copy of the topmost item's header (title, buttons, arrangement) above the playlist scroller.</summary>
[TestClass]
public class PinnedHeaderUiTests
{
    private sealed record Rig(Window Window, MainViewModel Vm, PlaylistSlidesView View, ScrollViewer Scroller,
        Border Host, ItemHeaderView Pin, List<SongItemInstance> Songs, SectionHeadingItem Section);

    private static SongItemInstance AddSong(MainViewModel vm, string title)
    {
        var data = new SongItem { Title = title };
        foreach (var name in new[] { "Verse 1", "Chorus", "Verse 2" })
        {
            data.Stanzas.Add(new SongStanza(Guid.NewGuid(), name, $"{name} line"));
            data.Arrangement.Add(data.Stanzas[^1].Id);
        }

        Globals.Instance.SongLibraryIndex.Register(data, title + ".xml", title);
        var song = new SongItemInstance(vm.Playlist) { SongId = data.UUID };
        vm.Playlist.Items.Add(song);
        song.GenerateArrangementViews(); // SongId is set after construction, which built the pill list from nothing
        return song;
    }

    /// <summary>Four songs, with a section heading between songs 2 and 3. Window is short so the playlist scrolls.</summary>
    private static Rig Open(int songs = 4)
    {
        var window = UiTestHelpers.OpenMainWindow(1000, 520);
        var vm = (MainViewModel)window.DataContext!;
        var list = new List<SongItemInstance>();
        var section = new SectionHeadingItem { Title = "Section" };
        for (var i = 0; i < songs; i++)
        {
            if (i == 2) vm.Playlist.Items.Add(section);
            list.Add(AddSong(vm, "Song " + (i + 1)));
        }

        vm.Playlist.UndoStack.Clear();

        // song slides are generated after a debounce
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (list.Any(s => s.Slides.Count < 3) && DateTime.UtcNow < deadline)
        {
            UiTestHelpers.Settle();
            Thread.Sleep(20);
        }

        UiTestHelpers.Settle();
        var view = window.GetVisualDescendants().OfType<PlaylistSlidesView>().First();
        var scroller = view.FindControl<ScrollViewer>("scrollViewer")!;
        var host = view.FindControl<Border>("PinnedHeaderHost")!;
        var pin = view.FindControl<ItemHeaderView>("PinnedHeader")!;
        return new Rig(window, vm, view, scroller, host, pin, list, section);
    }

    private static Control Container(Rig r, Item item) =>
        r.View.GetVisualDescendants().OfType<ItemSlidesView>().First(v => v.DataContext == item)
            .FindAncestorOfType<ContentPresenter>()!;

    /// <summary>Scrolls so <paramref name="item"/>'s card top sits <paramref name="px"/> px above the viewport top.</summary>
    private static void ScrollPast(Rig r, Item item, double px)
    {
        var top = Container(r, item).TranslatePoint(default, r.Scroller)!.Value.Y;
        r.Scroller.Offset = new Vector(0, r.Scroller.Offset.Y + top + px);
        UiTestHelpers.Settle();
        UiTestHelpers.Settle();
    }

    [TestMethod]
    public async Task Pin_HiddenAtTop()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            Assert.IsFalse(r.Host.IsVisible, "pin shown with the playlist scrolled to the top");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_EmptyAndSectionOnlyPlaylists_NeverShowAPin()
    {
        await HeadlessSession.Run(() =>
        {
            var window = UiTestHelpers.OpenMainWindow(1000, 520);
            var vm = (MainViewModel)window.DataContext!;
            var view = window.GetVisualDescendants().OfType<PlaylistSlidesView>().First();
            var host = view.FindControl<Border>("PinnedHeaderHost")!;
            Assert.IsFalse(host.IsVisible, "pin shown for an empty playlist");

            for (var i = 0; i < 12; i++) vm.Playlist.Items.Add(new SectionHeadingItem { Title = "S" + i });
            UiTestHelpers.Settle();
            var scroller = view.FindControl<ScrollViewer>("scrollViewer")!;
            scroller.Offset = new Vector(0, 100000);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();
            Assert.IsFalse(host.IsVisible, "pin shown for a playlist of section headings only");
            window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_ShowsTopmostSongAfterScrolling()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);

            Assert.IsTrue(r.Host.IsVisible, "pin not shown after scrolling past song 1's top");
            Assert.AreSame(r.Songs[0], r.Pin.DataContext);
            var pills = r.Pin.GetVisualDescendants().OfType<DockPanel>().Count(d => d.Name == "PART_Container");
            Assert.AreEqual(3, pills, "pinned header does not show the song's arrangement");
            r.Window.Screenshot("pinned-header");

            r.Scroller.Offset = new Vector(0, 0);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();
            Assert.IsFalse(r.Host.IsVisible, "pin still shown after scrolling back to the top");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_FollowsToNextSong_AndSkipsSection()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Section, 5);
            Assert.AreSame(r.Songs[1], r.Pin.DataContext, "section heading topmost: pin should keep the song above it");

            ScrollPast(r, r.Songs[2], 40);
            Assert.AreSame(r.Songs[2], r.Pin.DataContext);
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_PushedUpByNextItem()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var h = r.Host.Bounds.Height;
            Assert.IsTrue(h > 0, "pin has no height");

            // song 2's top 30 px below the viewport top: the pin must be pushed up out of its way
            ScrollPast(r, r.Songs[1], -30);
            Assert.AreSame(r.Songs[0], r.Pin.DataContext);
            var y = ((TranslateTransform)r.Host.RenderTransform!).Y;
            Assert.IsTrue(y < 0 && y >= -h, $"pin not pushed up: translateY {y}, height {h}");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_RetargetsWhenPinnedItemRemoved()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[1], 40);
            Assert.AreSame(r.Songs[1], r.Pin.DataContext);

            r.Vm.Playlist.Items.Remove(r.Songs[1]);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();

            Assert.AreNotSame(r.Songs[1], r.Pin.DataContext, "pin still bound to the removed item");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_ArrangementEditShowsInBothViews()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var song = r.Songs[0];
            int Pills(Visual v) => v.GetVisualDescendants().OfType<DockPanel>().Count(d => d.Name == "PART_Container");
            var card = Container(r, song);
            Assert.AreEqual(3, Pills(r.Pin));

            // same code path as the pill's "Remove" menu item: the item's own Arrangement changes
            song.Arrangement.RemoveAt(2);
            song.GenerateArrangementViews(); // the test song's SongId was set after construction, so its collection hooks missed this edit
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();

            Assert.AreEqual(2, Pills(r.Pin), "pinned copy did not follow the edit");
            Assert.AreEqual(2, Pills(card), "card did not follow the edit");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_ContextMenuRemoveItem_RemovesPinnedItem()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var header = r.Pin.GetVisualDescendants().OfType<DockPanel>().First(d => d.Name == "ItemHeader");
            header.ContextMenu!.Open(header);
            UiTestHelpers.Settle();
            var remove = header.ContextMenu.Items.OfType<MenuItem>().First(m => (m.Header as string) == "Remove Item");
            Assert.AreSame(r.Songs[0], remove.DataContext, "menu item did not inherit the pinned item");

            remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();

            Assert.IsFalse(r.Vm.Playlist.Items.Contains(r.Songs[0]), "item still in the playlist");
            Assert.AreNotSame(r.Songs[0], r.Pin.DataContext, "ghost pin of the removed item");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_StableAfterThumbnailSizeChange()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var prefs = Globals.Instance.AppPreferences;
            var before = prefs.SlideThumbnailSizeMultiplier;
            prefs.SlideThumbnailSizeMultiplier = before > 60 ? before - 20 : before + 20;
            for (var i = 0; i < 5; i++) UiTestHelpers.Settle();

            Assert.IsTrue(r.Host.IsVisible);
            Assert.AreSame(r.Songs[0], r.Pin.DataContext);

            // no layout feedback loop: a further settle must not keep changing the pin's geometry
            var bounds = r.Host.Bounds;
            for (var i = 0; i < 5; i++) UiTestHelpers.Settle();
            Assert.AreEqual(bounds, r.Host.Bounds);
            prefs.SlideThumbnailSizeMultiplier = before;
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_TitleEditCommitsToOriginalItem_EvenIfTheListScrollsOn()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            Assert.AreSame(r.Songs[0], r.Pin.DataContext);

            // start renaming song 1 in the pin
            var toggle = r.Pin.GetVisualDescendants().OfType<TextBoxToggleButton>().FirstOrDefault();
            Assert.IsNotNull(toggle, "no title toggle in the pin");
            var edit = toggle.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "EditButton");
            Assert.IsNotNull(edit, "no EditButton in the title toggle");
            r.Window.Click(edit);
            UiTestHelpers.Settle();
            var entry = toggle.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "EntryTextBox");
            Assert.IsNotNull(entry, "title box did not open");
            entry.Focus();
            entry.Text = "Renamed";
            UiTestHelpers.Settle();

            // the list scrolls on (wheel / clicker navigation) while the box is open
            ScrollPast(r, r.Songs[1], 40);
            Assert.AreSame(r.Songs[0], r.Pin.DataContext, "pin retargeted while its title box was being edited");

            toggle.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SubmitButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UiTestHelpers.Settle();
            Assert.AreEqual("Renamed", r.Songs[0].Title);
            Assert.AreEqual("Song 2", r.Songs[1].Title, "the edit landed on the wrong item");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_DoesNotRetargetWhileItsMenuIsOpen()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var dock = r.Pin.GetVisualDescendants().OfType<DockPanel>().First(d => d.Name == "ItemHeader");
            dock.ContextMenu!.Open(dock);
            UiTestHelpers.Settle();

            ScrollPast(r, r.Songs[1], 40);
            Assert.AreSame(r.Songs[0], r.Pin.DataContext, "pin retargeted under an open context menu");

            dock.ContextMenu.Close();
            UiTestHelpers.Settle();
            ScrollPast(r, r.Songs[1], 41); // any scroll/layout after closing lets it catch up
            Assert.AreSame(r.Songs[1], r.Pin.DataContext, "pin did not catch up after the menu closed");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_PushedUpWhenFirstShownNearNextItem()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            // jump straight to a position where song 2's card is 30 px below the top: the pin shows for the first time
            // with the next item already inside its height
            ScrollPast(r, r.Songs[1], -30);
            for (var i = 0; i < 3; i++) UiTestHelpers.Settle();
            Assert.IsTrue(r.Host.IsVisible);
            var y = ((TranslateTransform)r.Host.RenderTransform!).Y;
            Assert.IsTrue(y < -1, $"pin first shown without being pushed up (translateY {y}, height {r.Host.Bounds.Height})");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_WheelOverThePin_ScrollsThePlaylist()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            var before = r.Scroller.Offset.Y;
            var p = r.Host.TranslatePoint(new Point(r.Host.Bounds.Width / 2, r.Host.Bounds.Height / 2), r.Window)!.Value;
            r.Window.MouseWheel(p, new Vector(0, -3));
            UiTestHelpers.Settle();
            Assert.IsTrue(r.Scroller.Offset.Y > before, $"wheel over the pin did not scroll (offset {before} -> {r.Scroller.Offset.Y})");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_IsClippedToTheListArea()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            var wrapper = r.Host.GetVisualParent() as Visual;
            Assert.IsTrue(wrapper is Control { ClipToBounds: true },
                "pushed-up pin would paint over the controls above the list");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task BringIntoView_SlideAboveViewport_LandsBelowThePin()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            // small thumbnails: the existing 1.1 x slide-height margin is then smaller than the pin
            var prefs = Globals.Instance.AppPreferences;
            var size = prefs.SlideThumbnailSizeMultiplier;
            prefs.SlideThumbnailSizeMultiplier = 20;
            for (var i = 0; i < 5; i++) UiTestHelpers.Settle();
            ScrollPast(r, r.Songs[0], 40);
            Assert.IsTrue(r.Host.IsVisible);
            var pinHeight = r.Host.Bounds.Height;

            // scroll well into song 1 so its first slide is above the viewport, then ask for it to be shown
            ScrollPast(r, r.Songs[0], 560);
            var list = r.View.GetVisualDescendants().OfType<ListBoxWithoutKey>().First(l => l.DataContext == r.Songs[0]);
            var slide = list.ContainerFromIndex(0)!;
            var before = slide.TranslatePoint(default, r.Scroller)!.Value.Y;
            Assert.IsTrue(before < 0, $"setup: slide should start above the viewport, was at {before}");

            r.View.BringDescendantIntoView(slide, new Rect(slide.Bounds.Size));
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();

            var after = slide.TranslatePoint(default, r.Scroller)!.Value.Y;
            prefs.SlideThumbnailSizeMultiplier = size;
            Assert.IsTrue(after >= pinHeight - 1, $"slide top {after} is under the pin (height {pinHeight})");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task NavigateToItem_TargetHeaderIsNotCoveredByThePin()
    {
        await HeadlessSession.Run(async () =>
        {
            var r = Open();
            ScrollPast(r, r.Songs[0], 40);
            Assert.IsTrue(r.Host.IsVisible);

            var offsetBefore = r.Scroller.Offset.Y;
            var target = r.Songs[2]; // playlist index 3 (a section sits at index 2)
            var index = r.Vm.Playlist.Items.IndexOf(target);
            MessageBus.Current.SendMessage(new NavigateToItemMessage { Index = index });

            // the scroll is an animation: bounded poll until the offset stops moving
            var deadline = DateTime.UtcNow.AddSeconds(3);
            double last = -1;
            var stable = 0;
            while (stable < 5 && DateTime.UtcNow < deadline)
            {
                UiTestHelpers.Settle();
                await Task.Delay(30);
                stable = Math.Abs(r.Scroller.Offset.Y - last) < 0.5 ? stable + 1 : 0;
                last = r.Scroller.Offset.Y;
            }

            UiTestHelpers.Settle();
            Assert.IsTrue(r.Scroller.Offset.Y > offsetBefore + 50, "NavigateToItem did not scroll (test would pass vacuously)");
            r.Window.Screenshot("pinned-header-navigate");
            var headerTop = Container(r, target).GetVisualDescendants().OfType<ItemHeaderView>().First()
                .TranslatePoint(default, r.Scroller)!.Value.Y;
            var pinBottom = r.Host.IsVisible
                ? r.Host.Bounds.Height + ((TranslateTransform)r.Host.RenderTransform!).Y
                : 0;
            var pinnedIsTarget = r.Host.IsVisible && ReferenceEquals(r.Pin.DataContext, target);
            Assert.IsTrue(pinnedIsTarget || headerTop >= pinBottom - 1,
                $"target header at {headerTop} is under the pin (bottom {pinBottom}, pinned item is {(r.Pin.DataContext as Item)?.Title})");
            r.Window.Close();
        });
    }

    [TestMethod]
    public async Task Pin_TakesOverExactlyWhereTheRealHeaderIs()
    {
        await HeadlessSession.Run(() =>
        {
            var r = Open();
            var realHeader = Container(r, r.Songs[0]).GetVisualDescendants().OfType<ItemHeaderView>().First();
            double RealTop() => realHeader.TranslatePoint(default, r.Scroller)!.Value.Y;
            double PinTop() => r.Pin.TranslatePoint(default, r.Scroller)!.Value.Y;

            // real header still 5 px below the top: nothing to pin yet
            var cardTop = Container(r, r.Songs[0]).TranslatePoint(default, r.Scroller)!.Value.Y;
            r.Scroller.Offset = new Vector(0, r.Scroller.Offset.Y + RealTop() - 5);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();
            Assert.IsFalse(r.Host.IsVisible, $"pin shown while the real header is still at y={RealTop()}");

            // real header 1 px above the top: the pin takes over, at the same y the real header was heading for
            r.Scroller.Offset = new Vector(0, r.Scroller.Offset.Y + RealTop() + 1);
            UiTestHelpers.Settle();
            UiTestHelpers.Settle();
            Assert.IsTrue(r.Host.IsVisible, "pin not shown once the real header reached the top");
            Assert.IsTrue(Math.Abs(PinTop()) <= 1.5, $"pin header at y={PinTop()}, expected ~0 where the real header was");
            Assert.IsTrue(Math.Abs(RealTop() + 1) <= 1.5, $"setup: real header at y={RealTop()}");
            r.Window.Close();
        });
    }
}

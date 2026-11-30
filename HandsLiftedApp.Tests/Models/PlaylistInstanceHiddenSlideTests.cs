using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models;

/// <summary>Next/previous/click skip hidden slides of media groups.</summary>
[TestClass]
public class PlaylistInstanceHiddenSlideTests
{
    [TestInitialize]
    public void Setup() => Globals.Instance.AppPreferences = new AppPreferencesViewModel();

    private static async Task Settle() => await Task.Delay(150); // item's ActiveSlide hops to the main thread

    /// <summary>Adds a media group with one slide per character: "x" = visible, "h" = hidden.</summary>
    private static MediaGroupItemInstance AddGroup(PlaylistInstance p, string pattern)
    {
        var group = new MediaGroupItemInstance(p);
        var i = 0;
        foreach (var c in pattern)
        {
            group.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = $"s{i++}.png", IsHidden = c == 'h' });
        }

        group.GenerateSlides();
        p.Items.Add(group);
        return group;
    }

    private static void Hide(MediaGroupItemInstance group, int index)
    {
        group.Items[index].IsHidden = true;
        group.GenerateSlides();
    }

    private static async Task Select(PlaylistInstance p, int itemIndex, int slideIndex)
    {
        p.SelectedItemIndex = itemIndex;
        ((MediaGroupItemInstance)p.Items[itemIndex]).SelectedSlideIndex = slideIndex;
        await Settle();
    }

    [TestMethod]
    public Task Next_SkipsHiddenSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xhx");
        await Select(p, 0, 0);

        var next = p.GetNextSlide();
        Assert.AreEqual(0, next.ItemIndex);
        Assert.AreEqual(2, next.SlideIndex);
    });

    [TestMethod]
    public Task Previous_SkipsHiddenSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xhx");
        await Select(p, 0, 2);

        var prev = p.GetPreviousSlide();
        Assert.AreEqual(0, prev.ItemIndex);
        Assert.AreEqual(0, prev.SlideIndex);
    });

    [TestMethod]
    public Task NextAndPrevious_FromLiveSlideThatWasHidden_GoToNeighbouringVisible() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        // the live slide (1) and its neighbour (2) are hidden: a plain index +/- 1 would give 2, so 3 proves the skip
        var g = AddGroup(p, "xxxx");
        await Select(p, 0, 1);
        Hide(g, 1);
        Hide(g, 2);

        Assert.AreEqual(3, p.GetNextSlide().SlideIndex);
        Assert.AreEqual(0, p.GetPreviousSlide().SlideIndex);
    });

    [TestMethod]
    public Task Next_AtEndOfItemWithHiddenTail_EntersNextItemAtItsFirstVisibleSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xxh");
        AddGroup(p, "hxx");
        await Select(p, 0, 1);

        var next = p.GetNextSlide();
        Assert.AreEqual(1, next.ItemIndex);
        Assert.AreEqual(1, next.SlideIndex);
        Assert.IsFalse(next.Slide!.IsHidden);
    });

    [TestMethod]
    public Task Previous_EntersPreviousItemAtItsLastVisibleSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xxh");
        AddGroup(p, "hxx");
        await Select(p, 1, 1);

        var prev = p.GetPreviousSlide();
        Assert.AreEqual(0, prev.ItemIndex);
        Assert.AreEqual(1, prev.SlideIndex);
        Assert.IsFalse(prev.Slide!.IsHidden);
    });

    [TestMethod]
    public Task Next_ItemWithAllSlidesHidden_IsSkipped() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "x");
        AddGroup(p, "hh");
        AddGroup(p, "xx");
        await Select(p, 0, 0);

        var next = p.GetNextSlide();
        Assert.AreEqual(2, next.ItemIndex);
        Assert.AreEqual(0, next.SlideIndex);
    });

    [TestMethod]
    public Task Previous_ItemWithAllSlidesHidden_IsSkipped() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xx");
        AddGroup(p, "hh");
        AddGroup(p, "x");
        await Select(p, 2, 0);

        var prev = p.GetPreviousSlide();
        Assert.AreEqual(0, prev.ItemIndex);
        Assert.AreEqual(1, prev.SlideIndex);
    });

    [TestMethod]
    public Task Next_WithNoSelectedItem_EntersFirstItemAtItsFirstVisibleSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "hhx");
        await Settle();

        var next = p.GetNextSlide();
        Assert.AreEqual(0, next.ItemIndex);
        Assert.AreEqual(2, next.SlideIndex);
    });

    [TestMethod]
    public Task NavigateToReference_HiddenSlide_DoesNothing() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xhx");
        AddGroup(p, "xhx");
        await Select(p, 0, 0);

        p.NavigateToReference(new SlideReference { ItemIndex = 0, SlideIndex = 1 });
        await Settle();
        Assert.AreEqual(0, p.SelectedItemIndex);
        Assert.AreEqual(0, ((MediaGroupItemInstance)p.Items[0]).SelectedSlideIndex);

        // a hidden slide in another item must not switch items either
        p.NavigateToReference(new SlideReference { ItemIndex = 1, SlideIndex = 1 });
        await Settle();
        Assert.AreEqual(0, p.SelectedItemIndex);
        Assert.AreEqual(-1, ((MediaGroupItemInstance)p.Items[1]).SelectedSlideIndex);
    });

    [TestMethod]
    public Task NavigateToReference_VisibleSlide_StillWorks() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        AddGroup(p, "xhx");
        AddGroup(p, "xhx");
        await Select(p, 0, 0);

        p.NavigateToReference(new SlideReference { ItemIndex = 0, SlideIndex = 2 });
        await Settle();
        Assert.AreEqual(2, ((MediaGroupItemInstance)p.Items[0]).SelectedSlideIndex);

        p.NavigateToReference(new SlideReference { ItemIndex = 1, SlideIndex = 0 });
        await Settle();
        Assert.AreEqual(1, p.SelectedItemIndex);
        Assert.AreEqual(0, ((MediaGroupItemInstance)p.Items[1]).SelectedSlideIndex);
    });
}

using System.Collections.Generic;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class SlideStepSelectionTests
{
    private static MediaGroupItem.SlideItem Slide()
    {
        var item = new MediaGroupItem.SlideItem();
        item.SlideData.SlideElements.Add(new TextElement { Text = "x" });
        return item;
    }

    private static int? After(List<MediaGroupItem.GroupItem> items, System.Action edit)
    {
        var before = SlideStepSelection.Capture(items);
        edit();
        return SlideStepSelection.Changed(before, SlideStepSelection.Capture(items));
    }

    private static int? AfterShowing(List<MediaGroupItem.GroupItem> items, int shown, System.Action edit)
    {
        var before = SlideStepSelection.Capture(items);
        edit();
        return SlideStepSelection.Changed(before, SlideStepSelection.Capture(items), shown);
    }

    private static void Retype(MediaGroupItem.SlideItem slide) =>
        ((TextElement)slide.SlideData.SlideElements[0]).Text += "!";

    [TestMethod]
    public Task StaysOnTheShownSlide_WhenTheStepChangedItToo() => DispatcherTestThread.Run(() =>
    {
        MediaGroupItem.SlideItem a = Slide(), b = Slide(), c = Slide();
        var items = new List<MediaGroupItem.GroupItem> { a, b, c };

        Assert.AreEqual(2, AfterShowing(items, 2, () => { Retype(a); Retype(b); Retype(c); }), "changed with others");
        Assert.AreEqual(3, AfterShowing(items, 2, () => { Retype(c); items.Insert(0, Slide()); }), "and it moved");
        items.RemoveAt(0);
        Assert.AreEqual(0, AfterShowing(items, 2, () => { items.Remove(c); items.Insert(0, c); }), "only moved");
        items.Remove(c);
        items.Add(c);                                     // a, b, c
        Assert.AreEqual(1, AfterShowing(items, 0, () => Retype(b)), "the shown slide is untouched");
        Assert.AreEqual(1, AfterShowing(items, 1, () => items.RemoveAt(1)), "the shown slide went");
        Assert.IsNull(AfterShowing(items, 1, () => { }));
        Assert.AreEqual(0, AfterShowing(items, -1, () => Retype(a)), "nothing shown");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FindsWhatAStepChanged() => DispatcherTestThread.Run(() =>
    {
        MediaGroupItem.SlideItem a = Slide(), b = Slide(), c = Slide();
        var items = new List<MediaGroupItem.GroupItem> { a, b, c };

        Assert.IsNull(After(items, () => { }));
        Assert.AreEqual(1, After(items, () => ((TextElement)b.SlideData.SlideElements[0]).Text = "y"));
        Assert.AreEqual(2, After(items, () => c.IsHidden = true));
        Assert.AreEqual(1, After(items, () => items.Insert(1, Slide())), "added");
        Assert.AreEqual(1, After(items, () => items.RemoveAt(1)), "removed");
        Assert.AreEqual(1, After(items, () => items.RemoveAt(2)), "removed the last");
        items.Add(c);                                     // a, b, c
        Assert.AreEqual(2, After(items, () => { items.RemoveAt(0); items.Add(a); }), "moved to the end");
        return Task.CompletedTask;
    });
}

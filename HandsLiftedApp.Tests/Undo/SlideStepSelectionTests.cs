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

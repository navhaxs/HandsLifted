using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Slides;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Utils;

[TestClass]
public class AutoAdvanceHiddenSlideTests
{
    private sealed class StubItem : IItemInstance
    {
        public PlaylistInstance? ParentPlaylist { get; set; }
        public int SelectedSlideIndex { get; set; }
        public Slide ActiveSlide => Slides[SelectedSlideIndex];
        public ObservableCollection<Slide> Slides { get; } = new();

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }

    /// <summary>"x" = visible, "h" = hidden.</summary>
    private static StubItem Item(string pattern, int selected)
    {
        var item = new StubItem { SelectedSlideIndex = selected };
        foreach (var c in pattern) item.Slides.Add(new BlankSlide { IsHidden = c == 'h' });
        return item;
    }

    [TestMethod]
    public void NextSlideIndex_SkipsHiddenSlide()
    {
        Assert.AreEqual(2, AutoAdvanceTimerController.NextSlideIndex(Item("xhx", 0)));
    }

    [TestMethod]
    public void NextSlideIndex_WrapsToFirstVisibleAfterLast()
    {
        Assert.AreEqual(1, AutoAdvanceTimerController.NextSlideIndex(Item("hxx", 2)));
    }

    [TestMethod]
    public void NextSlideIndex_AllHidden_ReturnsMinusOne()
    {
        Assert.AreEqual(-1, AutoAdvanceTimerController.NextSlideIndex(Item("hhh", 0)));
    }

    [TestMethod]
    public void NextSlideIndex_LiveSlideIsTheOnlyVisibleOne_ReturnsMinusOne()
    {
        // Navigating to the already-live slide is a no-op that never restarts the timer, so it must not be targeted.
        Assert.AreEqual(-1, AutoAdvanceTimerController.NextSlideIndex(Item("xhh", 0)));
        Assert.AreEqual(-1, AutoAdvanceTimerController.NextSlideIndex(Item("hxh", 1)));
        Assert.AreEqual(-1, AutoAdvanceTimerController.NextSlideIndex(Item("hhx", 2)));
        Assert.AreEqual(-1, AutoAdvanceTimerController.NextSlideIndex(Item("x", 0)));
    }

    [TestMethod]
    public void NextSlideIndex_OtherVisibleSlideExists_StillReturnsIt()
    {
        Assert.AreEqual(2, AutoAdvanceTimerController.NextSlideIndex(Item("xhx", 0)));
        Assert.AreEqual(0, AutoAdvanceTimerController.NextSlideIndex(Item("xhx", 2)));
    }

    [TestMethod]
    public void NextSlideIndex_NoHidden_MatchesOldModuloBehaviour()
    {
        Assert.AreEqual(0, AutoAdvanceTimerController.NextSlideIndex(Item("xxx", 2)));
        Assert.AreEqual(2, AutoAdvanceTimerController.NextSlideIndex(Item("xxx", 1)));
    }

    [TestMethod]
    public void NextSlideIndex_NothingSelected_StartsAtFirstVisible()
    {
        // SelectedSlideIndex is -1 when the item is not selected: the old (-1 + 1) % n gave 0.
        Assert.AreEqual(1, AutoAdvanceTimerController.NextSlideIndex(Item("hxx", -1)));
        Assert.AreEqual(0, AutoAdvanceTimerController.NextSlideIndex(Item("xxx", -1)));
    }
}

using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Data.Slides;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class SlideVisibilityTests
{
    /// <summary>"x" = visible, "h" = hidden.</summary>
    private static List<Slide> Slides(string pattern) =>
        pattern.Select(c => (Slide)new BlankSlide { IsHidden = c == 'h' }).ToList();

    [TestMethod]
    public void Next_SkipsHiddenSlides_Forwards()
    {
        var s = Slides("xhhx");
        Assert.AreEqual(3, SlideVisibility.NextVisibleIndex(s, 0, +1, false));
    }

    [TestMethod]
    public void Next_SkipsHiddenSlides_Backwards()
    {
        var s = Slides("xhhx");
        Assert.AreEqual(0, SlideVisibility.NextVisibleIndex(s, 3, -1, false));
    }

    [TestMethod]
    public void Next_ReturnsMinusOneAtEnd_WithoutWrap()
    {
        var s = Slides("xhx");
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, 2, +1, false));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, 0, -1, false));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(Slides("xhh"), 0, +1, false));
    }

    [TestMethod]
    public void Next_WithWrap_ContinuesAroundTheList()
    {
        var s = Slides("xhx");
        Assert.AreEqual(0, SlideVisibility.NextVisibleIndex(s, 2, +1, true));
        Assert.AreEqual(2, SlideVisibility.NextVisibleIndex(s, 0, -1, true));
        Assert.AreEqual(0, SlideVisibility.NextVisibleIndex(Slides("xhh"), 0, +1, true), "wraps back to itself last");
    }

    [TestMethod]
    public void Next_SingleVisibleSlide_WithWrap_ReturnsItsOwnIndex()
    {
        var s = Slides("hxh");
        Assert.AreEqual(1, SlideVisibility.NextVisibleIndex(s, 1, +1, true));
        Assert.AreEqual(1, SlideVisibility.NextVisibleIndex(s, 1, -1, true));
    }

    [TestMethod]
    public void Next_FromBeforeStartAndPastEnd()
    {
        var s = Slides("hxh");
        Assert.AreEqual(1, SlideVisibility.NextVisibleIndex(s, -1, +1, false));
        Assert.AreEqual(1, SlideVisibility.NextVisibleIndex(s, s.Count, -1, false));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, s.Count, +1, false));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, -1, -1, false));
        Assert.AreEqual(1, SlideVisibility.NextVisibleIndex(s, s.Count, +1, true));
    }

    [TestMethod]
    public void FirstAndLastVisible()
    {
        var s = Slides("hxxh");
        Assert.AreEqual(1, SlideVisibility.FirstVisibleIndex(s));
        Assert.AreEqual(2, SlideVisibility.LastVisibleIndex(s));
        Assert.IsTrue(SlideVisibility.HasVisible(s));
    }

    [TestMethod]
    public void AllHidden_ReturnsMinusOneEverywhere()
    {
        var s = Slides("hhh");
        Assert.AreEqual(-1, SlideVisibility.FirstVisibleIndex(s));
        Assert.AreEqual(-1, SlideVisibility.LastVisibleIndex(s));
        Assert.IsFalse(SlideVisibility.HasVisible(s));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, 0, +1, true));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, 0, -1, true));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, -1, +1, false));
    }

    [TestMethod]
    public void EmptyList_ReturnsMinusOne()
    {
        var s = Slides("");
        Assert.AreEqual(-1, SlideVisibility.FirstVisibleIndex(s));
        Assert.AreEqual(-1, SlideVisibility.LastVisibleIndex(s));
        Assert.IsFalse(SlideVisibility.HasVisible(s));
        Assert.AreEqual(-1, SlideVisibility.NextVisibleIndex(s, -1, +1, true));
    }
}

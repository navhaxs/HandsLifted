using HandsLiftedApp.Core.Views;

namespace HandsLiftedApp.Tests.Views;

[TestClass]
public class SlideGridMetricsNotchTests
{
    [TestMethod]
    public void ColumnNotches_FeedingEachNotchToPanelFormulaGivesExactColumns()
    {
        const double W = 900, itemWidth = 290;
        var notches = SlideGridMetrics.ColumnNotches(W, itemWidth);
        Assert.IsTrue(notches.Length > 0);
        // Ascending notches map to columns maxCount..1 descending.
        for (int i = 0; i < notches.Length; i++)
        {
            int expected = notches.Length - i;
            int cols = (int)((W + SlideGridMetrics.Spacing) / (itemWidth * notches[i] / 100 + SlideGridMetrics.Spacing));
            Assert.AreEqual(expected, cols, $"notch {i} = {notches[i]}");
        }
    }

    [TestMethod]
    public void ColumnNotches_AreAscendingAndDistinct()
    {
        var notches = SlideGridMetrics.ColumnNotches(1200, 290);
        for (int i = 1; i < notches.Length; i++)
            Assert.IsTrue(notches[i] > notches[i - 1]);
    }

    [TestMethod]
    public void ColumnNotches_NarrowWidth_StillHasOneNotchThatFits()
    {
        var notches = SlideGridMetrics.ColumnNotches(100, 290);
        Assert.AreEqual(1, notches.Length);
        Assert.IsTrue(290 * notches[0] / 100 <= 100);
    }

    [TestMethod]
    public void ColumnNotches_NeverGoBelowMinSlotWidth()
    {
        var notches = SlideGridMetrics.ColumnNotches(900, 290);
        Assert.AreEqual(6, notches.Length);
        Assert.IsTrue(290 * notches[0] / 100 >= SlideGridMetrics.MinSlotWidth);
    }

    [TestMethod]
    public void ColumnNotches_UsesMaxColumns()
    {
        var notches = SlideGridMetrics.ColumnNotches(3000, 290, 8);
        Assert.IsTrue(notches.Length <= 8);
    }

    [TestMethod]
    public void ColumnNotches_UltrawideReachesDefaultMaxColumns()
    {
        var notches = SlideGridMetrics.ColumnNotches(3400, 290);
        Assert.AreEqual(SlideGridMetrics.DefaultMaxColumns, notches.Length);
    }

    [TestMethod]
    public void NearestNotch_PicksClosest()
    {
        var n = new[] { 50.0, 75, 100 };
        Assert.AreEqual(75, SlideGridMetrics.NearestNotch(n, 70));
        Assert.AreEqual(100, SlideGridMetrics.NearestNotch(n, 90));
    }
}

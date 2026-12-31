using HandsLiftedApp.Rendering.Builders;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class CustomSlideTextFitTests
{
    private static TextElementSnapshot Text(string text, int w, int h, float ratio) => new(
        0, 0, w, h, text, "Arial", FontWeight: 400, Italic: false, Underline: false, FontSize: 100, LineHeight: 120,
        TextAlign.Left, VerticalAlign.Top, SKColors.White, SKColors.Transparent, AutofitMinRatio: ratio);

    private static (float Size, IReadOnlyList<LayoutLine> Lines) Fit(TextElementSnapshot el)
    {
        using var font = CustomSlideTextLayout.CreateFont(el);
        using var typeface = font.Typeface;
        return (font.Size, CustomSlideTextLayout.Layout(el, font));
    }

    [TestMethod]
    public void Off_KeepsTheSize() =>
        Assert.AreEqual(100f, Fit(Text("A fairly long line of words here", 400, 100, ratio: 0)).Size);

    [TestMethod]
    public void TooWideLine_ShrinksUntilItNoLongerWraps()
    {
        var (size, lines) = Fit(Text("A fairly long line of words", 900, 600, ratio: 0.3f));
        Assert.IsTrue(size < 100f);
        Assert.AreEqual(1, lines.Count);
    }

    [TestMethod]
    public void TooManyLines_ShrinksToTheBoxHeight_AndScalesLineHeight()
    {
        var (size, lines) = Fit(Text("one\ntwo\nthree\nfour", 900, 300, ratio: 0.3f));
        Assert.IsTrue(4 * size * 1.2f <= 300);
        Assert.AreEqual(size * 1.2f, lines[1].Baseline - lines[0].Baseline, 0.5f);
    }

    [TestMethod]
    public void NeverBelowTheMinimum_ThenWraps()
    {
        var (size, lines) = Fit(Text("A very long line that cannot possibly fit in this narrow box", 300, 900, ratio: 0.8f));
        Assert.AreEqual(80f, size);
        Assert.IsTrue(lines.Count > 1);
    }

    [TestMethod]
    public void RatioAboveOne_NeverGrowsOrShrinks() =>
        Assert.AreEqual(100f, Fit(Text("A fairly long line of words here", 400, 100, ratio: 2f)).Size);

    [TestMethod]
    public void NegativeRatio_IsOff() =>
        Assert.AreEqual(100f, Fit(Text("A fairly long line of words here", 400, 100, ratio: -1f)).Size);

    [TestMethod]
    public void EmptyBox_StopsAtTheMinimum()
    {
        Assert.AreEqual(50f, Fit(Text("Words", 0, 0, ratio: 0.5f)).Size);
        var tiny = Fit(Text("Words", 1, 1, ratio: 0.001f)).Size;
        Assert.IsTrue(tiny > 0f && tiny < 1f, $"size {tiny}");
    }
}

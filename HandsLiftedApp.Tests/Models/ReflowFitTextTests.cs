using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering.Builders;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class ReflowFitTextTests
{
    private static TextElement Box(int width = 100000, bool autofit = false) => new()
    {
        Width = width, Height = 400, FontSize = 100, LineHeightEm = 1,
        AutofitEnabled = autofit, AutofitMinFontSizeRatio = 0.5M
    };

    private static void Pages(TextElement box, string text, params string[] expected) =>
        CollectionAssert.AreEqual(expected, ReflowFit.Pages(box, new[] { text }).ToArray());

    private static int WidthOf(TextElement box, string text)
    {
        using var font = CustomSlideTextLayout.CreateFont(box.ToSnapshot() with { AutofitMinRatio = 0 });
        var width = (int)font.MeasureText(text) + 1;
        font.Typeface?.Dispose();
        return width;
    }

    [TestMethod]
    public Task Warning_SaysWhatIsWrong() => DispatcherTestThread.Run(() =>
    {
        Assert.IsNull(ReflowFit.Warning(Box(), "a\nb\nc\nd"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(), "a\nb\nc\nd\ne"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(width: 10), "word"), "wider than the box");
        Assert.IsNull(ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne"), "80% is fine");
        Assert.AreEqual("Shrunk to 64%", ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne\nf"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne\nf\ng\nh\ni"));
        Assert.IsNull(ReflowFit.Warning(Box(), ""));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task BreakPoints_AreTakenInOrderOfPreference() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(), "a\n\nb.\nc\nd", "a", "b.\nc\nd");                 // blank line
        Pages(Box(), "a\nb.\nc\nd\ne", "a\nb.", "c\nd\ne");             // sentence end over a later line end
        Pages(Box(), "a\nb\nc\nd\ne", "a\nb\nc\nd", "e");               // line end, as full as it goes
        Pages(Box(width: 10), "one two, three four five", "one two,", "three four five");   // clause
        Pages(Box(width: 10), "one two three four five six", "one two three four", "five six");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task TextThatFits_IsLeftExactlyAsItIs() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(), "  a  b \n", "  a  b \n");
        Pages(Box(autofit: true), "  a  b \n", "  a  b \n");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task TextWithoutWords_IsNeverRemoved() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(), " \n\n\n\n\n\n ", " \n\n\n\n\n\n ");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ExistingBreaks_AreKeptWhereTheyCanBe() => DispatcherTestThread.Run(() =>
    {
        CollectionAssert.AreEqual(new[] { "a\nb", "c\nd\ne" },
            ReflowFit.Pages(Box(), new[] { "a\nb", "c\nd\ne" }).ToArray());
        CollectionAssert.AreEqual(new[] { "a\nb\nc" }, ReflowFit.Pages(Box(), new[] { "a\nb", "c" }).ToArray());
        // the break between them counts as a blank line, so two two-line slides are one line too many
        CollectionAssert.AreEqual(new[] { "a\nb", "c\nd" },
            ReflowFit.Pages(Box(), new[] { "a\nb", "c\nd" }).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Autofit_LongLinesAreBroken_AtClausesFirst() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(width: 10, autofit: true), "one two three", "one\ntwo\nthree");

        var box = Box(autofit: true);
        box.Width = WidthOf(box, "one two, three");
        Pages(box, "one two, three four", "one two,\nthree four");
        return Task.CompletedTask;
    });

    // autofit measures the spaces of a typed line, so none may be left around an added break or at a line's end
    [TestMethod]
    public Task Autofit_BrokenLinesHaveNoStraySpaces() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(width: 10, autofit: true), "one   two   ", "one\ntwo");

        var box = Box(autofit: true);
        box.Width = WidthOf(box, "one two");
        Pages(box, "one two          ", "one two");
        Assert.IsNull(ReflowFit.Warning(box, ReflowFit.Pages(box, new[] { "one two          " })[0]));
        return Task.CompletedTask;
    });

    // autofit counts a line of spaces, although nothing is drawn for it: uncounted, the page would be drawn shrunk
    [TestMethod]
    public Task Autofit_LinesOfSpacesTakeRoom() => DispatcherTestThread.Run(() =>
    {
        var box = Box(autofit: true);
        Pages(box, "a\nb\n \n \n \nc\nd", "a\nb", "c\nd");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ABoxShorterThanOneLine_IsLeftAlone() => DispatcherTestThread.Run(() =>
    {
        var box = Box();
        box.Height = 50;
        Pages(box, "one two three", "one two three");
        return Task.CompletedTask;
    });
}

using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering.Builders;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static HandsLiftedApp.Tests.TestSupport.ReflowBlocks;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class ReflowFitTests
{
    // four lines of 100 pt fit
    private static Group Lines(params string[] texts)
    {
        var g = Block(texts);
        foreach (var i in Enumerable.Range(0, texts.Length))
        {
            var box = Box(g, i);
            box.Width = 100000;
            box.FontSize = 100;
            box.LineHeightEm = 1;
        }

        return g;
    }

    private static string[] Words(Group g) =>
        string.Join(" ", Texts(g)).Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries);

    // Lines, in boxes as wide as this many Chinese characters
    private static Group Narrow(int characters, bool autofit, params string[] texts)
    {
        var g = Lines(texts);
        foreach (var i in Enumerable.Range(0, texts.Length))
        {
            var box = Box(g, i);
            box.AutofitEnabled = autofit;
            box.AutofitMinFontSizeRatio = 0.99m;
            using var font = CustomSlideTextLayout.CreateFont(box.ToSnapshot() with { Text = "" });
            box.Width = (int)Math.Ceiling(font.MeasureText(new string('一', characters)));
            font.Typeface?.Dispose();
        }

        return g;
    }

    [DataTestMethod]
    // after Chinese punctuation rather than later between two characters
    [DataRow(8, "一二三，四五六七八九", "一二三，\n四五六七八九")]
    [DataRow(8, "一二三。四五六七八九", "一二三。\n四五六七八九")]
    [DataRow(8, "一二三\u3000四五六七八九", "一二三\u3000\n四五六七八九")]
    // between characters where there is nothing better
    [DataRow(4, "一二三四五六七八九十", "一二三四\n五六七八\n九十")]
    // no line starts with closing punctuation or ends with an opening one
    [DataRow(4, "一二三四。五", "一二三\n四。五")]
    [DataRow(4, "一二三「四五」", "一二三\n「四五」")]
    // English words stay whole
    [DataRow(4, "一二三hello四", "一二三\nhello四")]
    public Task Fit_BreaksChinese(int width, string text, string expected) => DispatcherTestThread.Run(() =>
    {
        foreach (var autofit in new[] { false, true })
        {
            var g = Narrow(width, autofit, text);

            ReflowFit.FitAll(g);

            Assert.AreEqual(expected, string.Join("|", Texts(g)), $"autofit {autofit}");
            Assert.AreEqual(0, ReflowFit.FitAll(g), "a second Fit");
        }

        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SplitToFit_SpreadsChineseOverSlides() => DispatcherTestThread.Run(() =>
    {
        var text = "一二三四五六七八九十甲乙丙丁戊己庚辛壬癸";
        foreach (var autofit in new[] { false, true })
        {
            var g = Narrow(4, autofit, text);

            Assert.AreEqual(2, ReflowFit.SplitToFit(g, 0), $"autofit {autofit}");

            CollectionAssert.AreEqual(new[] { "一二三四\n五六七八\n九十甲乙\n丙丁戊己", "庚辛壬癸" }, Texts(g));
            Assert.AreEqual(0, ReflowFit.FitAll(g));
        }

        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SplitToFit_AddsCopiesBelow_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1\n2\n3\n4\n5\n6\n7\n8\n9", "next");
        var first = Slide(g, 0);

        Assert.AreEqual(3, ReflowFit.SplitToFit(g, 0));

        CollectionAssert.AreEqual(new[] { "1\n2\n3\n4", "5\n6\n7\n8", "9", "next" }, Texts(g));
        Assert.AreSame(first, Slide(g, 0));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1\n2\n3\n4\n5\n6\n7\n8\n9", "next" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SplitToFit_LeavesALockedRowAlone() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1");
        g.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = "a.png" });

        Assert.AreEqual(0, ReflowFit.SplitToFit(g, 1));
        Assert.IsFalse(g.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_MergesSpares_AndIsIdempotent() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1", "2", "3\n4\n5\n6\n7");

        Assert.IsTrue(ReflowFit.FitAll(g) > 0);
        CollectionAssert.AreEqual(new[] { "1\n2", "3\n4\n5\n6", "7" }, Texts(g));
        var after = Texts(g);

        Assert.AreEqual(0, ReflowFit.FitAll(g));
        CollectionAssert.AreEqual(after, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1", "2", "3\n4\n5\n6\n7" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "the second Fit recorded nothing");
        return Task.CompletedTask;
    });

    // a blank line that has to be a break stays one: the next pass sees a slide break, which counts the same
    [TestMethod]
    public Task FitAll_ABlankLineBreak_StaysABreak() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("a\nb\n\nc\nd");

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "a\nb", "c\nd" }, Texts(g));
        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_DoesNotMergeVerses_WhenTheTextStillNeedsSlides() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("A\nB\n\nC\nD\n\nE\nF\nG\nH");

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "A\nB", "C\nD", "E\nF\nG\nH" }, Texts(g));
        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    // "a" and "b" join, which leaves room on that slide for "c": the blank line between b and c must survive it
    [TestMethod]
    public Task FitAll_KeepsABlankLine_OnASlideThatGainedRoomByAMerge() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("a", "b\n\nc\n\nd\ne\nf\ng");

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "a\nb\n\nc", "d\ne\nf\ng" }, Texts(g));
        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    // a slide break reads as one blank line afterwards, so a wider gap cannot be worth more than one: counted as two,
    // this would break into two slides that the next Fit joins
    [TestMethod]
    public Task FitAll_SeveralBlankLines_CountAsOne() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("a\nb\n\n\nc");

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "a\nb\n\nc" }, Texts(g));
        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    // the first pass ends a slide at "a.", which leaves the next one short enough to join it
    [TestMethod]
    public Task FitAll_AShortSlideAfterASentence_IsSettledTheFirstTime() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("a.\nb\nc d e f g h");
        Box(g, 0).Width = 10;

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "a.\nb", "c d e f", "g h" }, Texts(g));
        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_RemovesSlidesThatAreNoLongerNeeded() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1", "2", "3");
        Assert.AreEqual(3, ReflowFit.FitAll(g)); // one rewritten, two removed
        CollectionAssert.AreEqual(new[] { "1\n2\n3" }, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1", "2", "3" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_StopsAtWalls() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("heading", "1", "2", "", "3", "4", "5", "6");
        Box(g, 0).FontSize = 120;                                      // another style
        g.Items[4].IsHidden = g.Items[5].IsHidden = true;              // hidden flag
        g.Items.Insert(7, new MediaGroupItem.MediaItem { SourceMediaFilePath = "a.png" }); // before "6"

        ReflowFit.FitAll(g);

        var shape = g.Items.Select(i => SlideReflow.MainBox(i)?.Text ?? "(media)").ToArray();
        CollectionAssert.AreEqual(new[] { "heading", "1\n2", "", "3\n4", "5", "(media)", "6" }, shape);
        Assert.IsTrue(g.Items[3].IsHidden);
        return Task.CompletedTask;
    });

    // the same two boxes, but the words are in a different one: joining them would move words between boxes
    [TestMethod]
    public Task FitAll_DoesNotJoinSlidesWhoseMainBoxDiffers() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("", "");
        foreach (var i in new[] { 0, 1 })
        {
            Box(g, i).Role = TextRole.None;
            Slide(g, i).SlideElements.Add(new TextElement { Width = 10, Height = 10 });
        }

        var first = (TextElement)Slide(g, 0).SlideElements[0];
        var second = (TextElement)Slide(g, 1).SlideElements[1];
        ((TextElement)Slide(g, 0).SlideElements[1]).FromTheme = false;
        // slide 2: the big box is the theme's, so the small one is its main box
        var big = (TextElement)Slide(g, 1).SlideElements[0];
        big.FromTheme = true;
        first.Text = "one";
        second.Width = 100000;
        second.Height = 400;
        var small = (TextElement)Slide(g, 0).SlideElements[1];
        small.Width = 100000;
        small.Height = 400;
        small.FontSize = second.FontSize = 100;
        second.Text = "two";

        Assert.AreEqual(0, ReflowFit.FitAll(g));
        Assert.AreEqual(2, g.Items.Count);
        return Task.CompletedTask;
    });

    // the drawing code wraps on spaces only, so a long tabbed line could never be broken
    [TestMethod]
    public Task FitAll_TurnsTabsIntoSpaces_WhereTheTextDoesNotFit() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("Hallelujah\tHallelujah\tHallelujah\tHallelujah", "a\tb");
        Box(g, 0).Width = Box(g, 1).Width = 700;

        ReflowFit.FitAll(g);

        Assert.IsTrue(Texts(g).Select((t, i) => ReflowFit.Warning(Box(g, i), t)).All(w => w == null));
        Assert.IsTrue(Texts(g)[^1].EndsWith("a\tb"), "text that fits keeps its tabs");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_LeavesASlideItDoesNotJoinOrSplit_Untouched() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("  1\n2\n3\n4", "\n\nlower", "  5\n6\n7\n8");

        Assert.AreEqual(0, ReflowFit.FitAll(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_KeepsIndentationWhenItJoinsSlides() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("  1. one\n", "  2. two");

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "  1. one\n  2. two" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_TreatsTheSameNumberWrittenDifferentlyAsTheSame() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1", "2");
        Box(g, 0).LineHeightEm = 1.20m;
        Box(g, 1).LineHeightEm = 0;
        Box(g, 1).LineHeightEm = 1.2m;
        Box(g, 0).AutofitMinFontSizeRatio = 0.60m;
        Box(g, 1).AutofitMinFontSizeRatio = 0;
        Box(g, 1).AutofitMinFontSizeRatio = 0.6m;

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(new[] { "1\n2" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_KeepsEveryWord() => DispatcherTestThread.Run(() =>
    {
        const string text = "The Lord is my shepherd; I shall not want.\nHe makes me lie down in green pastures.";
        var g = Block(text, "He leads me beside still waters.");
        var words = Words(g);

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(words, Words(g));
        return Task.CompletedTask;
    });

    // Random words, breaks, box sizes and autofit (seeded, so a failure repeats): no word or capital ever changes,
    // and neither Fit nor Split to fit finds anything to do a second time.
    [TestMethod]
    public Task Fit_KeepsWordsAndSettles_OnAnyText() => DispatcherTestThread.Run(() =>
    {
        string[] words = { "a", "I", "of", "Grace,", "sweet.", "the", "Lord;", "amazing", "St.", "sound!\"",
            "Supercalifragilisticexpialidocious" };
        string[] gaps = { " ", " ", " ", " ", "  ", "\n", "\n", "\n\n", "\n \n", "\n\n\n", "\t", " \n" };
        int[] widths = { 10, 250, 500, 900, 100000 };
        var random = new Random(1);

        string Text()
        {
            var text = new StringBuilder(random.Next(8) == 0 ? "  " : "");
            var count = random.Next(1, 25);
            for (var i = 0; i < count; i++)
            {
                if (i > 0) text.Append(gaps[random.Next(gaps.Length)]);
                text.Append(words[random.Next(words.Length)]);
            }

            if (random.Next(6) == 0) text.Append(gaps[random.Next(gaps.Length)]);
            return text.ToString();
        }

        for (var n = 0; n < 300; n++)
        {
            var texts = Enumerable.Range(0, random.Next(1, 5)).Select(_ => Text()).ToArray();
            var width = widths[random.Next(widths.Length)];
            var height = random.Next(1, 7) * 100;
            var autofit = random.Next(2) == 0;

            Group Make()
            {
                var g = Lines(texts);
                foreach (var i in Enumerable.Range(0, texts.Length))
                {
                    var box = Box(g, i);
                    box.Width = width;
                    box.Height = height;
                    box.AutofitEnabled = autofit;
                    box.AutofitMinFontSizeRatio = 0.5M;
                }

                return g;
            }

            var what = $"case {n}, width {width}, height {height}, autofit {autofit}: " +
                       string.Join(" | ", texts.Select(t => t.Replace("\n", "\\n").Replace("\t", "\\t")));

            var fitted = Make();
            var before = Words(fitted);
            ReflowFit.FitAll(fitted);
            CollectionAssert.AreEqual(before, Words(fitted), what);
            var after = Texts(fitted);
            Assert.AreEqual(0, ReflowFit.FitAll(fitted), "second Fit, " + what);
            CollectionAssert.AreEqual(after, Texts(fitted), what);
            for (var i = 0; i < fitted.Items.Count; i++)
                Assert.AreEqual(0, ReflowFit.SplitToFit(fitted, i), $"Split to fit after Fit, slide {i}, {what}");

            var split = Make();
            var added = split.Items.Count;
            ReflowFit.SplitToFit(split, 0);
            added = split.Items.Count - added;
            CollectionAssert.AreEqual(before, Words(split), what);
            for (var i = 0; i <= added; i++)
                Assert.AreEqual(0, ReflowFit.SplitToFit(split, i), $"second Split to fit, slide {i}, {what}");
        }

        return Task.CompletedTask;
    });
}

using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static HandsLiftedApp.Tests.TestSupport.ReflowBlocks;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class SlideReflowTests
{
    [TestMethod]
    public Task MergeWarning_SpeaksUpWhenWordsChangeVisibility() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one", "two");
        Assert.IsNull(SlideReflow.MergeWarning(g, 0), "both shown");
        g.Items[0].IsHidden = g.Items[1].IsHidden = true;
        Assert.IsNull(SlideReflow.MergeWarning(g, 0), "both hidden");

        g.Items[1].IsHidden = false;
        StringAssert.Contains(SlideReflow.MergeWarning(g, 0), "will no longer be shown");

        g.Items[0].IsHidden = false;
        g.Items[1].IsHidden = true;
        StringAssert.Contains(SlideReflow.MergeWarning(g, 0), "will be shown");

        Box(g, 1).Text = "";
        Assert.IsNull(SlideReflow.MergeWarning(g, 0), "no words move");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task MergeWarning_SaysBothWhatIsLostAndWhatChangesVisibility() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one", "two");
        g.Items[1].IsHidden = true;
        Slide(g, 1).SlideElements.Add(new ImageElement { FilePath = "cross.png" });

        var warning = SlideReflow.MergeWarning(g, 0)!;

        StringAssert.StartsWith(warning, "Merging these slides removes the picture \"cross.png\". ");
        StringAssert.Contains(warning, "will be shown");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Split_MakesACopyBelow_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one\ntwo", "last");
        g.Items[0].IsHidden = true;
        Slide(g, 0).SlideElements.Add(new ImageElement { FilePath = "logo.png", Width = 50, Height = 50 });

        SlideReflow.Split(g, 0, 4);

        CollectionAssert.AreEqual(new[] { "one", "two", "last" }, Texts(g));
        Assert.IsTrue(g.Items[1].IsHidden, "the copy keeps the hidden flag");
        Assert.AreEqual(2, Slide(g, 1).SlideElements.Count);
        Assert.AreEqual((TextRole.Body, 90), (Box(g, 1).Role, Box(g, 1).FontSize));
        Assert.AreNotSame(Box(g, 0), Box(g, 1));

        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "one\ntwo", "last" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "one step");
        g.UndoStack.Redo();
        CollectionAssert.AreEqual(new[] { "one", "two", "last" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Split_AtEitherEnd_LeavesOneSideEmpty() => DispatcherTestThread.Run(() =>
    {
        var g = Block("abc");
        SlideReflow.Split(g, 0, 0);
        CollectionAssert.AreEqual(new[] { "", "abc" }, Texts(g));
        SlideReflow.Split(g, 1, 99);
        CollectionAssert.AreEqual(new[] { "", "abc", "" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Merge_JoinsIntoTheUpperSlide_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one", "two", "three");
        var survivor = Slide(g, 0);

        var at = SlideReflow.Merge(g, 0);

        Assert.AreEqual(4, at);
        CollectionAssert.AreEqual(new[] { "one\ntwo", "three" }, Texts(g));
        Assert.AreSame(survivor, Slide(g, 0));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "one", "two", "three" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "one step");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Merge_WithAnEmptyBox_AddsNoLineBreak() => DispatcherTestThread.Run(() =>
    {
        var g = Block("", "two");
        Assert.AreEqual(0, SlideReflow.Merge(g, 0));
        CollectionAssert.AreEqual(new[] { "two" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task WouldLose_NamesOnlyWhatTheSurvivorLacks() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a", "b");
        Assert.AreEqual(0, SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).Count);

        Slide(g, 0).SlideElements.Add(new ImageElement { FilePath = "same.png" });
        Slide(g, 1).SlideElements.Add(new ImageElement { FilePath = "same.png" });
        Slide(g, 1).SlideElements.Add(new ImageElement { FilePath = "cross.png" });
        Slide(g, 1).SlideElements.Add(new TextElement { Text = "CCLI 123\nmore" });
        Slide(g, 1).SlideElements.Add(new TextElement { Text = "", BackgroundArgb = ArgbColor.Transparent });
        Slide(g, 1).BackgroundGraphicFilePath = "sky.jpg";

        CollectionAssert.AreEquivalent(
            new[] { "the picture \"cross.png\"", "the text box \"CCLI 123\"", "the background picture \"sky.jpg\"" },
            SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task WouldLose_NamesAnEmptyFilledBoxTheSurvivorLacks() => DispatcherTestThread.Run(() =>
    {
        TextElement Band() => new()
            { Text = "", X = 0, Y = 900, Width = 1920, Height = 180, BackgroundArgb = ArgbColor.Black };

        var g = Block("a", "b");
        Slide(g, 1).SlideElements.Add(Band());
        CollectionAssert.AreEqual(new[] { "an empty filled box" },
            SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).ToArray());

        Slide(g, 0).SlideElements.Add(Band());
        Assert.AreEqual(0, SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).Count, "the survivor has the same band");

        Slide(g, 1).SlideElements.Add(Band());
        Assert.AreEqual(1, SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).Count, "one band does not stand in for two");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SetText_IsOneStep_AndIgnoresLineEndingStyle() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a\nb");
        Assert.IsFalse(SlideReflow.SetText(g, 0, "a\r\nb"));
        Assert.IsFalse(g.UndoStack.CanUndo);
        Assert.IsTrue(SlideReflow.SetText(g, 0, "changed"));
        g.UndoStack.Undo();
        Assert.AreEqual("a\nb", Box(g, 0).Text);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddTextBox_AndAddSlide_GiveATypableSlide() => DispatcherTestThread.Run(() =>
    {
        var g = new Group();
        g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        Assert.IsNull(SlideReflow.MainBox(g.Items[0]));

        SlideReflow.AddTextBox(g, 0);
        var box = Box(g, 0);
        Assert.AreEqual((50, 80, 1820, 920), (box.X, box.Y, box.Width, box.Height));
        g.UndoStack.Undo();
        Assert.IsNull(SlideReflow.MainBox(g.Items[0]));

        SlideReflow.AddSlide(g);
        Assert.AreEqual(2, g.Items.Count);
        Assert.IsNotNull(SlideReflow.MainBox(g.Items[1]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddBlankBelow_CopiesTheSlide_WithoutItsText() => DispatcherTestThread.Run(() =>
    {
        var g = Block("keep");
        SlideReflow.AddBlankBelow(g, 0);
        CollectionAssert.AreEqual(new[] { "keep", "" }, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "keep" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task MainBox_IsNullForMedia() => DispatcherTestThread.Run(() =>
    {
        Assert.IsNull(SlideReflow.MainBox(new MediaGroupItem.MediaItem()));
        return Task.CompletedTask;
    });
}

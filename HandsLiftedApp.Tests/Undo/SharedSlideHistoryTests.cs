using System;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class SharedSlideHistoryTests
{
    private static CustomSlide Slide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = text, X = 10, Y = 10, Width = 400, Height = 200 });
        return slide;
    }

    private static TextElement Box(CustomSlide slide) => (TextElement)slide.SlideElements[0];

    [TestMethod]
    public Task EditsOfTwoSlides_UndoInOrder() => DispatcherTestThread.Run(() =>
    {
        var stack = new UndoStack();
        CustomSlide a = Slide("a"), b = Slide("b");
        using var ra = new CustomSlideEditRecorder(stack, a, sharedStack: true);
        using var rb = new CustomSlideEditRecorder(stack, b, sharedStack: true);

        Box(a).Text = "a2";
        Box(b).Text = "b2";

        stack.Undo();
        Assert.AreEqual(("a2", "b"), (Box(a).Text, Box(b).Text));
        stack.Undo();
        Assert.AreEqual(("a", "b"), (Box(a).Text, Box(b).Text));
        stack.Redo();
        stack.Redo();
        Assert.AreEqual(("a2", "b2"), (Box(a).Text, Box(b).Text));
        return Task.CompletedTask;
    });

    // both are "Edit Text" of element 0, well inside the merge window
    [TestMethod]
    public Task QuickEditsOfTwoSlides_DoNotMerge() => DispatcherTestThread.Run(() =>
    {
        var clock = new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var stack = new UndoStack(() => clock, TimeSpan.FromSeconds(1.5));
        CustomSlide a = Slide("a"), b = Slide("b");
        using var ra = new CustomSlideEditRecorder(stack, a, sharedStack: true);
        using var rb = new CustomSlideEditRecorder(stack, b, sharedStack: true);

        Box(a).Text = "a2";
        Box(b).Text = "b2";
        stack.Undo();

        Assert.AreEqual("a2", Box(a).Text, "the second slide's step swallowed the first's");
        Assert.AreEqual("b", Box(b).Text);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ExternalEdit_KeepsTheSharedHistory_AndRefreshesTheBaseline() => DispatcherTestThread.Run(() =>
    {
        var stack = new UndoStack();
        var slide = Slide("one");
        using var recorder = new CustomSlideEditRecorder(stack, slide, sharedStack: true);
        Box(slide).Text = "typed";

        var action = SlideEditsAction.Run(new[] { slide }, s => Box(s).X = 300, "Apply Theme", out _);
        stack.Record(action!);
        Box(slide).Text = "after";

        stack.Undo();
        Assert.AreEqual(("typed", 300), (Box(slide).Text, Box(slide).X));
        stack.Undo();
        Assert.AreEqual(("typed", 10), (Box(slide).Text, Box(slide).X));
        stack.Undo();
        Assert.AreEqual("one", Box(slide).Text);
        return Task.CompletedTask;
    });
}

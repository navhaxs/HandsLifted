using System.Threading.Tasks;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Views;

[TestClass]
public class SlideElementCommandsTests
{
    [TestMethod]
    public Task Duplicate_CopiesAllTextStylesIncludingItalic() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var src = new TextElement { Text = "Hi", X = 100, Y = 100, Width = 300, Height = 80, Italic = true, Underline = true };
        slide.SlideElements.Add(src);

        var copy = SlideElementCommands.Duplicate(slide, src) as TextElement;

        Assert.IsNotNull(copy);
        Assert.AreNotSame(src, copy);
        Assert.AreEqual("Hi", copy.Text);
        Assert.IsTrue(copy.Italic);
        Assert.IsTrue(copy.Underline);
        Assert.AreEqual(120, copy.X);
        Assert.AreEqual(120, copy.Y);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SetRole_MovesTheRoleFromTheOtherBox() => DispatcherTestThread.Run(() =>
    {
        var a = new TextElement { Role = TextRole.Title };
        var b = new TextElement { Role = TextRole.Body };
        var c = new TextElement();
        var slide = new CustomSlide();
        foreach (var e in new[] { a, b, c }) slide.SlideElements.Add(e);

        SlideElementCommands.SetRole(slide, b, TextRole.Title);
        Assert.AreEqual(TextRole.None, a.Role);
        Assert.AreEqual(TextRole.Title, b.Role);

        // any number of boxes can have no role
        c.Role = TextRole.Copyright;
        SlideElementCommands.SetRole(slide, b, TextRole.None);
        Assert.AreEqual(TextRole.None, b.Role);
        Assert.AreEqual(TextRole.Copyright, c.Role);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SetBody_LeavesAtMostOneBodyBox() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var a = new TextElement { Role = TextRole.Body };
        var b = new TextElement();
        var title = new TextElement { Role = TextRole.Title };
        slide.SlideElements.Add(a);
        slide.SlideElements.Add(b);
        slide.SlideElements.Add(title);

        SlideElementCommands.SetBody(slide, b, true);
        Assert.AreEqual(TextRole.None, a.Role);
        Assert.AreEqual(TextRole.Body, b.Role);
        Assert.AreEqual(TextRole.Title, title.Role);

        SlideElementCommands.SetBody(slide, b, false);
        Assert.AreEqual(TextRole.None, b.Role);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Duplicate_DropsTheRole() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var src = new TextElement { Role = TextRole.Body };
        slide.SlideElements.Add(src);

        var copy = (TextElement)SlideElementCommands.Duplicate(slide, src)!;

        Assert.AreEqual(TextRole.None, copy.Role);
        Assert.AreEqual(TextRole.Body, src.Role);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Duplicate_ClampsInsideSlide() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var src = new TextElement { X = slide.SlideWidth - 300, Y = slide.SlideHeight - 80, Width = 300, Height = 80 };
        slide.SlideElements.Add(src);

        var copy = SlideElementCommands.Duplicate(slide, src)!;

        Assert.AreEqual(slide.SlideWidth - 300, copy.X);
        Assert.AreEqual(slide.SlideHeight - 80, copy.Y);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Duplicate_PlacesCopyInFrontOfSource() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var a = new TextElement { Text = "a" };
        var b = new TextElement { Text = "b" };
        slide.SlideElements.Add(a);
        slide.SlideElements.Add(b);

        var copy = SlideElementCommands.Duplicate(slide, b)!;

        Assert.AreEqual(3, slide.SlideElements.Count);
        Assert.AreSame(a, slide.SlideElements[0]);
        Assert.AreSame(copy, slide.SlideElements[1]);
        Assert.AreSame(b, slide.SlideElements[2]);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Delete_Null_ReturnsFalse() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        Assert.IsFalse(SlideElementCommands.Delete(slide, null));
        Assert.IsFalse(SlideElementCommands.Delete(slide, new TextElement()));
        var el = new TextElement();
        slide.SlideElements.Add(el);
        Assert.IsTrue(SlideElementCommands.Delete(slide, el));
        Assert.AreEqual(0, slide.SlideElements.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task BringForward_AtFront_ReturnsFalse() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var a = new TextElement();
        var b = new TextElement();
        slide.SlideElements.Add(a);
        slide.SlideElements.Add(b);

        Assert.IsFalse(SlideElementCommands.BringForward(slide, a));
        Assert.IsTrue(SlideElementCommands.BringForward(slide, b));
        Assert.AreSame(b, slide.SlideElements[0]);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SendBackward_SwapsWithNextElement() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        var a = new TextElement();
        var b = new TextElement();
        slide.SlideElements.Add(a);
        slide.SlideElements.Add(b);

        Assert.IsTrue(SlideElementCommands.SendBackward(slide, a));
        Assert.AreSame(b, slide.SlideElements[0]);
        Assert.AreSame(a, slide.SlideElements[1]);
        Assert.IsFalse(SlideElementCommands.SendBackward(slide, a));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Nudge_Null_ReturnsFalse() => DispatcherTestThread.Run(() =>
    {
        Assert.IsFalse(SlideElementCommands.Nudge(null, 1, 1));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Nudge_MovesByDelta() => DispatcherTestThread.Run(() =>
    {
        var el = new TextElement { X = 10, Y = 20 };
        Assert.IsTrue(SlideElementCommands.Nudge(el, -3, 5));
        Assert.AreEqual(7, el.X);
        Assert.AreEqual(25, el.Y);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddText_StartsWithAUsableBoxSize() => DispatcherTestThread.Run(() =>
    {
        // the model's 100x100 default only fits "Te" at the default 90pt font size
        var el = SlideElementCommands.AddText(new CustomSlide());

        Assert.AreEqual(SlideElementCommands.DefaultTextWidth, el.Width);
        Assert.AreEqual(SlideElementCommands.DefaultTextHeight, el.Height);
        Assert.IsTrue(el.Width >= 1000 && el.Height >= 200, "box is big enough for a line or two at the default font size");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddText_IsCentredAndFrontmost() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = "existing" });

        var el = SlideElementCommands.AddText(slide);

        Assert.AreSame(el, slide.SlideElements[0]);
        Assert.AreEqual("Text", el.Text);
        Assert.AreEqual(slide.SlideWidth / 2 - el.Width / 2, el.X);
        Assert.AreEqual(slide.SlideHeight / 2 - el.Height / 2, el.Y);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddText_HasNoFill() => DispatcherTestThread.Run(() =>
    {
        var el = SlideElementCommands.AddText(new CustomSlide());

        Assert.AreEqual(HandsLiftedApp.Data.Data.Models.Types.ArgbColor.Transparent, el.BackgroundArgb);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddImage_IsCentredAndFrontmost() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement());

        var el = SlideElementCommands.AddImage(slide);

        Assert.AreSame(el, slide.SlideElements[0]);
        Assert.AreEqual(slide.SlideWidth / 2 - el.Width / 2, el.X);
        return Task.CompletedTask;
    });
}

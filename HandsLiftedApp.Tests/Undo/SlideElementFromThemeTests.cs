using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Serialization;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class SlideElementFromThemeTests
{
    private static string ToXml(CustomSlide slide)
    {
        using var writer = new StringWriter();
        new XmlSerializer(typeof(CustomSlide)).Serialize(writer, slide);
        return writer.ToString();
    }

    private static CustomSlide FromXml(string xml)
    {
        using var reader = new StringReader(xml);
        return (CustomSlide)new XmlSerializer(typeof(CustomSlide)).Deserialize(reader)!;
    }

    private static CustomSlide SlideWith(params SlideElement[] elements)
    {
        var slide = new CustomSlide();
        foreach (var element in elements) slide.SlideElements.Add(element);
        return slide;
    }

    [TestMethod]
    public Task FromTheme_SurvivesXmlRoundTrip() => DispatcherTestThread.Run(() =>
    {
        var slide = SlideWith(new TextElement { Text = "Header", FromTheme = true },
            new ImageElement { FilePath = "logo.png", FromTheme = true });

        var loaded = FromXml(ToXml(slide));

        Assert.AreEqual(2, loaded.SlideElements.Count);
        Assert.IsTrue(loaded.SlideElements.All(e => e.FromTheme));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task UnmarkedElements_WriteNothingAboutIt() => DispatcherTestThread.Run(() =>
    {
        var slide = SlideWith(new TextElement { Text = "Mine" }, new ImageElement { FilePath = "logo.png" });

        Assert.IsFalse(ToXml(slide).Contains("FromTheme"));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DeleteThenUndo_KeepsTheMark() => DispatcherTestThread.Run(() =>
    {
        var slide = SlideWith(new TextElement { Text = "Mine" },
            new TextElement { Text = "Header", FromTheme = true },
            new ImageElement { FilePath = "logo.png", FromTheme = true });
        var stack = new UndoStack();
        using var recorder = new CustomSlideEditRecorder(stack, slide);

        SlideElementCommands.Delete(slide, slide.SlideElements[2]);
        stack.Undo();
        SlideElementCommands.Delete(slide, slide.SlideElements[1]);
        stack.Undo();

        CollectionAssert.AreEqual(new[] { false, true, true },
            slide.SlideElements.Select(e => e.FromTheme).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Duplicate_IsYours() => DispatcherTestThread.Run(() =>
    {
        var slide = SlideWith(new ImageElement { FilePath = "logo.png", FromTheme = true });

        var copy = SlideElementCommands.Duplicate(slide, slide.SlideElements[0])!;

        Assert.IsFalse(copy.FromTheme);
        Assert.IsTrue(slide.SlideElements[1].FromTheme);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SettingARole_MakesTheBoxYours_AndUndoGivesTheMarkBack() => DispatcherTestThread.Run(() =>
    {
        var box = new TextElement { Text = "Header", FromTheme = true };
        var slide = SlideWith(box);
        var stack = new UndoStack();
        using var recorder = new CustomSlideEditRecorder(stack, slide);

        using (recorder.BeginBatch("Format Text"))
            SlideElementCommands.SetRole(slide, box, TextRole.Body);

        Assert.IsFalse(box.FromTheme);
        stack.Undo();
        Assert.IsTrue(box.FromTheme);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ABoxWithTextThatLosesItsRole_IsYours() => DispatcherTestThread.Run(() =>
    {
        var typed = new TextElement { Text = "Header", Role = TextRole.Header, FromTheme = true };
        var empty = new TextElement { Text = "", Role = TextRole.Copyright, FromTheme = true };
        var mine = new TextElement { Text = "Mine" };
        var slide = SlideWith(typed, empty, mine);

        SlideElementCommands.SetRole(slide, mine, TextRole.Header);

        Assert.AreEqual(TextRole.None, typed.Role);
        Assert.IsFalse(typed.FromTheme);

        // nothing typed into it: still the theme's to remove
        SlideElementCommands.SetRole(slide, mine, TextRole.Copyright);

        Assert.AreEqual(TextRole.None, empty.Role);
        Assert.IsTrue(empty.FromTheme);
        return Task.CompletedTask;
    });
}

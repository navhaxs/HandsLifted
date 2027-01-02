using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class ApplyThemeTests
{
    private string _dir = "";
    private string _library = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ApplyThemeTests_" + Guid.NewGuid().ToString("N"));
        _library = Path.Combine(_dir, "library");
        Directory.CreateDirectory(_library);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Task Run(Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    private static CustomSlide SlideWith(params SlideElement[] elements)
    {
        var slide = new CustomSlide();
        foreach (var element in elements) slide.SlideElements.Add(element);
        return slide;
    }

    private static TextElement Box(string text) =>
        new() { Text = text, X = 10, Y = 20, Width = 400, Height = 200, FontSize = 40 };

    // a General theme whose Slide layout is a body box with art behind it
    private static BaseSlideTheme Theme(string art = "behind.png", string? background = null)
    {
        var layout = SlideWith(
            new TextElement { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 },
            new ImageElement { FilePath = art, X = 1, Y = 2, Width = 30, Height = 40 });
        layout.BackgroundArgb = ArgbColor.Parse("#ff102030");
        layout.BackgroundGraphicFilePath = background;

        var theme = new BaseSlideTheme { Type = SlideThemeType.General };
        theme.SetLayouts(layout, null, null, null, null);
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static List<CustomSlide> ThreeSlides() => new()
    {
        SlideWith(Box("one")),
        SlideWith(Box("two")),
        SlideWith(new ImageElement { FilePath = "photo.png", Width = 100, Height = 100 }),
    };

    private int Apply(UndoStack stack, IReadOnlyList<CustomSlide> slides, BaseSlideTheme theme) =>
        SlideThemeApply.Execute(stack, slides, theme, ThemeLayoutKind.Slide, _library);

    private static List<SlideSnapshot> Snapshots(IEnumerable<CustomSlide> slides) =>
        slides.Select(SlideSnapshot.Of).ToList();

    private static TextElement Body(CustomSlide slide) =>
        slide.SlideElements.OfType<TextElement>().Single(t => t.Role == TextRole.Body);

    private string OutsideFile(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, name);
        return path;
    }

    [TestMethod]
    public Task Apply_IsOneUndoStepForAllSlides() => Run(() =>
    {
        var stack = new UndoStack();
        var slides = ThreeSlides();
        var theme = Theme();
        var before = Snapshots(slides);

        Assert.AreEqual(2, Apply(stack, slides, theme));
        var after = Snapshots(slides);
        CollectionAssert.AreNotEqual(before, after);
        Assert.AreEqual("Apply Theme", stack.UndoDescription);

        Assert.IsTrue(stack.Undo());
        CollectionAssert.AreEqual(before, Snapshots(slides));
        Assert.IsFalse(stack.CanUndo);

        Assert.IsTrue(stack.Redo());
        CollectionAssert.AreEqual(after, Snapshots(slides));
    });

    [TestMethod]
    public Task SecondApply_ChangesAndRecordsNothing() => Run(() =>
    {
        var stack = new UndoStack();
        var slides = ThreeSlides();
        var theme = Theme();
        Apply(stack, slides, theme);
        stack.Clear();

        Assert.AreEqual(0, Apply(stack, slides, theme));
        Assert.IsFalse(stack.CanUndo);
    });

    [TestMethod]
    public Task Apply_EmptiesTheSlideEditorsHistoryAndAddsNoStepToIt() => Run(() =>
    {
        var stack = new UndoStack();
        var slide = SlideWith(Box("one"));
        var theme = Theme();
        var own = new UndoStack();
        using var recorder = new CustomSlideEditRecorder(own, slide);
        ((TextElement)slide.SlideElements[0]).Text = "edited";
        Assert.IsTrue(own.CanUndo);

        Apply(stack, new[] { slide }, theme);
        Assert.IsFalse(own.CanUndo);
        Assert.IsFalse(own.CanRedo);

        stack.Undo();
        Assert.IsFalse(own.CanUndo);
        stack.Redo();
        Assert.IsFalse(own.CanUndo);

        Body(slide).Text = "later";
        Assert.IsTrue(own.CanUndo);
        own.Undo();
        Assert.AreEqual("edited", Body(slide).Text);
    });

    [TestMethod]
    public Task ApplyThatChangesNothing_KeepsTheSlideEditorsHistory() => Run(() =>
    {
        var stack = new UndoStack();
        var slide = SlideWith(Box("one"));
        var theme = Theme();
        Apply(stack, new[] { slide }, theme);
        var own = new UndoStack();
        using var recorder = new CustomSlideEditRecorder(own, slide);
        Body(slide).Text = "edited";

        Assert.AreEqual(0, Apply(stack, new[] { slide }, theme));

        Assert.IsTrue(own.CanUndo);
        own.Undo();
        Assert.AreEqual("one", Body(slide).Text);
    });

    [TestMethod]
    public Task TextTypedAfterApplying_SurvivesUndoAndRedo() => Run(() =>
    {
        var stack = new UndoStack();
        var slide = SlideWith(Box("one"));
        Apply(stack, new[] { slide }, Theme());
        Body(slide).Text = "typed later";

        stack.Undo();
        Assert.AreEqual("one", ((TextElement)slide.SlideElements.Single()).Text);
        stack.Redo();
        Assert.AreEqual("typed later", Body(slide).Text);
    });

    [TestMethod]
    public Task ImagesOutsideTheLibrary_AreCopiedIntoIt() => Run(() =>
    {
        var art = OutsideFile("art.png");
        var background = OutsideFile("background.png");
        var slide = SlideWith(Box("one"));

        Apply(new UndoStack(), new[] { slide }, Theme(art, background));

        var images = Path.Combine(_library, "Media", "Images");
        Assert.AreEqual(Path.Combine(images, "background.png"), slide.BackgroundGraphicFilePath);
        Assert.AreEqual(Path.Combine(images, "art.png"),
            slide.SlideElements.OfType<ImageElement>().Single().FilePath);
        Assert.IsTrue(File.Exists(Path.Combine(images, "art.png")));
        Assert.IsTrue(File.Exists(Path.Combine(images, "background.png")));
    });

    [TestMethod]
    public Task BuiltInImages_AreLeftAlone() => Run(() =>
    {
        const string art = "avares://HandsLiftedApp.Core/Assets/DefaultTheme/logo-default.png";
        var slide = SlideWith(Box("one"));

        var changed = SlideThemeApply.Execute(new UndoStack(), new[] { slide }, Theme(art, art),
            ThemeLayoutKind.Slide, null);

        Assert.AreEqual(1, changed);
        Assert.AreEqual(art, slide.BackgroundGraphicFilePath);
        Assert.AreEqual(art, slide.SlideElements.OfType<ImageElement>().Single().FilePath);
    });

    [TestMethod]
    public Task NoMediaLibrary_ThrowsAndChangesNothing() => Run(() =>
    {
        var theme = Theme(OutsideFile("art.png"));
        var stack = new UndoStack();
        var slides = ThreeSlides();
        var before = Snapshots(slides);

        Assert.ThrowsException<MediaLibraryNotConfiguredException>(() =>
            SlideThemeApply.Execute(stack, slides, theme, ThemeLayoutKind.Slide, null));

        CollectionAssert.AreEqual(before, Snapshots(slides));
        Assert.IsFalse(stack.CanUndo);
    });
}

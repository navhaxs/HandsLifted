using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library;

[TestClass]
public class SlideThemeApplierTests
{
    private static Task Run(System.Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    // index 0 is frontmost
    private static CustomSlide SlideWith(params SlideElement[] elements)
    {
        var slide = new CustomSlide();
        foreach (var element in elements) slide.SlideElements.Add(element);
        return slide;
    }

    private static TextElement Box(string text, TextRole role = TextRole.None, int width = 400, int height = 200) =>
        new() { Text = text, Role = role, X = 10, Y = 20, Width = width, Height = height, FontSize = 40 };

    private static TextElement Placeholder(TextRole role, int y) => new()
    {
        Role = role, X = 100, Y = y, Width = 1700, Height = 300, FontSize = 72, FontFamilyAsText = "Georgia",
        FontWeight = SlideFontWeight.Bold, Italic = true, TextAlignment = SlideTextAlignment.Right,
        VerticalAlignment = SlideVerticalAlignment.Bottom, ForegroundArgb = ArgbColor.Parse("#ffff0000"),
        BackgroundArgb = ArgbColor.Parse("#80000000"), LineHeightEm = 1.5m, ShadowEnabled = true,
        ShadowOffsetX = 3, ShadowOffsetY = 4, ShadowBlurRadius = 5, ShadowArgb = ArgbColor.Parse("#ff00ff00"),
        AutofitEnabled = true, AutofitMinFontSizeRatio = 0.25m,
    };

    private static ImageElement Art(string path) => new() { FilePath = path, X = 1, Y = 2, Width = 30, Height = 40 };

    private static CustomSlide LayoutWith(params SlideElement[] elements)
    {
        var slide = SlideWith(elements);
        slide.BackgroundArgb = ArgbColor.Parse("#ff102030");
        slide.BackgroundGraphicFilePath = "background.png";
        slide.BackgroundOpacity = 60;
        return slide;
    }

    private static LayoutSnapshot Resolve(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        Dispatcher.UIThread.RunJobs();
        return ThemeLayouts.Resolve(theme.ToSnapshot(), kind);
    }

    private static BaseSlideTheme SongTheme()
    {
        var theme = new BaseSlideTheme { Type = SlideThemeType.SongTheme };
        theme.SetLayouts(null,
            LayoutWith(Placeholder(TextRole.Title, 100), Placeholder(TextRole.Copyright, 700)),
            LayoutWith(Art("front.png"), Placeholder(TextRole.Body, 250), Art("behind.png")),
            null, null);
        return theme;
    }

    private static BaseSlideTheme ScriptureTheme()
    {
        var theme = new BaseSlideTheme { Type = SlideThemeType.ScriptureTheme };
        theme.SetLayouts(null, null, null,
            LayoutWith(Placeholder(TextRole.Header, 50), Placeholder(TextRole.Body, 250)),
            LayoutWith(Placeholder(TextRole.Body, 100)));
        return theme;
    }

    private static TextElement Text(CustomSlide slide, TextRole role) =>
        slide.SlideElements.OfType<TextElement>().Single(t => t.Role == role);

    [TestMethod]
    public Task DefaultKind_FollowsTheThemeType() => Run(() =>
    {
        Assert.AreEqual(ThemeLayoutKind.Slide, SlideThemeApplier.DefaultKind(SlideThemeType.General));
        Assert.AreEqual(ThemeLayoutKind.Stanza, SlideThemeApplier.DefaultKind(SlideThemeType.SongTheme));
        Assert.AreEqual(ThemeLayoutKind.FollowingSlides,
            SlideThemeApplier.DefaultKind(SlideThemeType.ScriptureTheme));
    });

    [TestMethod]
    public Task FindBody_PrefersTheRole_ThenTheLargestBoxOfYourOwn() => Run(() =>
    {
        var body = Box("body", TextRole.Body, 100, 100);
        var title = Box("title", TextRole.Title, 100, 100);
        var large = Box("large", width: 1000, height: 500);
        var small = Box("small", width: 100, height: 100);
        var theirs = Box("theme", width: 1900, height: 1000);
        theirs.FromTheme = true;

        Assert.AreSame(body, SlideThemeApplier.FindBody(SlideWith(large, title, body), ThemeLayoutKind.Stanza));
        Assert.AreSame(title, SlideThemeApplier.FindBody(SlideWith(large, body, title), ThemeLayoutKind.SongTitle));
        Assert.AreSame(body, SlideThemeApplier.FindBody(SlideWith(large, body), ThemeLayoutKind.SongTitle));
        Assert.AreSame(title, SlideThemeApplier.FindBody(SlideWith(large, title), ThemeLayoutKind.Stanza));
        Assert.AreSame(large, SlideThemeApplier.FindBody(SlideWith(theirs, small, large), ThemeLayoutKind.Stanza));
    });

    [TestMethod]
    public Task ASlideWithNoTextOfItsOwn_IsLeftAlone() => Run(() =>
    {
        var layout = Resolve(SongTheme(), ThemeLayoutKind.Stanza);
        var themeText = Box("theme");
        themeText.FromTheme = true;
        foreach (var slide in new[]
                 {
                     SlideWith(Art("mine.png")),
                     SlideWith(Box("h", TextRole.Header), Box("c", TextRole.Copyright), themeText),
                 })
        {
            var before = SlideSnapshot.Of(slide);

            Assert.IsFalse(SlideThemeApplier.Apply(slide, layout, ThemeLayoutKind.Stanza));

            Assert.AreEqual(before, SlideSnapshot.Of(slide));
        }
    });

    [TestMethod]
    public Task TheBody_KeepsItsText_AndTakesThePlaceholdersPositionAndStyle() => Run(() =>
    {
        var box = Box("Amazing grace");
        var slide = SlideWith(box);

        Assert.IsTrue(SlideThemeApplier.Apply(slide, Resolve(SongTheme(), ThemeLayoutKind.Stanza),
            ThemeLayoutKind.Stanza));

        Assert.AreSame(box, Text(slide, TextRole.Body));
        Assert.AreEqual("Amazing grace", box.Text);
        Assert.IsFalse(box.FromTheme);
        var expected = Placeholder(TextRole.Body, 250);
        expected.Text = "Amazing grace";
        Assert.AreEqual(SlideSnapshot.Of(SlideWith(expected)), SlideSnapshot.Of(SlideWith(Copy(box))));
    });

    // the element alone, so that two can be compared through a snapshot
    private static SlideElement Copy(SlideElement element) => ElementState.Of(element).Create();

    [TestMethod]
    public Task Background_IsCopied() => Run(() =>
    {
        var slide = SlideWith(Box("text"));

        SlideThemeApplier.Apply(slide, Resolve(SongTheme(), ThemeLayoutKind.Stanza), ThemeLayoutKind.Stanza);

        Assert.AreEqual(ArgbColor.Parse("#ff102030"), slide.BackgroundArgb);
        Assert.AreEqual("background.png", slide.BackgroundGraphicFilePath);
        Assert.AreEqual(60, slide.BackgroundOpacity);
    });

    [TestMethod]
    public Task Art_GoesInFrontOrBehind_AndYourOwnThingsAreUntouched() => Run(() =>
    {
        var mineImage = Art("mine.png");
        var box = Box("body", width: 1000, height: 500);
        var note = Box("note", width: 100, height: 100);
        var slide = SlideWith(mineImage, box, note);
        var untouched = SlideSnapshot.Of(SlideWith(Copy(mineImage), Copy(note)));

        SlideThemeApplier.Apply(slide, Resolve(SongTheme(), ThemeLayoutKind.Stanza), ThemeLayoutKind.Stanza);

        var elements = slide.SlideElements;
        Assert.AreEqual(5, elements.Count);
        Assert.AreEqual("front.png", ((ImageElement)elements[0]).FilePath);
        Assert.AreSame(mineImage, elements[1]);
        Assert.AreSame(box, elements[2]);
        Assert.AreSame(note, elements[3]);
        Assert.AreEqual("behind.png", ((ImageElement)elements[4]).FilePath);
        CollectionAssert.AreEqual(new[] { true, false, false, false, true },
            elements.Select(e => e.FromTheme).ToArray());
        Assert.AreEqual(untouched, SlideSnapshot.Of(SlideWith(Copy(mineImage), Copy(note))));
    });

    [TestMethod]
    public Task ApplyingTwice_DoesNotDuplicate_EvenAfterAThemeImageWasMoved() => Run(() =>
    {
        foreach (var (theme, kind) in new[]
                 {
                     (SongTheme(), ThemeLayoutKind.Stanza), (SongTheme(), ThemeLayoutKind.SongTitle),
                     (ScriptureTheme(), ThemeLayoutKind.FirstSlide),
                 })
        {
            var layout = Resolve(theme, kind);
            var slide = SlideWith(Art("mine.png"), Box("text"));
            SlideThemeApplier.Apply(slide, layout, kind);
            var once = SlideSnapshot.Of(slide);

            if (slide.SlideElements[0] is { FromTheme: true } art) art.X += 50;
            SlideThemeApplier.Apply(slide, layout, kind);

            Assert.AreEqual(once, SlideSnapshot.Of(slide), kind.ToString());
        }
    });

    [TestMethod]
    public Task SongTitle_ThenStanza_AnEmptyCopyrightBoxComesAndGoes() => Run(() =>
    {
        var theme = SongTheme();
        var box = Box("Amazing grace");
        var slide = SlideWith(box);

        SlideThemeApplier.Apply(slide, Resolve(theme, ThemeLayoutKind.SongTitle), ThemeLayoutKind.SongTitle);

        Assert.AreEqual(TextRole.Title, box.Role);
        var copyright = Text(slide, TextRole.Copyright);
        Assert.AreEqual("", copyright.Text);
        Assert.IsTrue(copyright.FromTheme);
        Assert.AreEqual(700, copyright.Y);

        SlideThemeApplier.Apply(slide, Resolve(theme, ThemeLayoutKind.Stanza), ThemeLayoutKind.Stanza);

        Assert.AreEqual(TextRole.Body, box.Role);
        Assert.AreEqual("Amazing grace", box.Text);
        Assert.IsFalse(slide.SlideElements.OfType<TextElement>().Any(t => t.Role == TextRole.Copyright));
    });

    [TestMethod]
    public Task ACopyrightBoxYouTypedInto_Stays() => Run(() =>
    {
        var theme = SongTheme();
        var slide = SlideWith(Box("Amazing grace"));
        SlideThemeApplier.Apply(slide, Resolve(theme, ThemeLayoutKind.SongTitle), ThemeLayoutKind.SongTitle);
        var copyright = Text(slide, TextRole.Copyright);
        copyright.Text = "John Newton";

        SlideThemeApplier.Apply(slide, Resolve(theme, ThemeLayoutKind.Stanza), ThemeLayoutKind.Stanza);

        Assert.AreSame(copyright, Text(slide, TextRole.Copyright));
        Assert.AreEqual("John Newton", copyright.Text);
    });

    [TestMethod]
    public Task FirstSlide_AddsAnEmptyHeader() => Run(() =>
    {
        var box = Box("In the beginning");
        var slide = SlideWith(box);

        SlideThemeApplier.Apply(slide, Resolve(ScriptureTheme(), ThemeLayoutKind.FirstSlide),
            ThemeLayoutKind.FirstSlide);

        Assert.AreEqual(TextRole.Body, box.Role);
        var header = Text(slide, TextRole.Header);
        Assert.AreEqual("", header.Text);
        Assert.IsTrue(header.FromTheme);
    });

    [TestMethod]
    public Task ALayoutWithNoBodyBox_LeavesYourTextWhereItIs() => Run(() =>
    {
        var theme = new BaseSlideTheme();
        theme.SetLayouts(LayoutWith(Art("front.png")), null, null, null, null);
        var box = Box("text");
        var slide = SlideWith(box);
        var before = SlideSnapshot.Of(SlideWith(Copy(box)));

        Assert.IsTrue(SlideThemeApplier.Apply(slide, Resolve(theme, ThemeLayoutKind.Slide), ThemeLayoutKind.Slide));

        Assert.AreEqual(before, SlideSnapshot.Of(SlideWith(Copy(box))));
        Assert.AreEqual("background.png", slide.BackgroundGraphicFilePath);
        Assert.AreEqual(2, slide.SlideElements.Count);
    });
}

using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using HandsLiftedApp.Rendering.Builders;

namespace HandsLiftedApp.Rendering.Tests;

/// <summary>Song and song title slides take their geometry and style from a theme's saved layout boxes.</summary>
[TestClass]
public class LayoutBuilderTests
{
    private const float Em = 1.2f;

    private static ThemeSnapshot Theme(ThemeLayoutSet? layouts = null) => new(
        FontFamily: "Arial", FontWeight: 400, Italic: false,
        FontSize: 90, LineHeight: 108, LineHeightEm: Em,
        TextColor: SKColors.White, TextAlign: TextAlign.Center,
        AutofitEnabled: false, AutofitMinFontSizeRatio: 0.5f,
        TitleFontSize: 100, CopyrightFontSize: 40,
        TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center, CopyrightTextAlign: TextAlign.Center,
        Shadow: null, BackgroundColor: SKColors.Navy, BackgroundOpacity: 100, BackgroundGraphicPath: null)
    {
        Layouts = layouts
    };

    private static PlaceholderItem Box(PlaceholderRole role, SKRect rect, float size = 50,
        TextAlign align = TextAlign.Left, VerticalAlign vertical = VerticalAlign.Bottom,
        bool underline = false, SKColor? fill = null, float autofit = 0) =>
        new(role, rect, new TextElementSnapshot(
            (int)rect.Left, (int)rect.Top, (int)rect.Width, (int)rect.Height, "", "Arial", 400, false, underline,
            (int)size, (int)(size * Em), align, vertical, SKColors.Yellow, fill ?? SKColors.Transparent,
            null, autofit), size, Em);

    private static ArtItem Art(string file) => new(new ImageElementSnapshot(10, 20, 30, 40, file));

    private static LayoutSnapshot Layout(params LayoutItem[] items) => new(SKColors.Green, 100, null, items);

    private static SlideRenderSpec Song(string? text, params LayoutItem[] items) =>
        SongSlideSpecBuilder.Build(text, Theme(new ThemeLayoutSet(Stanza: Layout(items))), false);

    private static SlideRenderSpec Title(string? title, string? copyright, params LayoutItem[] items) =>
        SongTitleSlideSpecBuilder.Build(title, copyright, Theme(new ThemeLayoutSet(SongTitle: Layout(items))), false);

    private static List<TextLineElement> Lines(SlideRenderSpec spec) => spec.Elements.OfType<TextLineElement>().ToList();

    private const string Long = "one two three four five six seven eight nine ten eleven twelve thirteen fourteen";

    // ── Song lyrics ────────────────────────────────────────────────────────────

    [TestMethod]
    public void Song_WrapsInsideTheBodyBox_AndEndsAtItsBottom()
    {
        var spec = Song(Long, Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 400), underline: true));

        var lines = Lines(spec);
        Assert.IsTrue(lines.Count > 1);
        foreach (var line in lines)
        {
            Assert.AreEqual(100f, line.Bounds.Left, 0.01f);
            Assert.IsTrue(line.Bounds.Right <= 900.01f, $"right {line.Bounds.Right}");
            Assert.AreEqual(SKColors.Yellow, line.Color);
            Assert.AreEqual(50f, line.FontSize);
            Assert.IsTrue(line.Underline);
        }
        Assert.AreEqual(500f, lines[^1].Bounds.Bottom, 0.01f);
        Assert.AreEqual(new SolidBackground(SKColors.Green), spec.Background);
    }

    [TestMethod]
    public void Song_AutofitBox_ShrinksToFitItsHeight()
    {
        var spec = Song("aa\nbb\ncc\ndd", Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 160), autofit: 0.1f));

        Assert.IsTrue(Lines(spec)[0].FontSize < 50f);
        Assert.IsTrue(Lines(spec)[0].Bounds.Top >= 99.9f);
    }

    [TestMethod]
    public void Song_ArtKeepsItsPlaceAroundTheText()
    {
        var spec = Song("Hello", Art("below.png"),
            Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 400)), Art("above.png"));

        Assert.AreEqual(3, spec.Elements.Count);
        Assert.AreEqual("below.png", ((ImageElementSnapshot)((ArtElement)spec.Elements[0]).Element).FilePath);
        Assert.IsInstanceOfType(spec.Elements[1], typeof(TextLineElement));
        Assert.AreEqual("above.png", ((ImageElementSnapshot)((ArtElement)spec.Elements[2]).Element).FilePath);
    }

    [TestMethod]
    public void Song_FilledBox_PaintsItsFillUnderTheText()
    {
        var spec = Song("Hello", Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 400), fill: SKColors.Red));

        var fill = (TextElementSnapshot)((ArtElement)spec.Elements[0]).Element;
        Assert.AreEqual("", fill.Text);
        Assert.AreEqual(SKColors.Red, fill.Background);
        Assert.AreEqual(SKRect.Create(100, 100, 800, 400), spec.Elements[0].Bounds);
        Assert.IsInstanceOfType(spec.Elements[1], typeof(TextLineElement));
    }

    [TestMethod]
    public void Song_LayoutWithoutBody_StillShowsTheLyrics()
    {
        var spec = Song("Hello", Art("logo.png"));

        Assert.IsInstanceOfType(spec.Elements[0], typeof(ArtElement));
        var line = Lines(spec).Single();
        Assert.AreEqual(960f, line.Bounds.MidX, 0.01f);
        Assert.AreEqual(540f, line.Bounds.MidY, 0.01f);
    }

    [TestMethod]
    public void Song_BlankText_StillShowsTheArt()
    {
        var spec = Song("", Art("logo.png"), Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 400)));

        Assert.AreEqual(1, spec.Elements.Count);
        Assert.IsInstanceOfType(spec.Elements[0], typeof(ArtElement));
    }

    // ── Song title ─────────────────────────────────────────────────────────────

    private static readonly SKRect TitleRect = SKRect.Create(100, 300, 800, 700);

    [TestMethod]
    public void Title_BottomAligned_StopsAboveACopyrightBelowIt()
    {
        var spec = Title("Title", "Copy",
            Box(PlaceholderRole.Title, TitleRect),
            Box(PlaceholderRole.Copyright, SKRect.Create(80, 700, 1760, 300), size: 40));

        var lines = Lines(spec);
        float copyrightTop = 1000 - 40 * Em;
        Assert.AreEqual(copyrightTop - 20, lines[0].Bounds.Bottom, 0.01f);
        Assert.AreEqual(copyrightTop, lines[1].Bounds.Top, 0.01f);
        Assert.AreEqual(100f, lines[0].Bounds.Left, 0.01f);
    }

    [TestMethod]
    public void Title_BottomAligned_IgnoresACopyrightBoxAboveIt()
    {
        var spec = Title("Title", "Copy",
            Box(PlaceholderRole.Title, TitleRect),
            Box(PlaceholderRole.Copyright, SKRect.Create(80, 40, 1760, 100), size: 40, vertical: VerticalAlign.Top));

        var lines = Lines(spec);
        Assert.AreEqual(1000f, lines[0].Bounds.Bottom, 0.01f);
        Assert.AreEqual(40f, lines[1].Bounds.Top, 0.01f);
    }

    [TestMethod]
    public void Title_LinesFollowTheLayoutOrder()
    {
        var spec = Title("Title", "Copy",
            Box(PlaceholderRole.Copyright, SKRect.Create(80, 700, 1760, 300), size: 40),
            Art("between.png"),
            Box(PlaceholderRole.Title, TitleRect));

        Assert.AreEqual("Copy", ((TextLineElement)spec.Elements[0]).Text);
        Assert.IsInstanceOfType(spec.Elements[1], typeof(ArtElement));
        Assert.AreEqual("Title", ((TextLineElement)spec.Elements[2]).Text);
    }

    [TestMethod]
    public void Title_LayoutWithoutBoxes_StillShowsBothTexts()
    {
        var spec = Title("Title", "Copy", Art("logo.png"));

        CollectionAssert.AreEqual(new[] { "Title", "Copy" }, Lines(spec).Select(l => l.Text).ToArray());
    }

    [TestMethod]
    public void Title_AutofitBoxes_ShrinkUntilTheWrappedLinesFit()
    {
        var spec = Title(Long, Long,
            Box(PlaceholderRole.Title, SKRect.Create(100, 100, 500, 200), size: 100, autofit: 0.1f),
            Box(PlaceholderRole.Copyright, SKRect.Create(100, 700, 500, 100), size: 80, autofit: 0.1f));

        var title = Lines(spec).Where(l => l.Bounds.Top < 600).ToList();
        var copyright = Lines(spec).Where(l => l.Bounds.Top >= 600).ToList();
        Assert.IsTrue(title[0].FontSize < 100 && title.Count * title[0].FontSize * Em <= 200.01f);
        Assert.IsTrue(copyright[0].FontSize < 80 && copyright.Count * copyright[0].FontSize * Em <= 100.01f);
    }
}

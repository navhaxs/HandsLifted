using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class ThemeLayoutsTests
{
    private const float Em = 1.2f;
    private static readonly SKRect LegacyBody = SKRect.Create(50, 80, 1820, 920);

    private static ThemeSnapshot Theme(ThemeLayoutSet? layouts = null) => new(
        FontFamily: "Arial", FontWeight: 400, Italic: false,
        FontSize: 90, LineHeight: 108, LineHeightEm: Em,
        TextColor: SKColors.White, TextAlign: TextAlign.Left,
        AutofitEnabled: true, AutofitMinFontSizeRatio: 0.5f,
        TitleFontSize: 100, CopyrightFontSize: 45,
        TitleVerticalAlign: VerticalAlign.Bottom, TitleTextAlign: TextAlign.Right, CopyrightTextAlign: TextAlign.Center,
        Shadow: new DropShadowSpec(0, 8, 20, SKColors.Black),
        BackgroundColor: SKColors.Navy, BackgroundOpacity: 40, BackgroundGraphicPath: "bg.png")
    {
        Layouts = layouts
    };

    private static ArtItem Art(string file) => new(new ImageElementSnapshot(10, 20, 30, 40, file));

    // A box as a saved layout holds it: a font and colour that differ from the theme's flat values.
    private static PlaceholderItem Box(PlaceholderRole role, SKRect rect, VerticalAlign vertical = VerticalAlign.Center) =>
        new(role, rect, new TextElementSnapshot(
            (int)rect.Left, (int)rect.Top, (int)rect.Width, (int)rect.Height, "", "Georgia", 300, true, false, 60, 90,
            TextAlign.Right, vertical, SKColors.Yellow, SKColors.Transparent,
            new DropShadowSpec(1, 2, 3, SKColors.Red), 0.5f), 60, 1.5f);

    private static LayoutSnapshot Layout(params LayoutItem[] items) => new(SKColors.Green, 70, "layout.png", items);

    private static PlaceholderItem Find(LayoutSnapshot layout, PlaceholderRole role)
    {
        var box = layout.Find(role);
        Assert.IsNotNull(box, role.ToString());
        return box;
    }

    private static void AssertRect(SKRect expected, SKRect actual)
    {
        Assert.AreEqual(expected.Left, actual.Left, 0.001f, "left");
        Assert.AreEqual(expected.Top, actual.Top, 0.001f, "top");
        Assert.AreEqual(expected.Right, actual.Right, 0.001f, "right");
        Assert.AreEqual(expected.Bottom, actual.Bottom, 0.001f, "bottom");
    }

    // ── Legacy conversion ──────────────────────────────────────────────────────

    [TestMethod]
    [DataRow(ThemeLayoutKind.Stanza)]
    [DataRow(ThemeLayoutKind.Slide)]
    public void Legacy_SlideAndStanza_HaveOneCentredBody(ThemeLayoutKind kind)
    {
        var layout = ThemeLayouts.Resolve(Theme(), kind);

        Assert.AreEqual(SKColors.Navy, layout.BackgroundColor);
        Assert.AreEqual(40, layout.BackgroundOpacity);
        Assert.AreEqual("bg.png", layout.BackgroundGraphicPath);
        Assert.AreEqual(1, layout.Items.Count);
        var body = Find(layout, PlaceholderRole.Body);
        AssertRect(LegacyBody, body.Rect);
        Assert.AreEqual(90f, body.FontSize);
        Assert.AreEqual(Em, body.LineHeightEm);
        Assert.AreEqual(new TextElementSnapshot(50, 80, 1820, 920, "", "Arial", 400, false, false, 90, 108,
            TextAlign.Left, VerticalAlign.Center, SKColors.White, SKColors.Transparent,
            new DropShadowSpec(0, 8, 20, SKColors.Black), 0.5f), body.Style);
    }

    [TestMethod]
    public void Legacy_AutofitOff_HasNoRatio_AndTheLineHeightIsTheThemes()
    {
        var body = Find(ThemeLayouts.Resolve(Theme() with { AutofitEnabled = false, LineHeight = 100 }, ThemeLayoutKind.Stanza),
            PlaceholderRole.Body);

        Assert.AreEqual(0f, body.Style.AutofitMinRatio);
        Assert.AreEqual(100, body.Style.LineHeight);
    }

    [TestMethod]
    public void Legacy_AutofitOnWithZeroRatio_StaysOn()
    {
        var body = Find(ThemeLayouts.Resolve(Theme() with { AutofitMinFontSizeRatio = 0 }, ThemeLayoutKind.Stanza),
            PlaceholderRole.Body);

        Assert.IsTrue(body.Style.AutofitMinRatio > 0, "a ratio of 0 means off on a box");
    }

    [TestMethod]
    public void Legacy_SongTitle()
    {
        var layout = ThemeLayouts.Resolve(Theme(), ThemeLayoutKind.SongTitle);

        var title = Find(layout, PlaceholderRole.Title);
        AssertRect(SKRect.Create(80, 80, 1760, 920), title.Rect);
        Assert.AreEqual(100f, title.FontSize);
        Assert.AreEqual(TextAlign.Right, title.Style.TextAlign);
        Assert.AreEqual(VerticalAlign.Bottom, title.Style.VerticalAlign);
        Assert.AreEqual(0f, title.Style.AutofitMinRatio);
        var copyright = Find(layout, PlaceholderRole.Copyright);
        AssertRect(SKRect.Create(80, 780, 1760, 240), copyright.Rect);
        Assert.AreEqual(45f, copyright.FontSize);
        Assert.AreEqual(1.2f, copyright.LineHeightEm);
        Assert.AreEqual(54, copyright.Style.LineHeight);
        Assert.AreEqual(TextAlign.Center, copyright.Style.TextAlign);
        Assert.AreEqual(VerticalAlign.Bottom, copyright.Style.VerticalAlign);
    }

    [TestMethod]
    public void Legacy_FollowingSlides_IsTopAligned()
    {
        var body = Find(ThemeLayouts.Resolve(Theme(), ThemeLayoutKind.FollowingSlides), PlaceholderRole.Body);

        AssertRect(SKRect.Create(80, 80, 1760, 920), body.Rect);
        Assert.AreEqual(VerticalAlign.Top, body.Style.VerticalAlign);
    }

    [TestMethod]
    public void Legacy_FirstSlide_HasAHeaderAboveTheBody()
    {
        var layout = ThemeLayouts.Resolve(Theme(), ThemeLayoutKind.FirstSlide);

        var headerHeight = 90 * 1.3f * Em;
        var header = Find(layout, PlaceholderRole.Header);
        AssertRect(SKRect.Create(80, 80, 1760, headerHeight), header.Rect);
        Assert.AreEqual(90 * 1.3f, header.FontSize, 0.001f);
        Assert.AreEqual(117, header.Style.FontSize);
        Assert.AreEqual(700, header.Style.FontWeight);
        var body = Find(layout, PlaceholderRole.Body);
        AssertRect(new SKRect(80, 80 + headerHeight + 20, 1840, 1000), body.Rect);
        Assert.AreEqual(400, body.Style.FontWeight);
        Assert.AreEqual(VerticalAlign.Top, body.Style.VerticalAlign);
    }

    [TestMethod]
    public void Legacy_Shrunk_MovesTheBodyUp_ButLeavesSizesAndTheHeaderBoxForTheConsumerToScale()
    {
        var layout = ThemeLayouts.Resolve(Theme(), ThemeLayoutKind.FirstSlide, scale: 0.9f);

        var body = Find(layout, PlaceholderRole.Body);
        Assert.AreEqual(80 + 1.3f * (90 * 0.9f) * Em + 20, body.Rect.Top, 0.001f);
        Assert.AreEqual(90f, body.FontSize);
        var header = Find(layout, PlaceholderRole.Header);
        Assert.AreEqual(90 * 1.3f, header.FontSize, 0.001f);
        Assert.AreEqual(90 * 1.3f * Em, header.Rect.Height, 0.001f);
    }

    [TestMethod]
    public void Justify_BecomesCenter()
    {
        var theme = Theme() with
        {
            TextAlign = TextAlign.Justify, TitleTextAlign = TextAlign.Justify, CopyrightTextAlign = TextAlign.Justify
        };

        foreach (var kind in Enum.GetValues<ThemeLayoutKind>())
            foreach (var box in ThemeLayouts.Resolve(theme, kind).Items.OfType<PlaceholderItem>())
                Assert.AreEqual(TextAlign.Center, box.Style.TextAlign, $"{kind} {box.Role}");
    }

    [TestMethod]
    public void AnEmptyLayoutSet_IsTheLegacyTheme()
    {
        var body = Find(ThemeLayouts.Resolve(Theme(new ThemeLayoutSet()), ThemeLayoutKind.Stanza), PlaceholderRole.Body);

        Assert.AreEqual("Arial", body.Style.FontFamily);
    }

    // ── General themes use the Slide layout only ───────────────────────────────

    [TestMethod]
    public void General_IgnoresTheOtherSavedLayouts()
    {
        var slide = Layout(Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 800)));
        LayoutSnapshot Other() => Layout(Art("other.png"), Box(PlaceholderRole.Body, LegacyBody));
        var theme = Theme(new ThemeLayoutSet(slide, Other(), Other(), Other(), Other())) with { IsGeneral = true };

        Assert.AreSame(slide, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Slide));
        Assert.AreSame(slide, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Stanza));
        foreach (var kind in Enum.GetValues<ThemeLayoutKind>())
        {
            var layout = ThemeLayouts.Resolve(theme, kind);
            Assert.IsFalse(layout.Items.OfType<ArtItem>().Any(), $"{kind} used a saved layout other than Slide");
            Assert.AreEqual(100f, Find(layout, kind == ThemeLayoutKind.SongTitle ? PlaceholderRole.Title
                : PlaceholderRole.Body).Rect.Left, kind == ThemeLayoutKind.SongTitle ? 20f : 0.001f, $"{kind}");
        }
    }

    [TestMethod]
    public void General_WithoutASavedSlide_DerivesEverythingFromWhatTheSlideLayoutShows()
    {
        var stanza = Layout(Box(PlaceholderRole.Body, SKRect.Create(100, 100, 800, 800)));
        var following = Layout(Box(PlaceholderRole.Body, SKRect.Create(300, 300, 800, 600)));
        var theme = Theme(new ThemeLayoutSet(SongTitle: Layout(Art("title.png")), Stanza: stanza,
            FollowingSlides: following)) with { IsGeneral = true };

        // what Slide resolves to today, so the editor's Slide tab and the songs agree
        Assert.AreSame(stanza, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Slide));
        Assert.AreSame(stanza, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Stanza));
        Assert.AreEqual(100f,
            Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.FollowingSlides), PlaceholderRole.Body).Rect.Left);
        Assert.IsFalse(ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle).Items.OfType<ArtItem>().Any());
    }

    [TestMethod]
    public void General_WithNoSlideLayoutToDeriveFrom_IsTheLegacyTheme()
    {
        var theme = Theme(new ThemeLayoutSet(SongTitle: Layout(Art("title.png")))) with { IsGeneral = true };

        var title = ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle);

        Assert.AreEqual("bg.png", title.BackgroundGraphicPath);
        Assert.IsFalse(title.Items.OfType<ArtItem>().Any());
    }

    // ── Saved and derived layouts ──────────────────────────────────────────────

    [TestMethod]
    public void SavedLayouts_AreUsedAsTheyAre()
    {
        LayoutSnapshot New() => Layout(Box(PlaceholderRole.Body, LegacyBody));
        var set = new ThemeLayoutSet(New(), New(), New(), New(), New());
        var theme = Theme(set);

        Assert.AreSame(set.Slide, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Slide));
        Assert.AreSame(set.SongTitle, ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle));
        Assert.AreSame(set.Stanza, ThemeLayouts.Resolve(theme, ThemeLayoutKind.Stanza));
        Assert.AreSame(set.FirstSlide, ThemeLayouts.Resolve(theme, ThemeLayoutKind.FirstSlide, 0.9f));
        Assert.AreSame(set.FollowingSlides, ThemeLayouts.Resolve(theme, ThemeLayoutKind.FollowingSlides, 0.9f));
    }

    [TestMethod]
    public void OnlySlide_StanzaIsIt()
    {
        var slide = Layout(Box(PlaceholderRole.Body, LegacyBody));

        Assert.AreSame(slide, ThemeLayouts.Resolve(Theme(new ThemeLayoutSet(Slide: slide)), ThemeLayoutKind.Stanza));
    }

    [TestMethod]
    public void OnlyStanza_SlideIsIt()
    {
        var stanza = Layout(Box(PlaceholderRole.Body, LegacyBody));

        Assert.AreSame(stanza, ThemeLayouts.Resolve(Theme(new ThemeLayoutSet(Stanza: stanza)), ThemeLayoutKind.Slide));
    }

    [TestMethod]
    public void OnlyStanza_BothScriptureLayoutsComeFromIt()
    {
        var theme = Theme(new ThemeLayoutSet(Stanza: Layout(Box(PlaceholderRole.Body, LegacyBody))));

        foreach (var kind in new[] { ThemeLayoutKind.FirstSlide, ThemeLayoutKind.FollowingSlides })
        {
            var body = Find(ThemeLayouts.Resolve(theme, kind), PlaceholderRole.Body);
            Assert.AreEqual("Georgia", body.Style.FontFamily, kind.ToString());
            Assert.AreEqual(80f, body.Rect.Left, kind.ToString());
            Assert.AreEqual(1840f, body.Rect.Right, kind.ToString());
        }
    }

    [TestMethod]
    public void OnlyFollowingSlides_SlideIsIt()
    {
        var following = Layout(Box(PlaceholderRole.Body, LegacyBody));

        Assert.AreSame(following,
            ThemeLayouts.Resolve(Theme(new ThemeLayoutSet(FollowingSlides: following)), ThemeLayoutKind.Slide));
    }

    [TestMethod]
    public void DerivedScripture_FromAnUnmovedBody_KeepsScriptureMargins()
    {
        var theme = Theme(new ThemeLayoutSet(Slide: Layout(Box(PlaceholderRole.Body, LegacyBody))));

        var following = Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.FollowingSlides), PlaceholderRole.Body);
        AssertRect(SKRect.Create(80, 80, 1760, 920), following.Rect);
        Assert.AreEqual(VerticalAlign.Top, following.Style.VerticalAlign);
        Assert.AreEqual(80, following.Style.X);
        Assert.AreEqual(1760, following.Style.Width);
        var first = Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.FirstSlide), PlaceholderRole.Body);
        Assert.AreEqual(80f, first.Rect.Left);
        Assert.AreEqual(1840f, first.Rect.Right);
        // The Slide layout itself keeps its own margins.
        AssertRect(LegacyBody, Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.Slide), PlaceholderRole.Body).Rect);
    }

    [TestMethod]
    [DataRow(51, 80, 1820, 920, DisplayName = "moved")]
    [DataRow(50, 80, 1800, 920, DisplayName = "resized")]
    public void DerivedScripture_FromAMovedOrResizedBody_UsesItAsItIs(int x, int y, int width, int height)
    {
        var rect = SKRect.Create(x, y, width, height);
        var theme = Theme(new ThemeLayoutSet(Slide: Layout(Box(PlaceholderRole.Body, rect))));

        AssertRect(rect, Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.FollowingSlides), PlaceholderRole.Body).Rect);
        var first = Find(ThemeLayouts.Resolve(theme, ThemeLayoutKind.FirstSlide), PlaceholderRole.Body);
        Assert.AreEqual(rect.Left, first.Rect.Left);
        Assert.AreEqual(rect.Right, first.Rect.Right);
        Assert.AreEqual(rect.Bottom, first.Rect.Bottom);
    }

    [TestMethod]
    public void DerivedFirstSlide_AddsAHeader_AndShortensTheBody()
    {
        var below = Art("below.png");
        var above = Art("above.png");
        var rect = SKRect.Create(100, 100, 800, 600);
        var theme = Theme(new ThemeLayoutSet(Slide: Layout(below, Box(PlaceholderRole.Body, rect), above)));

        var first = ThemeLayouts.Resolve(theme, ThemeLayoutKind.FirstSlide);

        Assert.AreEqual("layout.png", first.BackgroundGraphicPath);
        Assert.AreEqual(4, first.Items.Count);
        Assert.AreSame(below, first.Items[0]);
        Assert.AreSame(above, first.Items[3]);
        var header = Find(first, PlaceholderRole.Header);
        AssertRect(SKRect.Create(100, 100, 800, 60 * 1.3f * 1.5f), header.Rect);
        Assert.AreEqual(60 * 1.3f, header.FontSize, 0.001f);
        Assert.AreEqual(78, header.Style.FontSize);
        Assert.AreEqual(700, header.Style.FontWeight);
        Assert.AreEqual("Georgia", header.Style.FontFamily);
        Assert.AreEqual(VerticalAlign.Top, header.Style.VerticalAlign);
        Assert.AreEqual(0f, header.Style.AutofitMinRatio);
        var body = Find(first, PlaceholderRole.Body);
        AssertRect(new SKRect(100, 100 + 60 * 1.3f * 1.5f + 20, 900, 700), body.Rect);
        Assert.AreEqual(VerticalAlign.Top, body.Style.VerticalAlign);
        Assert.AreEqual((int)MathF.Round(body.Rect.Top), body.Style.Y);
    }

    [TestMethod]
    public void DerivedSongTitle_KeepsBackgroundAndArt_AndTakesTheBodysFontColourAndShadow()
    {
        var below = Art("below.png");
        var above = Art("above.png");
        var theme = Theme(new ThemeLayoutSet(Slide: Layout(below, Box(PlaceholderRole.Body, LegacyBody), above)));

        var layout = ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle);

        Assert.AreEqual(SKColors.Green, layout.BackgroundColor);
        Assert.AreEqual(70, layout.BackgroundOpacity);
        Assert.AreEqual("layout.png", layout.BackgroundGraphicPath);
        Assert.IsNull(layout.Find(PlaceholderRole.Body));
        // The boxes take the Body's place in the draw order.
        Assert.AreEqual(4, layout.Items.Count);
        Assert.AreSame(below, layout.Items[0]);
        Assert.AreSame(above, layout.Items[3]);
        var title = Find(layout, PlaceholderRole.Title);
        AssertRect(SKRect.Create(80, 80, 1760, 920), title.Rect);
        Assert.AreEqual(100f, title.FontSize);
        Assert.AreEqual(TextAlign.Right, title.Style.TextAlign);
        var copyright = Find(layout, PlaceholderRole.Copyright);
        AssertRect(SKRect.Create(80, 780, 1760, 240), copyright.Rect);
        foreach (var style in new[] { title.Style, copyright.Style })
        {
            Assert.AreEqual("Georgia", style.FontFamily);
            Assert.AreEqual(300, style.FontWeight);
            Assert.IsTrue(style.Italic);
            Assert.AreEqual(SKColors.Yellow, style.Foreground);
            Assert.AreEqual(new DropShadowSpec(1, 2, 3, SKColors.Red), style.Shadow);
        }
    }

    [TestMethod]
    public void DerivedSongTitle_FromALayoutWithNoBody_StillHasItsBoxes()
    {
        var theme = Theme(new ThemeLayoutSet(Slide: Layout(Art("a.png"))));

        var layout = ThemeLayouts.Resolve(theme, ThemeLayoutKind.SongTitle);

        Assert.AreEqual("Arial", Find(layout, PlaceholderRole.Title).Style.FontFamily);
        Find(layout, PlaceholderRole.Copyright);
        Assert.IsInstanceOfType<ArtItem>(layout.Items[0]);
    }

    [TestMethod]
    public void OnlySongTitle_ScriptureIsStillTheLegacyLayout_AtTheShrunkScale()
    {
        var theme = Theme(new ThemeLayoutSet(SongTitle: Layout(Box(PlaceholderRole.Title, LegacyBody))));

        var first = ThemeLayouts.Resolve(theme, ThemeLayoutKind.FirstSlide, scale: 0.9f);

        Assert.AreEqual(80 + 1.3f * (90 * 0.9f) * Em + 20, Find(first, PlaceholderRole.Body).Rect.Top, 0.001f);
    }
}

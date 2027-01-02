using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using HandsLiftedApp.Rendering.Builders;

namespace HandsLiftedApp.Rendering.Tests;

/// <summary>
/// Golden-image tests of the rendering library: each builds a spec from hand-made snapshots (no Avalonia, no live theme)
/// and renders it with <see cref="SlideRenderer"/>; the result is compared with a committed baseline in <c>Golden/</c>.
/// The snapshot values mirror what a new app theme produces (see <see cref="Theme"/>), so a baseline is also what the app
/// draws. Baselines are created/refreshed with UPDATE_GOLDENS=1 (see <see cref="GoldenImage"/>); look at the PNGs.
/// </summary>
[TestClass]
public class SlideGoldenImageTests
{
    private const string Font = "Arial";

    /// <summary>The golden theme: Arial 90, white on #14213d, with the default drop shadow and autofit that a new theme has.</summary>
    private static ThemeSnapshot Theme(Func<ThemeSnapshot, ThemeSnapshot>? configure = null)
    {
        var theme = new ThemeSnapshot(
            FontFamily: Font, FontWeight: 400, Italic: false,
            FontSize: 90, LineHeight: 108, LineHeightEm: 1.2f,
            TextColor: SKColors.White, TextAlign: TextAlign.Center,
            AutofitEnabled: true, AutofitMinFontSizeRatio: 0.5f,
            TitleFontSize: 100, CopyrightFontSize: 45,
            TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center, CopyrightTextAlign: TextAlign.Center,
            Shadow: new DropShadowSpec(0, 8, 20, SKColors.Black),
            BackgroundColor: new SKColor(0x14, 0x21, 0x3d), BackgroundOpacity: 100, BackgroundGraphicPath: null);
        return configure?.Invoke(theme) ?? theme;
    }

    private static void Check(string name, SlideRenderSpec spec, SlideRenderSpec? previous = null, float progress = 1f)
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(spec, 1920, 1080, previous, progress);
        GoldenImage.AssertMatches(name, bitmap);
    }

    // A deterministic picture (no fonts involved) for image backgrounds / image elements.
    private static string MakeTestImage(string fileName, int width, int height)
    {
        var path = Path.Combine(Path.GetTempPath(), "HandsLiftedGolden", fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bmp = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(width, height),
                new[] { new SKColor(230, 80, 40), new SKColor(40, 90, 220) }, null, SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private const string Lyrics = "Amazing grace, how sweet the sound\nThat saved a wretch like me";

    // ── Song lyric slides ──────────────────────────────────────────────────────

    [TestMethod]
    public void Song_TwoLines_Centered() =>
        Check("song-two-lines", SongSlideSpecBuilder.Build(Lyrics, Theme(), hasMotionBackground: false));

    [TestMethod]
    public void Song_LongLine_WordWraps()
    {
        const string text = "Oh the deep, deep love of Jesus, vast, unmeasured, boundless, free, rolling as a mighty ocean in its fullness over me";
        Check("song-wrapped", SongSlideSpecBuilder.Build(text, Theme(t => t with { FontSize = 80, LineHeight = 96 }), false));
    }

    [TestMethod]
    public void Song_Autofit_ShrinksToFit()
    {
        const string text = "Line one of a long verse\nLine two of a long verse\nLine three of a long verse\nLine four of a long verse\nLine five of a long verse\nLine six of a long verse";
        var theme = Theme(t => t with { FontSize = 160, LineHeight = 192, AutofitEnabled = true });
        Check("song-autofit", SongSlideSpecBuilder.Build(text, theme, false));
    }

    [TestMethod]
    public void Song_RightAligned_WithDropShadow()
    {
        var theme = Theme(t => t with { TextAlign = TextAlign.Right, Shadow = new DropShadowSpec(5, 5, 8, SKColors.Black) });
        Check("song-right-shadow", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    }

    [TestMethod]
    public void Song_BoldLeftAligned()
    {
        var theme = Theme(t => t with { FontWeight = 700, TextAlign = TextAlign.Left });
        Check("song-bold-left", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    }

    [TestMethod]
    public void Song_ItalicLineHeight()
    {
        var theme = Theme(t => t with { Italic = true, LineHeightEm = 1.6f, LineHeight = 144 });
        Check("song-italic-lineheight", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    }

    [TestMethod]
    public void Song_ImageBackground_WithOpacity()
    {
        var theme = Theme(t => t with { BackgroundGraphicPath = MakeTestImage("bg.png", 640, 360), BackgroundOpacity = 50 });
        Check("song-image-bg-opacity", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    }

    [TestMethod]
    public void Song_MotionBackground_ColourOverVideo()
    {
        var theme = Theme(t => t with { BackgroundOpacity = 70 });
        Check("song-motion-bg", SongSlideSpecBuilder.Build(Lyrics, theme, hasMotionBackground: true));
    }

    [TestMethod]
    public void Song_NullTheme_IsBlackBackground() =>
        Check("song-null-theme", SongSlideSpecBuilder.Build(Lyrics, (ThemeSnapshot?)null, false));

    // ── Song title ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void SongTitle_WithCopyright()
    {
        var theme = Theme(t => t with { TitleFontSize = 110, CopyrightFontSize = 40 });
        Check("song-title", SongTitleSlideSpecBuilder.Build("Amazing Grace", "Public Domain", theme, hasMotionBackground: false));
    }

    // ── Scripture ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void Scripture_HeaderBodyAndSuperscript()
    {
        var lines = new[]
        {
            new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("John 3:16-17", IsSuperscript: false) }, IsHeader: true),
            // Lines arrive pre-wrapped (one ScriptureParagraphLine per display line); runs within a line carry superscripts.
            new ScriptureParagraphLine(new[]
            {
                new ScriptureParagraphRun("16", IsSuperscript: true),
                new ScriptureParagraphRun("For God so loved the world that he gave his", IsSuperscript: false),
            }, IsHeader: false),
            new ScriptureParagraphLine(new[]
            {
                new ScriptureParagraphRun("one and only Son, that whoever believes in him", IsSuperscript: false),
            }, IsHeader: false),
            new ScriptureParagraphLine(new[]
            {
                new ScriptureParagraphRun("shall not perish but have eternal life. ", IsSuperscript: false),
                new ScriptureParagraphRun("17", IsSuperscript: true),
                new ScriptureParagraphRun("For God did", IsSuperscript: false),
            }, IsHeader: false),
            new ScriptureParagraphLine(new[]
            {
                new ScriptureParagraphRun("not send his Son into the world to condemn the world.", IsSuperscript: false),
            }, IsHeader: false),
        };
        var theme = Theme(t => t with { FontSize = 60, LineHeight = 72 });
        Check("scripture-paragraph", ScriptureParagraphSpecBuilder.Build(theme, lines, effectiveFontSize: null));
    }

    // ── Custom slides ──────────────────────────────────────────────────────────

    [TestMethod]
    public void CustomSlide_TextBoxesAndImage()
    {
        var transparent = new SKColor(0, 0, 0, 0);
        // Index 0 is frontmost: the text sits over the image, which sits over the filled box.
        var slide = new CustomSlideSnapshot(new SKColor(0x2b, 0x2d, 0x42), null, new ElementSnapshot[]
        {
            new TextElementSnapshot(160, 120, 900, 360,
                "Welcome to church\nThis line is long enough that it has to wrap onto another line",
                Font, FontWeight: 700, Italic: false, Underline: true, FontSize: 64, LineHeight: 64,
                TextAlign.Left, VerticalAlign.Top, SKColors.White, transparent),
            new ImageElementSnapshot(900, 300, 640, 360, MakeTestImage("custom.png", 640, 360)),
            new TextElementSnapshot(100, 700, 1100, 260, "Centered in a filled box",
                Font, FontWeight: 400, Italic: true, Underline: false, FontSize: 72, LineHeight: 72,
                TextAlign.Center, VerticalAlign.Center, SKColors.Black, new SKColor(0xed, 0xf2, 0xf4)),
        });

        var spec = CustomSlideSpecBuilder.Build(slide);
        Assert.IsNotNull(spec);
        Check("custom-slide", spec);
    }

    [TestMethod]
    public void CustomSlide_ImageBackground()
    {
        var slide = new CustomSlideSnapshot(SKColors.White, MakeTestImage("custom-bg.png", 960, 540), new ElementSnapshot[]
        {
            new TextElementSnapshot(200, 400, 1500, 200, "Over a picture",
                Font, FontWeight: 400, Italic: false, Underline: false, FontSize: 96, LineHeight: 96,
                TextAlign.Center, VerticalAlign.Center, SKColors.White, new SKColor(0, 0, 0, 0)),
        });

        Check("custom-slide-image-bg", CustomSlideSpecBuilder.Build(slide)!);
    }

    [TestMethod]
    public void CustomSlide_Shadow()
    {
        // A light background so the black shadow is visible.
        var slide = new CustomSlideSnapshot(new SKColor(0x8d, 0x99, 0xae), null, new ElementSnapshot[]
        {
            new TextElementSnapshot(160, 400, 1600, 220, "Drop shadow",
                Font, FontWeight: 700, Italic: false, Underline: false, FontSize: 180, LineHeight: 216,
                TextAlign.Center, VerticalAlign.Center, SKColors.White, new SKColor(0, 0, 0, 0),
                Shadow: new DropShadowSpec(5, 8, 20, SKColors.Black)),
        });

        Check("custom-slide-shadow", CustomSlideSpecBuilder.Build(slide)!);
    }

    [TestMethod]
    public void CustomSlide_Autofit()
    {
        // The filled box shows where the text has to fit: 120 px text shrunk so neither line wraps.
        var slide = new CustomSlideSnapshot(new SKColor(0x2b, 0x2d, 0x42), null, new ElementSnapshot[]
        {
            new TextElementSnapshot(460, 340, 1000, 400, "Autofit shrinks this long first line\nand keeps the second",
                Font, FontWeight: 400, Italic: false, Underline: true, FontSize: 120, LineHeight: 144,
                TextAlign.Center, VerticalAlign.Center, SKColors.White, new SKColor(0x8d, 0x99, 0xae),
                AutofitMinRatio: 0.3f),
        });

        Check("custom-slide-autofit", CustomSlideSpecBuilder.Build(slide)!);
    }

    // ── Transition (cross-fade of text lines) and thumbnails ──────────────────

    [TestMethod]
    public void Transition_Midway_BetweenTwoSongSlides()
    {
        var theme = Theme();
        var from = SongSlideSpecBuilder.Build("First slide\nfirst verse", theme, false);
        var to = SongSlideSpecBuilder.Build("Second slide\nsecond verse", theme, false);
        Check("transition-midway", to, from, progress: 0.5f);
    }

    [TestMethod]
    public void Thumbnail_SongSlide()
    {
        var spec = SongSlideSpecBuilder.Build(Lyrics, Theme(), false);
        using var bitmap = SlideRenderer.RenderThumbnail(spec, 320);
        GoldenImage.AssertMatches("thumbnail-song", bitmap);
    }
}

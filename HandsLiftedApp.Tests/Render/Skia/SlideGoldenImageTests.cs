using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>
/// Golden-image safety net for extracting the rendering code into its own library (see
/// docs/superpowers/specs/2026-12-03-rendering-extraction-design.md). Each test builds a spec the way the app does and
/// renders it with <see cref="SlideRenderer"/>; the result is compared with a committed baseline. They run inside
/// <see cref="DispatcherTestThread"/> and drain the dispatcher after setting up themes, because
/// <c>BaseSlideTheme.LineHeight</c> and the other Calculated* properties update asynchronously.
/// Baselines are created/refreshed with UPDATE_GOLDENS=1 (see <see cref="GoldenImage"/>).
/// </summary>
[TestClass]
public class SlideGoldenImageTests
{
    private const string Font = "Arial";

    private static BaseSlideTheme Theme(Action<BaseSlideTheme>? configure = null)
    {
        var theme = new BaseSlideTheme
        {
            FontFamilyAsText = Font,
            FontSize = 90,
            TextColour = Colors.White,
            BackgroundColour = Color.Parse("#14213d"),
        };
        configure?.Invoke(theme);
        Dispatcher.UIThread.RunJobs();   // let the Calculated* properties (LineHeight, italic, ...) settle
        return theme;
    }

    private static Task OnUiThread(Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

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
    public Task Song_TwoLines_Centered() => OnUiThread(() =>
    {
        Check("song-two-lines", SongSlideSpecBuilder.Build(Lyrics, Theme(), hasMotionBackground: false));
    });

    [TestMethod]
    public Task Song_LongLine_WordWraps() => OnUiThread(() =>
    {
        const string text = "Oh the deep, deep love of Jesus, vast, unmeasured, boundless, free, rolling as a mighty ocean in its fullness over me";
        Check("song-wrapped", SongSlideSpecBuilder.Build(text, Theme(t => t.FontSize = 80), false));
    });

    [TestMethod]
    public Task Song_Autofit_ShrinksToFit() => OnUiThread(() =>
    {
        const string text = "Line one of a long verse\nLine two of a long verse\nLine three of a long verse\nLine four of a long verse\nLine five of a long verse\nLine six of a long verse";
        var theme = Theme(t => { t.FontSize = 160; t.AutofitEnabled = true; });
        Check("song-autofit", SongSlideSpecBuilder.Build(text, theme, false));
    });

    [TestMethod]
    public Task Song_RightAligned_WithDropShadow() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.TextAlignment = TextAlignment.Right;
            t.DropShadowEnabled = true;
            t.DropShadowOffsetX = 5;
            t.DropShadowOffsetY = 5;
            t.DropShadowBlurRadius = 8;
            t.DropShadowAvaloniaColour = Colors.Black;
        });
        Check("song-right-shadow", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    });

    [TestMethod]
    public Task Song_BoldLeftAligned() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.FontWeight = (XmlFontWeight)Avalonia.Media.FontWeight.Bold;
            t.TextAlignment = TextAlignment.Left;
        });
        Check("song-bold-left", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    });

    [TestMethod]
    public Task Song_ItalicLineHeight() => OnUiThread(() =>
    {
        // Exercises CalculatedTextFontItalic and LineHeightEm, the derived values a theme snapshot must resolve.
        var theme = Theme(t => { t.FontStyle = FontStyle.Italic; t.LineHeightEm = 1.6M; });
        Check("song-italic-lineheight", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    });

    [TestMethod]
    public Task Song_ImageBackground_WithOpacity() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.BackgroundGraphicFilePath = MakeTestImage("bg.png", 640, 360);
            t.BackgroundOpacity = 50;
        });
        Check("song-image-bg-opacity", SongSlideSpecBuilder.Build(Lyrics, theme, false));
    });

    [TestMethod]
    public Task Song_MotionBackground_ColourOverVideo() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.DefaultMotionBackgroundVideoPath = "x.mp4";
            t.BackgroundOpacity = 70;
        });
        Check("song-motion-bg", SongSlideSpecBuilder.Build(Lyrics, theme, hasMotionBackground: true));
    });

    [TestMethod]
    public Task Song_NullTheme_IsBlackBackground() => OnUiThread(() =>
    {
        Check("song-null-theme", SongSlideSpecBuilder.Build(Lyrics, (BaseSlideTheme?)null, false));
    });

    // ── Song title ─────────────────────────────────────────────────────────────

    [TestMethod]
    public Task SongTitle_WithCopyright() => OnUiThread(() =>
    {
        var slide = new SongTitleSlideInstance(null) { Title = "Amazing Grace", Copyright = "Public Domain" };
        slide.Theme = Theme(t => { t.TitleFontSize = 110; t.CopyrightFontSize = 40; });
        Check("song-title", SongTitleSlideSpecBuilder.Build(slide));
    });

    // ── Scripture ──────────────────────────────────────────────────────────────

    [TestMethod]
    public Task Scripture_HeaderBodyAndSuperscript() => OnUiThread(() =>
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
        Check("scripture-paragraph", ScriptureParagraphSpecBuilder.Build(Theme(t => t.FontSize = 60), lines, effectiveFontSize: null));
    });

    // ── Custom slides ──────────────────────────────────────────────────────────

    [TestMethod]
    public Task CustomSlide_TextBoxesAndImage() => OnUiThread(() =>
    {
        var slide = new CustomSlideModel { BackgroundAvaloniaColour = Color.Parse("#2b2d42") };
        // Index 0 is frontmost: the text sits over the image, which sits over the filled box.
        slide.SlideElements.Add(new TextElement
        {
            X = 160, Y = 120, Width = 900, Height = 360, Text = "Welcome to church\nThis line is long enough that it has to wrap onto another line",
            FontFamilyAsText = Font, FontSize = 64, Underline = true,
            FontWeight = Avalonia.Media.FontWeight.Bold,
            TextAlignment = TextAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            ForegroundAvaloniaColour = Colors.White, BackgroundAvaloniaColour = Color.FromArgb(0, 0, 0, 0),
        });
        slide.SlideElements.Add(new ImageElement { X = 900, Y = 300, Width = 640, Height = 360, FilePath = MakeTestImage("custom.png", 640, 360) });
        slide.SlideElements.Add(new TextElement
        {
            X = 100, Y = 700, Width = 1100, Height = 260, Text = "Centered in a filled box",
            FontFamilyAsText = Font, FontSize = 72, Italic = true,
            TextAlignment = TextAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            ForegroundAvaloniaColour = Colors.Black, BackgroundAvaloniaColour = Color.Parse("#edf2f4"),
        });
        Dispatcher.UIThread.RunJobs();

        var spec = CustomSlideSpecBuilder.Build(slide);
        Assert.IsNotNull(spec);
        Check("custom-slide", spec);
    });

    [TestMethod]
    public Task CustomSlide_ImageBackground() => OnUiThread(() =>
    {
        var slide = new CustomSlideModel { BackgroundGraphicFilePath = MakeTestImage("custom-bg.png", 960, 540) };
        slide.SlideElements.Add(new TextElement
        {
            X = 200, Y = 400, Width = 1500, Height = 200, Text = "Over a picture",
            FontFamilyAsText = Font, FontSize = 96,
            ForegroundAvaloniaColour = Colors.White, BackgroundAvaloniaColour = Color.FromArgb(0, 0, 0, 0),
        });
        Dispatcher.UIThread.RunJobs();

        Check("custom-slide-image-bg", CustomSlideSpecBuilder.Build(slide)!);
    });

    // ── Transition (cross-fade of text lines) and thumbnails ──────────────────

    [TestMethod]
    public Task Transition_Midway_BetweenTwoSongSlides() => OnUiThread(() =>
    {
        var theme = Theme();
        var from = SongSlideSpecBuilder.Build("First slide\nfirst verse", theme, false);
        var to = SongSlideSpecBuilder.Build("Second slide\nsecond verse", theme, false);
        Check("transition-midway", to, from, progress: 0.5f);
    });

    [TestMethod]
    public Task Thumbnail_SongSlide() => OnUiThread(() =>
    {
        var spec = SongSlideSpecBuilder.Build(Lyrics, Theme(), false);
        using var bitmap = SlideRenderer.RenderThumbnail(spec, 320);
        GoldenImage.AssertMatches("thumbnail-song", bitmap);
    });
}

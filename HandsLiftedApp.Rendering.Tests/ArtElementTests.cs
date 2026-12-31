using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

/// <summary>A theme layout's pictures and static boxes in a slide spec, and underlined lines.</summary>
[TestClass]
public class ArtElementTests
{
    private static readonly SKColor Red = new(0xff, 0x00, 0x00);
    private static readonly SKColor Green = new(0x00, 0xff, 0x00);

    private static readonly List<string> TempFiles = new();

    [ClassCleanup]
    public static void DeleteTempFiles()
    {
        foreach (var path in TempFiles) File.Delete(path);
        TempFiles.Clear();
    }

    private static string SolidPng(SKColor colour)
    {
        var path = Path.Combine(Path.GetTempPath(), $"art-{Guid.NewGuid():N}.png");
        using var bitmap = new SKBitmap(40, 40);
        bitmap.Erase(colour);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using (var stream = File.Create(path))
            data.SaveTo(stream);
        TempFiles.Add(path);
        return path;
    }

    private static ArtElement Image(string path, int x = 100, int y = 100, int w = 600, int h = 300) =>
        new(new ImageElementSnapshot(x, y, w, h, path));

    private static ArtElement Box(SKColor fill, string text = "", int x = 100, int y = 100, int w = 600, int h = 300) =>
        new(new TextElementSnapshot(x, y, w, h, text, "Arial", FontWeight: 400, Italic: false, Underline: false,
            FontSize: 60, LineHeight: 72, TextAlign.Center, VerticalAlign.Center, Foreground: SKColors.White,
            Background: fill));

    private static TextLineElement Line(string text, float x = 150, float y = 150, float size = 160,
        bool underline = false, DropShadowSpec? shadow = null) =>
        new(text, SKRect.Create(x, y, 500, size), RenderServices.Fonts.Get("Arial", 700, false), size,
            SKColors.White, shadow, underline);

    private static SlideRenderSpec Spec(params RenderElement[] elements) =>
        new(new SolidBackground(SKColors.Black), elements);

    private static int Count(SKBitmap bitmap, SKRectI area, Func<SKColor, bool> match)
    {
        int n = 0;
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (match(bitmap.GetPixel(x, y))) n++;
        return n;
    }

    [TestMethod]
    public void Art_IsBoundedByItsElement()
    {
        Assert.AreEqual(SKRect.Create(100, 100, 600, 300), Box(Red).Bounds);
    }

    [TestMethod]
    public void BoxWithFillAndNoText_PaintsItsFill()
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(Spec(Box(Red)));

        Assert.AreEqual(Red, bitmap.GetPixel(101, 101));
        Assert.AreEqual(Red, bitmap.GetPixel(699, 399));
        Assert.AreEqual(SKColors.Black, bitmap.GetPixel(701, 401));
    }

    [TestMethod]
    public void Art_InBothSpecs_StaysFullyOpaqueMidTransition()
    {
        var path = SolidPng(Red);

        // Two separately built elements: equal values are the same art.
        using var bitmap = SlideRenderer.RenderToSKBitmap(Spec(Image(path)), previous: Spec(Image(path)), progress: 0.5f);

        Assert.AreEqual(Red, bitmap.GetPixel(400, 250));
    }

    [TestMethod]
    public void Art_OnlyInCurrent_FadesIn()
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(Spec(Image(SolidPng(Red))), previous: Spec(), progress: 0.5f);

        Assert.AreEqual(127, bitmap.GetPixel(400, 250).Red, 2);
    }

    [TestMethod]
    public void Art_OnlyInPrevious_FadesOutUnderTheCurrentText()
    {
        var previous = Spec(Box(Red), Line("HHH"));
        var current = Spec(Line("HHH"));

        using var bitmap = SlideRenderer.RenderToSKBitmap(current, previous: previous, progress: 0.5f);

        Assert.AreEqual(127, bitmap.GetPixel(110, 110).Red, 2, "the old box is half faded");
        // The unchanged line is at full strength; had the old box been drawn over it, no pixel would be pure white.
        Assert.IsTrue(Count(bitmap, new SKRectI(150, 150, 650, 320), c => c == SKColors.White) > 500);
    }

    [TestMethod]
    public void Art_IsDrawnInSpecOrder()
    {
        using var below = SlideRenderer.RenderToSKBitmap(Spec(Box(Red), Line("HHH")));
        using var above = SlideRenderer.RenderToSKBitmap(Spec(Line("HHH"), Box(Red)));

        var area = new SKRectI(150, 150, 650, 320);
        Assert.IsTrue(Count(below, area, c => c == SKColors.White) > 500, "text listed after the box is on top");
        Assert.AreEqual(0, Count(above, area, c => c != Red), "a box listed after the text covers it");
    }

    [TestMethod]
    public void Preload_DecodesArtPictures()
    {
        var path = SolidPng(Green);
        SlideRenderer.Preload(Spec(Image(path)));
        var stamp = File.GetLastWriteTimeUtc(path);

        // Same stamp, unreadable content: only a cached picture can still be drawn.
        File.WriteAllText(path, "not a picture");
        File.SetLastWriteTimeUtc(path, stamp);
        using var bitmap = SlideRenderer.RenderToSKBitmap(Spec(Image(path)));

        Assert.AreEqual(Green, bitmap.GetPixel(400, 250));
    }

    private static int UnderlineRow(SKTypeface typeface, float size, float top)
    {
        using var font = new SKFont(typeface, size);
        font.GetFontMetrics(out var metrics);
        return (int)(top - metrics.Ascent + metrics.UnderlinePosition!.Value + metrics.UnderlineThickness!.Value / 2f);
    }

    [TestMethod]
    public void Underline_PaintsALineUnderTheText()
    {
        var line = Line("o   o", underline: true);
        using var font = new SKFont(line.Typeface, line.FontSize);
        using var paint = new SKPaint(font);
        var row = UnderlineRow(line.Typeface, line.FontSize, line.Bounds.Top);
        var gap = new SKRectI(151, row, 150 + (int)paint.MeasureText(line.Text) - 1, row + 1);

        using var underlined = SlideRenderer.RenderToSKBitmap(Spec(line));
        using var plain = SlideRenderer.RenderToSKBitmap(Spec(line with { Underline = false }));

        Assert.AreEqual(0, Count(underlined, gap, c => c.Red < 200), "unbroken across the whole line");
        Assert.AreEqual(0, Count(plain, gap, c => c != SKColors.Black));
    }

    [TestMethod]
    public void Underline_SpansEveryRunOfAMultiRunLine()
    {
        var typeface = RenderServices.Fonts.Get("Arial", 400, false);
        var line = new MultiRunTextLineElement(
            new[] { new TextRun("16 ", 100, -50), new TextRun("o   o", 160, 0) },
            SKRect.Create(150, 150, 800, 160), typeface, SKColors.White, null, Underline: true);
        using var small = new SKFont(typeface, 100);
        using var large = new SKFont(typeface, 160);
        using var smallPaint = new SKPaint(small);
        using var largePaint = new SKPaint(large);
        var width = smallPaint.MeasureText("16 ") + largePaint.MeasureText("o   o");
        var row = UnderlineRow(typeface, 160, 150);

        using var bitmap = SlideRenderer.RenderToSKBitmap(Spec(line));

        Assert.AreEqual(0, Count(bitmap, new SKRectI(151, row, 150 + (int)width - 1, row + 1), c => c.Red < 200));
    }

    // ── Golden images ──────────────────────────────────────────────────────────

    private static SlideRenderSpec LayoutSpec(string picture, string text, params RenderElement[] extra)
    {
        var shadow = new DropShadowSpec(5, 5, 8, SKColors.Black);
        var elements = new List<RenderElement>
        {
            Image(picture, 60, 60, 400, 400),
            Box(new SKColor(0x20, 0x60, 0xc0, 0xc0), "Fixed text", 300, 300, 1320, 480),
        };
        elements.AddRange(extra);
        elements.Add(Line(text, 360, 340, 120, underline: true, shadow: shadow));
        elements.Add(Box(Red, "Above the lyrics", 1200, 420, 500, 100));
        return new SlideRenderSpec(new SolidBackground(new SKColor(0x14, 0x21, 0x3d)), elements);
    }

    [TestMethod]
    public void Golden_ArtBelowAndAboveText()
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(LayoutSpec(SolidPng(Green), "Amazing grace"));

        GoldenImage.AssertMatches("layout-art-below-text", bitmap);
    }

    [TestMethod]
    public void Golden_ArtTransitionMidway()
    {
        var picture = SolidPng(Green);
        var previous = LayoutSpec(picture, "Amazing grace", Box(new SKColor(0xff, 0xff, 0x00), "Leaving", 100, 600, 700, 300));
        var current = LayoutSpec(picture, "How sweet the sound", Box(new SKColor(0xff, 0x00, 0xff), "Arriving", 1100, 600, 700, 300));

        using var bitmap = SlideRenderer.RenderToSKBitmap(current, previous: previous, progress: 0.5f);

        GoldenImage.AssertMatches("layout-art-transition", bitmap);
    }
}

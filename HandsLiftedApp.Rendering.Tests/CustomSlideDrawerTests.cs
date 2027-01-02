using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using HandsLiftedApp.Rendering.Builders;

namespace HandsLiftedApp.Rendering.Tests;

/// <summary>The UI-free custom-slide drawer, fed hand-built snapshots (no Avalonia model anywhere).</summary>
[TestClass]
public class CustomSlideDrawerTests
{
    private static readonly SKColor Bg = new(0x11, 0x22, 0x33);
    private static readonly SKColor Fill = new(0xff, 0x00, 0x00);

    private static TextElementSnapshot Text(string text, int x = 100, int y = 100, int w = 600, int h = 300) => new(
        x, y, w, h, text, "Arial", FontWeight: 400, Italic: false, Underline: false, FontSize: 60, LineHeight: 72,
        TextAlign.Center, VerticalAlign.Center, Foreground: SKColors.White, Background: Fill);

    private static SKBitmap Render(CustomSlideSnapshot slide, int? hide = null)
    {
        var bmp = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Black);
        CustomSlideDrawer.Draw(canvas, slide, hide);
        return bmp;
    }

    private static int CountNot(SKBitmap bmp, int x, int y, int w, int h, SKColor colour)
    {
        int n = 0;
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                if (bmp.GetPixel(xx, yy) != colour) n++;
        return n;
    }

    [TestMethod]
    public void DrawsBackgroundAndElementFill()
    {
        var slide = new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { Text("") });

        using var bmp = Render(slide);

        Assert.AreEqual(Bg, bmp.GetPixel(10, 10));
        Assert.AreEqual(Fill, bmp.GetPixel(101, 101));
        Assert.AreEqual(Fill, bmp.GetPixel(699, 399));
        Assert.AreEqual(Bg, bmp.GetPixel(701, 401));
    }

    [TestMethod]
    public void HideTextOfIndex_SkipsGlyphsOfThatElementOnly_ButKeepsItsFill()
    {
        var slide = new CustomSlideSnapshot(Bg, null, new ElementSnapshot[]
        {
            Text("Front", x: 900, y: 100),
            Text("Back", x: 100, y: 100),
        });

        using var shown = Render(slide);
        using var hidden = Render(slide, hide: 1);

        Assert.IsTrue(CountNot(shown, 100, 100, 600, 300, Fill) > 0, "text visible when not hidden");
        Assert.AreEqual(0, CountNot(hidden, 100, 100, 600, 300, Fill), "hidden element shows only its fill");
        Assert.IsTrue(CountNot(hidden, 900, 100, 600, 300, Fill) > 0, "the other element's text is unaffected");
    }

    [TestMethod]
    public void Shadow_DrawsBeyondTheGlyphs_AndIsNotCutAtTheBoxEdge()
    {
        var clear = new SKColor(0, 0, 0, 0);
        var el = Text("Shadow", 100, 100, 600, 80) with
        {
            Background = clear, VerticalAlign = VerticalAlign.Top,
            Shadow = new DropShadowSpec(0, 60, 0, SKColors.Red),
        };

        using var bmp = Render(new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { el }));

        Assert.IsTrue(CountNot(bmp, 100, 185, 600, 50, Bg) > 0, "the shadow is visible below the box");
    }

    // At a line height equal to the font size, descenders reach under the last line. A box the text fills shows them;
    // text too tall for its box is still cut at the edge.
    [TestMethod]
    public void Descenders_OfTheLastLine_AreNotCut_UnlessTheTextIsTooTall()
    {
        var el = Text("gjpqy", 100, 100, 600, 60) with
        {
            Background = SKColors.Transparent, LineHeight = 60, VerticalAlign = VerticalAlign.Top,
        };

        using var fits = Render(new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { el }));
        using var tooTall = Render(new CustomSlideSnapshot(Bg, null,
            new ElementSnapshot[] { el with { Text = "gjpqy\ngjpqy" } }));

        Assert.IsTrue(CountNot(fits, 100, 160, 600, 20, Bg) > 0, "descenders below the box");
        Assert.AreEqual(0, CountNot(tooTall, 100, 160, 600, 20, Bg));
    }

    [TestMethod]
    public void BackgroundOpacity_BlendsTheGraphicOverTheColour()
    {
        var path = Path.Combine(Path.GetTempPath(), $"white-{Guid.NewGuid():N}.png");
        using (var white = new SKBitmap(4, 4))
        {
            white.Erase(SKColors.White);
            using var data = white.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(path);
            data.SaveTo(file);
        }
        try
        {
            var slide = new CustomSlideSnapshot(SKColors.Black, path, Array.Empty<ElementSnapshot>());

            using var half = Render(slide with { BackgroundOpacity = 50 });
            using var none = Render(slide with { Background = Bg, BackgroundOpacity = 0 });
            using var full = Render(slide);

            Assert.IsTrue(half.GetPixel(10, 10).Red is >= 126 and <= 129, $"red {half.GetPixel(10, 10).Red}");
            Assert.AreEqual(Bg, none.GetPixel(10, 10));
            Assert.AreEqual(SKColors.White, full.GetPixel(10, 10));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ElementZeroIsFrontmost()
    {
        var front = Text("", 100, 100, 400, 400) with { Background = new SKColor(0, 255, 0) };
        var back = front with { Background = new SKColor(0, 0, 255) };
        var slide = new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { front, back });

        using var bmp = Render(slide);

        Assert.AreEqual(new SKColor(0, 255, 0), bmp.GetPixel(200, 200));
    }
}

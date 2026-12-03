using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using CustomSlideModel = HandsLiftedApp.Data.Data.Models.Slides.CustomSlide;
using HandsLiftedApp.Rendering;
using PureDrawer = HandsLiftedApp.Rendering.Builders.CustomSlideDrawer;

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>The custom-slide snapshot: drawing from plain values, and the model-to-snapshot mapping.</summary>
[TestClass]
public class CustomSlideSnapshotTests
{
    private static readonly SKColor Bg = new(0x11, 0x22, 0x33);
    private static readonly SKColor Fill = new(0xff, 0x00, 0x00);

    private static TextElementSnapshot Text(string text, int x = 100, int y = 100, int w = 600, int h = 300,
        TextAlign align = TextAlign.Center) => new(
        x, y, w, h, text, "Arial", Bold: false, Italic: false, Underline: false, FontSize: 60, LineHeight: 72,
        align, VerticalAlign.Center, Foreground: SKColors.White, Background: Fill);

    private static SKBitmap Render(CustomSlideSnapshot slide, int? hide = null)
    {
        var bmp = new SKBitmap(1920, 1080);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Black);
        PureDrawer.Draw(canvas, slide, hide);   // the UI-free drawer, straight from a snapshot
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
    public void HandBuiltSnapshot_DrawsBackgroundAndElementFill_WithoutAnyAvaloniaModel()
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
        // Element 1 is hidden; element 0 (frontmost, elsewhere) still draws its text.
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
    public void ElementZeroIsFrontmost()
    {
        var front = new TextElementSnapshot(100, 100, 400, 400, "", "Arial", false, false, false, 60, 72,
            TextAlign.Center, VerticalAlign.Center, SKColors.White, new SKColor(0, 255, 0));
        var back = front with { Background = new SKColor(0, 0, 255) };
        var slide = new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { front, back });

        using var bmp = Render(slide);

        Assert.AreEqual(new SKColor(0, 255, 0), bmp.GetPixel(200, 200));
    }

    [TestMethod]
    public Task ToSnapshot_KeepsOrderAndMapsValues() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlideModel
        {
            BackgroundAvaloniaColour = Color.Parse("#112233"),
            BackgroundGraphicFilePath = "bg.png",
        };
        slide.SlideElements.Add(new TextElement
        {
            X = 10, Y = 20, Width = 300, Height = 200, Text = "Hi", FontFamilyAsText = "Face", FontSize = 50,
            FontWeight = FontWeight.Bold, Italic = true, Underline = true,
            TextAlignment = TextAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
            ForegroundAvaloniaColour = Color.Parse("#ffffff"), BackgroundAvaloniaColour = Color.Parse("#80ff0000"),
        });
        slide.SlideElements.Add(new ImageElement { X = 1, Y = 2, Width = 3, Height = 4, FilePath = "pic.png" });
        Dispatcher.UIThread.RunJobs();

        var snap = slide.ToSnapshot();

        Assert.AreEqual(new SKColor(0x11, 0x22, 0x33), snap.Background);
        Assert.AreEqual("bg.png", snap.BackgroundGraphicPath);
        Assert.AreEqual(2, snap.Elements.Count);
        var text = (TextElementSnapshot)snap.Elements[0];
        Assert.AreEqual("Face", text.FontFamily);
        Assert.IsTrue(text.Bold);
        Assert.IsTrue(text.Italic);
        Assert.IsTrue(text.Underline);
        Assert.AreEqual(TextAlign.Right, text.TextAlign);
        Assert.AreEqual(VerticalAlign.Bottom, text.VerticalAlign);
        Assert.AreEqual(new SKColor(0xff, 0x00, 0x00, 0x80), text.Background);
        Assert.AreEqual(50, text.LineHeight, "default LineHeightEm is 1.0, so the derived line height equals the font size");
        var image = (ImageElementSnapshot)snap.Elements[1];
        Assert.AreEqual("pic.png", image.FilePath);
        Assert.AreEqual(4, image.Height);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ToSnapshot_OnlyBoldIsBold_AndUnknownHorizontalAlignmentIsLeft() => DispatcherTestThread.Run(() =>
    {
        var semi = new TextElement { FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Start };
        var normal = new TextElement { FontWeight = FontWeight.Normal, TextAlignment = TextAlignment.Left };
        var center = new TextElement { TextAlignment = TextAlignment.Center };

        Assert.IsFalse(semi.ToSnapshot().Bold);
        Assert.IsFalse(normal.ToSnapshot().Bold);
        Assert.AreEqual(TextAlign.Left, semi.ToSnapshot().TextAlign, "Start was laid out at the left edge, unlike theme text");
        Assert.AreEqual(TextAlign.Left, normal.ToSnapshot().TextAlign);
        Assert.AreEqual(TextAlign.Center, center.ToSnapshot().TextAlign);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ModelDraw_HideTextOf_MatchesSnapshotDraw() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlideModel { BackgroundAvaloniaColour = Color.Parse("#112233") };
        var el = new TextElement
        {
            X = 100, Y = 100, Width = 600, Height = 300, Text = "Hello", FontFamilyAsText = "Arial", FontSize = 60,
            BackgroundAvaloniaColour = Color.Parse("#ff0000"), ForegroundAvaloniaColour = Colors.White,
        };
        slide.SlideElements.Add(el);
        Dispatcher.UIThread.RunJobs();

        using var bmp = new SKBitmap(1920, 1080);
        using (var canvas = new SKCanvas(bmp))
            CustomSlideDrawer.Draw(canvas, slide, hideTextOf: el);

        Assert.AreEqual(0, CountNot(bmp, 100, 100, 600, 300, Fill), "the model overload maps the hidden element to its index");
        return Task.CompletedTask;
    });
}

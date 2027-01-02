using HandsLiftedApp.Data.Data.Models.Types;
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

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>The custom-slide snapshot: drawing from plain values, and the model-to-snapshot mapping.</summary>
[TestClass]
public class CustomSlideSnapshotTests
{
    private static readonly SKColor Fill = new(0xff, 0x00, 0x00);

    private static int CountNot(SKBitmap bmp, int x, int y, int w, int h, SKColor colour)
    {
        int n = 0;
        for (int yy = y; yy < y + h; yy++)
            for (int xx = x; xx < x + w; xx++)
                if (bmp.GetPixel(xx, yy) != colour) n++;
        return n;
    }

    [TestMethod]
    public Task ToSnapshot_KeepsOrderAndMapsValues() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlideModel
        {
            BackgroundArgb = ArgbColor.Parse("#112233"),
            BackgroundGraphicFilePath = "bg.png",
            BackgroundOpacity = 40,
        };
        slide.SlideElements.Add(new TextElement
        {
            X = 10, Y = 20, Width = 300, Height = 200, Text = "Hi", FontFamilyAsText = "Face", FontSize = 50,
            FontWeight = SlideFontWeight.Bold, Italic = true, Underline = true,
            TextAlignment = SlideTextAlignment.Right, VerticalAlignment = SlideVerticalAlignment.Bottom,
            ForegroundArgb = ArgbColor.Parse("#ffffff"), BackgroundArgb = ArgbColor.Parse("#80ff0000"),
        });
        slide.SlideElements.Add(new ImageElement { X = 1, Y = 2, Width = 3, Height = 4, FilePath = "pic.png" });
        Dispatcher.UIThread.RunJobs();

        var snap = slide.ToSnapshot();

        Assert.AreEqual(new SKColor(0x11, 0x22, 0x33), snap.Background);
        Assert.AreEqual("bg.png", snap.BackgroundGraphicPath);
        Assert.AreEqual(40, snap.BackgroundOpacity);
        Assert.AreEqual(2, snap.Elements.Count);
        var text = (TextElementSnapshot)snap.Elements[0];
        Assert.AreEqual("Face", text.FontFamily);
        Assert.AreEqual(700, text.FontWeight);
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
    public Task ToSnapshot_KeepsFontWeight_AndUnknownHorizontalAlignmentIsLeft() => DispatcherTestThread.Run(() =>
    {
        var semi = new TextElement { FontWeight = SlideFontWeight.SemiBold, TextAlignment = SlideTextAlignment.Start };
        var normal = new TextElement { FontWeight = SlideFontWeight.Normal, TextAlignment = SlideTextAlignment.Left };
        var center = new TextElement { TextAlignment = SlideTextAlignment.Center };

        Assert.AreEqual(600, semi.ToSnapshot().FontWeight);
        Assert.AreEqual(400, normal.ToSnapshot().FontWeight);
        Assert.AreEqual(TextAlign.Left, semi.ToSnapshot().TextAlign, "Start was laid out at the left edge, unlike theme text");
        Assert.AreEqual(TextAlign.Left, normal.ToSnapshot().TextAlign);
        Assert.AreEqual(TextAlign.Center, center.ToSnapshot().TextAlign);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ToSnapshot_MapsShadowOnlyWhenEnabled() => DispatcherTestThread.Run(() =>
    {
        var el = new TextElement
        {
            ShadowOffsetX = 3, ShadowOffsetY = 4, ShadowBlurRadius = 5, ShadowArgb = ArgbColor.Parse("#ff0000"),
        };

        Assert.IsNull(el.ToSnapshot().Shadow);
        el.ShadowEnabled = true;
        Assert.AreEqual(new DropShadowSpec(3, 4, 5, SKColors.Red), el.ToSnapshot().Shadow);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ToSnapshot_MapsAutofitRatioOnlyWhenEnabled() => DispatcherTestThread.Run(() =>
    {
        var el = new TextElement { AutofitMinFontSizeRatio = 0.7M };

        Assert.AreEqual(0f, el.ToSnapshot().AutofitMinRatio);
        el.AutofitEnabled = true;
        Assert.AreEqual(0.7f, el.ToSnapshot().AutofitMinRatio);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ModelDraw_HideTextOf_MatchesSnapshotDraw() => DispatcherTestThread.Run(() =>
    {
        var slide = new CustomSlideModel { BackgroundArgb = ArgbColor.Parse("#112233") };
        var el = new TextElement
        {
            X = 100, Y = 100, Width = 600, Height = 300, Text = "Hello", FontFamilyAsText = "Arial", FontSize = 60,
            BackgroundArgb = ArgbColor.Parse("#ff0000"), ForegroundArgb = ArgbColor.Parse("White"),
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

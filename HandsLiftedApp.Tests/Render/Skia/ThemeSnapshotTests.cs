using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>
/// The live-theme to <see cref="ThemeSnapshot"/> mapping. The golden-image tests in HandsLiftedApp.Rendering.Tests use
/// hand-built snapshots, so this is what keeps them honest: a theme property the snapshot forgets shows up here.
/// </summary>
[TestClass]
public class ThemeSnapshotTests
{
    private static BaseSlideTheme Theme(Action<BaseSlideTheme>? configure = null)
    {
        var theme = new BaseSlideTheme
        {
            FontFamilyAsText = "Arial",
            FontSize = 90,
            TextColour = ArgbColor.Parse("White"),
            BackgroundColour = ArgbColor.Parse("#14213d"),
        };
        configure?.Invoke(theme);
        Dispatcher.UIThread.RunJobs();   // let the derived LineHeight / italic settle
        return theme;
    }

    [TestMethod]
    public Task NewTheme_MapsToTheValuesTheGoldenTestsAssume() => DispatcherTestThread.Run(() =>
    {
        // Keep in step with Theme() in HandsLiftedApp.Rendering.Tests/SlideGoldenImageTests.cs.
        var expected = new ThemeSnapshot(
            FontFamily: "Arial", FontWeight: 400, Italic: false,
            FontSize: 90, LineHeight: 108, LineHeightEm: 1.2f,
            TextColor: SKColors.White, TextAlign: TextAlign.Center,
            AutofitEnabled: true, AutofitMinFontSizeRatio: 0.5f,
            TitleFontSize: 100, CopyrightFontSize: 45,
            TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center, CopyrightTextAlign: TextAlign.Center,
            Shadow: new DropShadowSpec(0, 8, 20, SKColors.Black),
            BackgroundColor: new SKColor(0x14, 0x21, 0x3d), BackgroundOpacity: 100, BackgroundGraphicPath: null);

        Assert.AreEqual(expected, Theme().ToSnapshot());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ConfiguredTheme_MapsEveryRenderingValue() => DispatcherTestThread.Run(() =>
    {
        var snap = Theme(t =>
        {
            t.FontWeight = (XmlFontWeight)SlideFontWeight.Bold;
            t.FontStyle = SlideFontStyle.Italic;
            t.LineHeightEm = 1.6M;
            t.TextAlignment = SlideTextAlignment.Right;
            t.AutofitEnabled = false;
            t.TitleFontSize = 110;
            t.CopyrightFontSize = 40;
            t.DropShadowEnabled = true;
            t.DropShadowOffsetX = 5;
            t.DropShadowOffsetY = 6;
            t.DropShadowBlurRadius = 8;
            t.DropShadowArgb = ArgbColor.Parse("Red");
            t.BackgroundGraphicFilePath = "bg.png";
            t.BackgroundOpacity = 40;
        }).ToSnapshot();

        Assert.AreEqual(700, snap.FontWeight);
        Assert.IsTrue(snap.Italic);
        Assert.AreEqual(1.6f, snap.LineHeightEm);
        Assert.AreEqual(144, snap.LineHeight);
        Assert.AreEqual(TextAlign.Right, snap.TextAlign);
        Assert.IsFalse(snap.AutofitEnabled);
        Assert.AreEqual(110, snap.TitleFontSize);
        Assert.AreEqual(40, snap.CopyrightFontSize);
        Assert.AreEqual(new DropShadowSpec(5, 6, 8, SKColors.Red), snap.Shadow);
        Assert.AreEqual("bg.png", snap.BackgroundGraphicPath);
        Assert.AreEqual(40, snap.BackgroundOpacity);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DisabledDropShadow_MapsToNull() => DispatcherTestThread.Run(() =>
    {
        Assert.IsNull(Theme(t => t.DropShadowEnabled = false).ToSnapshot().Shadow);
        return Task.CompletedTask;
    });
}

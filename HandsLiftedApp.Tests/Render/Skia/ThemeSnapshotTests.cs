using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.Data.Models.Slides;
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
            BackgroundColor: new SKColor(0x14, 0x21, 0x3d), BackgroundOpacity: 100, BackgroundGraphicPath: null)
        {
            IsGeneral = true
        };

        Assert.AreEqual(expected, Theme().ToSnapshot());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task OnlyAGeneralTheme_IsMarkedGeneral() => DispatcherTestThread.Run(() =>
    {
        Assert.IsTrue(Theme(t => t.Type = SlideThemeType.General).ToSnapshot().IsGeneral);
        Assert.IsFalse(Theme(t => t.Type = SlideThemeType.SongTheme).ToSnapshot().IsGeneral);
        Assert.IsFalse(Theme(t => t.Type = SlideThemeType.ScriptureTheme).ToSnapshot().IsGeneral);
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

    [TestMethod]
    public Task SavedLayout_MapsPlaceholdersAndArtInDrawOrder() => DispatcherTestThread.Run(() =>
    {
        var layout = new CustomSlide
        {
            BackgroundArgb = ArgbColor.Parse("#102030"), BackgroundOpacity = 60, BackgroundGraphicFilePath = "bg.png",
        };
        // list order: index 0 is frontmost
        layout.SlideElements.Add(new TextElement
        {
            Role = TextRole.Body, Text = "sample", X = 10, Y = 20, Width = 300, Height = 400, FontSize = 55,
            LineHeightEm = 1.5M, TextAlignment = SlideTextAlignment.Justify, FontFamilyAsText = "Arial",
            AutofitEnabled = true, AutofitMinFontSizeRatio = 0.6M,
        });
        layout.SlideElements.Add(new TextElement { Role = TextRole.Body, Text = "second body", FontSize = 40, LineHeightEm = 1.2M });
        layout.SlideElements.Add(new ImageElement { FilePath = "logo.png", X = 1, Y = 2, Width = 30, Height = 40 });

        // not settled: the box line height must not come from the asynchronous TextElement.LineHeight
        var snap = new BaseSlideTheme { StanzaLayout = layout }.ToSnapshot();

        var set = snap.Layouts!;
        Assert.IsNull(set.Slide);
        Assert.IsNull(set.SongTitle);
        Assert.IsNull(set.FirstSlide);
        Assert.IsNull(set.FollowingSlides);
        var stanza = set.Stanza!;
        Assert.AreEqual(new SKColor(0x10, 0x20, 0x30), stanza.BackgroundColor);
        Assert.AreEqual(60, stanza.BackgroundOpacity);
        Assert.AreEqual("bg.png", stanza.BackgroundGraphicPath);

        Assert.AreEqual(3, stanza.Items.Count);
        Assert.AreEqual("logo.png", ((ImageElementSnapshot)((ArtItem)stanza.Items[0]).Element).FilePath);
        var second = (TextElementSnapshot)((ArtItem)stanza.Items[1]).Element;
        Assert.AreEqual("second body", second.Text);
        Assert.AreEqual(48, second.LineHeight);

        var body = (PlaceholderItem)stanza.Items[2];
        Assert.AreEqual(PlaceholderRole.Body, body.Role);
        Assert.AreEqual(SKRect.Create(10, 20, 300, 400), body.Rect);
        Assert.AreEqual(55f, body.FontSize);
        Assert.AreEqual(1.5f, body.LineHeightEm);
        Assert.AreEqual(82, body.Style.LineHeight);
        Assert.AreEqual(TextAlign.Center, body.Style.TextAlign);
        Assert.AreEqual(0.6f, body.Style.AutofitMinRatio);
        Assert.AreEqual("", body.Style.Text);
        return Task.CompletedTask;
    });
}

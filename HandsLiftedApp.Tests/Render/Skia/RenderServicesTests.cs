using HandsLiftedApp.Data.Data.Models.Types;
using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>The font and asset seams (<see cref="RenderServices"/>): the renderer must go through them, not around them.</summary>
[TestClass]
public class RenderServicesTests
{
    private IFontProvider _fonts = null!;
    private IAssetSource _assets = null!;

    [TestInitialize]
    public void Save()
    {
        _fonts = RenderServices.Fonts;
        _assets = RenderServices.Assets;
    }

    [TestCleanup]
    public void Restore()
    {
        RenderServices.Fonts = _fonts;
        RenderServices.Assets = _assets;
    }

    private sealed class RecordingFonts : IFontProvider
    {
        public List<(string Family, int Weight, bool Italic)> Calls { get; } = new();

        public SKTypeface Get(string family, int weight, bool italic)
        {
            Calls.Add((family, weight, italic));
            return SKTypeface.Default;
        }
    }

    // ── Fonts ──────────────────────────────────────────────────────────────────

    [TestMethod]
    public Task CustomSlideText_AsksTheFontProvider() => DispatcherTestThread.Run(() =>
    {
        var fonts = new RecordingFonts();
        RenderServices.Fonts = fonts;
        var el = new TextElement { FontFamilyAsText = "Custom Face", FontWeight = SlideFontWeight.Bold, Italic = true };

        using var font = CustomSlideTextLayout.CreateFont(el);

        CollectionAssert.AreEqual(new[] { ("Custom Face", 700, true) }, fonts.Calls);
        return Task.CompletedTask;
    });

    [TestMethod]
    public void CoreRegistersAvaloniaAssetSource_ByDefault()
    {
        // Restore() puts back whatever was registered when the test started: the Core module initializer's choice.
        Assert.IsInstanceOfType(_assets, typeof(AvaloniaAssetSource));

        Assert.AreEqual(DateTime.MinValue, _assets.GetStamp("avares://HandsLiftedApp.Core/Assets/anything.png"));
        Assert.IsNull(_assets.GetStamp(Path.Combine(Path.GetTempPath(), "HandsLiftedGolden", "no-such-file.png")));
        Assert.IsNull(_assets.Open(Path.Combine(Path.GetTempPath(), "HandsLiftedGolden", "no-such-file.png")));
    }
}

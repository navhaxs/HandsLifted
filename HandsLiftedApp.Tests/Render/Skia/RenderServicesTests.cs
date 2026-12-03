using Avalonia.Media;
using Avalonia.Threading;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using HandsLiftedApp.Rendering;
using PureSongBuilder = HandsLiftedApp.Rendering.Builders.SongSlideSpecBuilder;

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

    private sealed class FakeAssets : IAssetSource
    {
        private readonly Dictionary<string, (byte[] Bytes, DateTime Stamp)> _files = new();
        public int Opens { get; private set; }

        public void Set(string path, DateTime stamp) => _files[path] = (SolidPng(Colors.Red), stamp);

        public Stream? Open(string path)
        {
            Opens++;
            return _files.TryGetValue(path, out var f) ? new MemoryStream(f.Bytes) : null;
        }

        public DateTime? GetStamp(string path) => _files.TryGetValue(path, out var f) ? f.Stamp : null;
    }

    private static byte[] SolidPng(Color c)
    {
        using var bmp = new SKBitmap(8, 8);
        bmp.Erase(new SKColor(c.R, c.G, c.B, c.A));
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static ThemeSnapshot Snapshot() => new(
        FontFamily: "Test Family", FontWeight: 700, Italic: true,
        FontSize: 60, LineHeight: 72, LineHeightEm: 1.2f,
        TextColor: SKColors.White, TextAlign: TextAlign.Center,
        AutofitEnabled: false, AutofitMinFontSizeRatio: 0.5f,
        TitleFontSize: 90, CopyrightFontSize: 30,
        TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center, CopyrightTextAlign: TextAlign.Center,
        Shadow: null, BackgroundColor: SKColors.Black, BackgroundOpacity: 100, BackgroundGraphicPath: null);

    // ── Fonts ──────────────────────────────────────────────────────────────────

    [TestMethod]
    public void SpecBuilders_AskTheFontProvider_ForTheThemesFont()
    {
        var fonts = new RecordingFonts();
        RenderServices.Fonts = fonts;

        // A snapshot built by hand: no Avalonia theme (and no dispatcher) involved.
        var spec = PureSongBuilder.Build("One\nTwo", Snapshot(), hasMotionBackground: false);

        Assert.AreEqual(2, spec.Elements.Count);
        Assert.IsTrue(fonts.Calls.Count >= 3, "one measuring typeface plus one per element");
        Assert.IsTrue(fonts.Calls.All(c => c == ("Test Family", 700, true)));
    }

    [TestMethod]
    public Task CustomSlideText_AsksTheFontProvider() => DispatcherTestThread.Run(() =>
    {
        var fonts = new RecordingFonts();
        RenderServices.Fonts = fonts;
        var el = new TextElement { FontFamilyAsText = "Custom Face", FontWeight = FontWeight.Bold, Italic = true };

        using var font = CustomSlideTextLayout.CreateFont(el);

        CollectionAssert.AreEqual(new[] { ("Custom Face", 700, true) }, fonts.Calls);
        return Task.CompletedTask;
    });

    [TestMethod]
    public void SystemFontProvider_ReturnsAFreshTypefaceEachCall()
    {
        var provider = new SystemFontProvider();
        using var a = provider.Get("Arial", 400, false);
        using var b = provider.Get("Arial", 400, false);
        Assert.IsNotNull(a);
        Assert.IsNotNull(b);
    }

    // ── Assets ─────────────────────────────────────────────────────────────────

    [TestMethod]
    public void SlideImageCache_LoadsThroughTheAssetSource_AndRevalidatesByStamp()
    {
        var assets = new FakeAssets();
        RenderServices.Assets = assets;
        const string path = "fake-assets/cache-test-1.png";
        assets.Set(path, new DateTime(2026, 1, 1));

        var first = SlideImageCache.Get(path);
        var again = SlideImageCache.Get(path);

        Assert.IsNotNull(first);
        Assert.AreEqual(8, first.Width);
        Assert.AreSame(first, again);
        Assert.AreEqual(1, assets.Opens, "same stamp: served from the cache");

        assets.Set(path, new DateTime(2026, 2, 2));   // changed on "disk"
        var reloaded = SlideImageCache.Get(path);

        Assert.IsNotNull(reloaded);
        Assert.AreNotSame(first, reloaded);
        Assert.AreEqual(2, assets.Opens, "new stamp: reloaded");
    }

    [TestMethod]
    public void SlideImageCache_MissingAsset_ReturnsNullWithoutOpening()
    {
        var assets = new FakeAssets();
        RenderServices.Assets = assets;

        Assert.IsNull(SlideImageCache.Get("fake-assets/does-not-exist.png"));
        Assert.AreEqual(0, assets.Opens);
    }

    [TestMethod]
    public void SlideRenderer_ImageBackground_LoadsThroughTheAssetSource()
    {
        var assets = new FakeAssets();
        RenderServices.Assets = assets;
        const string path = "fake-assets/renderer-bg-1.png";
        assets.Set(path, DateTime.MinValue);
        var spec = new SlideRenderSpec(new ImageBackground(path), Array.Empty<RenderElement>());

        using var bitmap = SlideRenderer.RenderToSKBitmap(spec, 64, 36);

        Assert.AreEqual(1, assets.Opens);
        var px = bitmap.GetPixel(32, 18);
        Assert.AreEqual(255, px.Red);
        Assert.AreEqual(0, px.Green);
    }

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

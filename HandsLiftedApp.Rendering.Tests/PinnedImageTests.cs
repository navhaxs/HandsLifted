using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

/// <summary>
/// The pinned logo image must follow edits to its file without ever (a) changing under a slide that is on
/// screen, or (b) making a slide load wait on a slow disk.
/// </summary>
[TestClass]
public class PinnedImageTests
{
    private const string Path = "logo.png";
    private static readonly TimeSpan Healthy = TimeSpan.FromSeconds(5);

    private IAssetSource _assets = null!;
    private FakeAssets _fake = null!;

    [TestInitialize]
    public void Setup()
    {
        _assets = RenderServices.Assets;
        _fake = new FakeAssets();
        RenderServices.Assets = _fake;
        PinnedImage.Reset();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _fake.ReleaseStall();
        RenderServices.Assets = _assets;
        PinnedImage.Reset();
    }

    private sealed class FakeAssets : IAssetSource
    {
        private readonly object _gate = new();
        private byte[]? _bytes;
        private DateTime? _stamp;
        private readonly ManualResetEventSlim _stall = new(true);

        public int Opens;

        public void Set(SKColor colour, DateTime stamp)
        {
            lock (_gate) { _bytes = SolidPng(colour); _stamp = stamp; }
        }

        public void SetGarbage(DateTime stamp)
        {
            lock (_gate) { _bytes = new byte[] { 1, 2, 3, 4 }; _stamp = stamp; }
        }

        public void Remove()
        {
            lock (_gate) { _bytes = null; _stamp = null; }
        }

        public void StallStatCalls() => _stall.Reset();
        public void ReleaseStall() => _stall.Set();

        public Stream? Open(string path)
        {
            Interlocked.Increment(ref Opens);
            lock (_gate) return _bytes == null ? null : new MemoryStream(_bytes);
        }

        public DateTime? GetStamp(string path)
        {
            _stall.Wait(); // a share that does not answer
            lock (_gate) return _stamp;
        }
    }

    private static byte[] SolidPng(SKColor c)
    {
        using var bmp = new SKBitmap(8, 8);
        bmp.Erase(c);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKColor Live() => PinnedImage.TryGetLive(Path)!.GetPixel(0, 0);

    private static readonly DateTime T1 = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T2 = T1.AddMinutes(5);

    [TestMethod]
    public async Task Edit_IsShown_OnTheFirstLoadAfterIt_WhenTheDiskIsHealthy()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);
        var onScreen = PinnedImage.TryGetLive(Path)!;
        Assert.AreEqual(SKColors.Red, onScreen.GetPixel(0, 0));

        _fake.Set(SKColors.Blue, T2);
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);

        Assert.AreEqual(SKColors.Blue, Live());
        // The bitmap a slide was already drawing is untouched.
        Assert.AreEqual(SKColors.Red, onScreen.GetPixel(0, 0));
    }

    [TestMethod]
    public async Task Edit_NeverChangesTheLiveImage_UntilTheNextLoad()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);
        var before = PinnedImage.TryGetLive(Path);

        // The file changes while the logo is on screen, and nothing starts a slide load.
        _fake.Set(SKColors.Blue, T2);
        await Task.Delay(100);

        Assert.AreSame(before, PinnedImage.TryGetLive(Path));
        Assert.AreEqual(SKColors.Red, Live());
    }

    [TestMethod]
    public async Task StalledDisk_DoesNotHoldUpTheLoad_AndTheEditArrivesOnTheNextOne()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);

        _fake.Set(SKColors.Blue, T2);
        _fake.StallStatCalls();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await PinnedImage.RefreshAndPromoteAsync(Path, TimeSpan.FromMilliseconds(100), TimeSpan.Zero);
        sw.Stop();

        Assert.IsTrue(sw.Elapsed < TimeSpan.FromSeconds(2), $"load waited {sw.Elapsed} on a stalled share");
        Assert.AreEqual(SKColors.Red, Live(), "stalled check must not change what is shown");

        _fake.ReleaseStall();

        // The abandoned check finishes in the background; a later load picks its result up.
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && Live() != SKColors.Blue)
        {
            await PinnedImage.RefreshAndPromoteAsync(Path, TimeSpan.FromMilliseconds(100), TimeSpan.Zero);
            await Task.Delay(20);
        }

        Assert.AreEqual(SKColors.Blue, Live());
    }

    [TestMethod]
    public async Task HalfWrittenFile_KeepsTheOldImage_AndIsRetried()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);

        _fake.SetGarbage(T2);
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);
        Assert.AreEqual(SKColors.Red, Live());

        _fake.Set(SKColors.Blue, T2); // the save finished, same timestamp as the failed attempt
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);
        Assert.AreEqual(SKColors.Blue, Live());
    }

    [TestMethod]
    public async Task MissingFile_KeepsTheOldImage()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);

        _fake.Remove();
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);

        Assert.AreEqual(SKColors.Red, Live());
    }

    [TestMethod]
    public async Task UnchangedFile_IsNotDecodedAgain()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);
        var opens = _fake.Opens;

        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.Zero);

        Assert.AreEqual(opens, _fake.Opens);
    }

    [TestMethod]
    public async Task Checks_AreThrottled()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);

        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.FromMinutes(1));
        _fake.Set(SKColors.Blue, T2);
        await PinnedImage.RefreshAndPromoteAsync(Path, Healthy, TimeSpan.FromMinutes(1)); // within the interval: no check

        Assert.AreEqual(SKColors.Red, Live());
    }

    [TestMethod]
    public void PinnedImage_IsWhatTheRendererDraws_AndIsNotEvictedByOtherImages()
    {
        _fake.Set(SKColors.Red, T1);
        PinnedImage.Pin(Path);
        var pinned = PinnedImage.TryGetLive(Path);

        // Preload more images than the renderer's LRU holds; the logo must survive.
        for (var i = 0; i < 40; i++)
        {
            var p = $"other{i}.png";
            _fake.Set(SKColors.Green, T1);
            SlideRenderer.Preload(new SlideRenderSpec(new ImageBackground(p), Array.Empty<RenderElement>()));
        }

        Assert.AreSame(pinned, PinnedImage.TryGetLive(Path));
    }
}

using HandsLiftedApp.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Services;

[TestClass]
public class ThumbnailRenderSizeTests
{
    [TestMethod]
    public void ComputeWidth_MeasuredSlot_IsExactNotBucketed()
    {
        // slot 272 DIP - 4 margin = 268 px at 100% scaling; not rounded up to 272.
        Assert.AreEqual(268, ThumbnailRenderSize.ComputeWidth(80, 290, 80, 1, measuredGridSlotWidth: 272));
        // 150% scaling: 268 * 1.5 = 402
        Assert.AreEqual(402, ThumbnailRenderSize.ComputeWidth(80, 290, 80, 1.5, measuredGridSlotWidth: 272));
    }

    [TestMethod]
    public void ComputeWidth_MeasuredSlot_IsClamped()
    {
        Assert.AreEqual(ThumbnailRenderSize.MaxWidth, ThumbnailRenderSize.ComputeWidth(80, 290, 80, 1, 5000));
        Assert.AreEqual(ThumbnailRenderSize.MinWidth, ThumbnailRenderSize.ComputeWidth(80, 290, 10, 1, 20));
    }

    [TestMethod]
    public void ImageThumbnailCache_ReusesSameKey_AndEvictsOverCap()
    {
        var cache = new ImageThumbnailCache(maxBytes: 2 * 4 * 10 * 10); // room for two 10x10 bitmaps
        var made = 0;
        Avalonia.Media.Imaging.Bitmap? Make() { made++; return new Avalonia.Media.Imaging.WriteableBitmap(
            new Avalonia.PixelSize(10, 10), new Avalonia.Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888,
            Avalonia.Platform.AlphaFormat.Opaque); }

        var a1 = cache.GetOrCreate("missing-a.png", 10, Make);
        var a2 = cache.GetOrCreate("missing-a.png", 10, Make);
        Assert.AreSame(a1, a2);
        Assert.AreEqual(1, made);

        cache.GetOrCreate("missing-a.png", 20, Make);
        cache.GetOrCreate("missing-a.png", 30, Make); // third entry: oldest (width 10) is evicted
        Assert.AreEqual(2, cache.Count);
        cache.GetOrCreate("missing-a.png", 10, Make);
        Assert.AreEqual(4, made);
    }

    [TestMethod]
    public void ComputeWidth_RoundsUpToStepBucket()
    {
        // grid: 290 * 80% - 4 margin = 228 px at 100% scaling -> next multiple of 16 is 240.
        // song editor: 240 * 80% = 192, smaller than the grid.
        Assert.AreEqual(240, ThumbnailRenderSize.ComputeWidth(80, 290, 80, 1));
    }

    [TestMethod]
    public void ComputeWidth_ScalesWithDisplayScaling()
    {
        // 228 px * 2 = 456 -> 464
        Assert.AreEqual(464, ThumbnailRenderSize.ComputeWidth(80, 290, 80, 2));
    }

    [TestMethod]
    public void ComputeWidth_UsesSongEditorWidthWhenLarger()
    {
        // grid: 290 * 50% - 4 = 141; song editor: 240 * 150% = 360 -> rounded up to 368
        Assert.AreEqual(368, ThumbnailRenderSize.ComputeWidth(50, 290, 150, 1));
    }

    [TestMethod]
    public void ComputeWidth_ClampsToMinAndMax()
    {
        Assert.AreEqual(ThumbnailRenderSize.MinWidth, ThumbnailRenderSize.ComputeWidth(10, 290, 10, 1));
        Assert.AreEqual(ThumbnailRenderSize.MaxWidth, ThumbnailRenderSize.ComputeWidth(400, 290, 80, 3));
    }

    [TestMethod]
    public void ComputeWidth_NeverBelowOneBucket_ForTinyOrNegativeInput()
    {
        Assert.AreEqual(ThumbnailRenderSize.MinWidth, ThumbnailRenderSize.ComputeWidth(0, 290, 0, 1));
        Assert.AreEqual(ThumbnailRenderSize.MinWidth, ThumbnailRenderSize.ComputeWidth(-50, 290, -50, 0));
    }
}

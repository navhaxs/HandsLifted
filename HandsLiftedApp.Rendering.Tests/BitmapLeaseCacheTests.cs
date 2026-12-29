using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class BitmapLeaseCacheTests
{
    private static bool IsDisposed(SKBitmap bitmap) => bitmap.Handle == IntPtr.Zero;

    [TestMethod]
    public void Evicted_BitmapWithoutALease_IsDisposed()
    {
        var cache = new BitmapLeaseCache<string>(1);
        var first = new SKBitmap(4, 4);
        cache.Add("a", first).Dispose();

        cache.Add("b", new SKBitmap(4, 4)).Dispose();

        Assert.IsTrue(IsDisposed(first));
        Assert.IsNull(cache.TryAcquire("a"));
    }

    [TestMethod]
    public void Evicted_BitmapInUse_IsDisposedOnlyWhenTheLastLeaseEnds()
    {
        var cache = new BitmapLeaseCache<string>(1);
        var first = new SKBitmap(4, 4);
        var drawingOnOneThread = cache.Add("a", first);
        var drawingOnAnother = cache.TryAcquire("a")!;

        cache.Add("b", new SKBitmap(4, 4)).Dispose();
        Assert.IsFalse(IsDisposed(first));

        drawingOnOneThread.Dispose();
        drawingOnOneThread.Dispose(); // a second dispose must not release the other thread's lease
        Assert.IsFalse(IsDisposed(first));

        drawingOnAnother.Dispose();
        Assert.IsTrue(IsDisposed(first));
    }

    [TestMethod]
    public void Add_WhenTheKeyIsAlreadyThere_KeepsTheExistingBitmap()
    {
        var cache = new BitmapLeaseCache<string>(2);
        var first = new SKBitmap(4, 4);
        var second = new SKBitmap(4, 4);
        cache.Add("a", first).Dispose();

        using var lease = cache.Add("a", second);

        Assert.AreSame(first, lease.Bitmap);
        Assert.IsTrue(IsDisposed(second));
    }

    [TestMethod]
    public void Acquire_MarksTheEntryAsRecentlyUsed()
    {
        var cache = new BitmapLeaseCache<string>(2);
        cache.Add("a", new SKBitmap(4, 4)).Dispose();
        cache.Add("b", new SKBitmap(4, 4)).Dispose();
        cache.TryAcquire("a")!.Dispose();

        cache.Add("c", new SKBitmap(4, 4)).Dispose();

        using var kept = cache.TryAcquire("a");
        Assert.IsNotNull(kept);
        Assert.IsNull(cache.TryAcquire("b"));
    }
}

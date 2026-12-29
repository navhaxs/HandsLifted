using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class MainFrameTests
{
    private const int Width = 64;
    private const int Height = 36;

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static SlideRenderSpec Solid(SKColor colour) => new(new SolidBackground(colour), Array.Empty<RenderElement>());

    private static SKImage Picture(SKColor colour)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(colour);
        return surface.Snapshot();
    }

    private static SKColor Draw(SlideFrame slide, SKImage? motion = null, float motionOpacity = 0f,
        bool isVideoSlide = false, SKImage? video = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
            MainFrameRenderer.Draw(canvas, slide, motion, motionOpacity, isVideoSlide, video, Width, Height);
        return bitmap.GetPixel(Width / 2, Height / 2);
    }

    private static readonly SlideFrame Nothing = new(null, null, 1f, 0);

    // ── Cross-fade ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void Transition_KeepsTheOldSlideUntilTheFadeEnds()
    {
        var transition = new SlideTransition();
        var a = Solid(SKColors.Red);
        var b = Solid(SKColors.Blue);
        transition.Show(a, TimeSpan.Zero, Ms(0));

        transition.Show(b, Ms(100), Ms(1000));
        var half = transition.Sample(Ms(1050));
        var done = transition.Sample(Ms(1100));

        Assert.AreSame(b, half.Current);
        Assert.AreSame(a, half.Previous);
        Assert.AreEqual(0.5f, half.Progress, 0.001f);
        Assert.IsTrue(half.IsAnimating);
        Assert.IsNull(done.Previous);
        Assert.IsFalse(done.IsAnimating);
    }

    [TestMethod]
    public void Transition_InterruptedPartWay_FadesFromTheSlideThatWasComingIn()
    {
        var transition = new SlideTransition();
        var b = Solid(SKColors.Blue);
        transition.Show(Solid(SKColors.Red), TimeSpan.Zero, Ms(0));
        transition.Show(b, Ms(100), Ms(1000));
        var before = transition.Sample(Ms(1040)).Version;

        transition.Show(null, Ms(100), Ms(1050));
        var sample = transition.Sample(Ms(1050));

        Assert.AreSame(b, sample.Previous);
        Assert.IsNull(sample.Current);
        Assert.AreNotEqual(before, sample.Version);
    }

    [TestMethod]
    public void Transition_ToNothing_EndsBlack()
    {
        var transition = new SlideTransition();
        transition.Show(Solid(SKColors.Red), TimeSpan.Zero, Ms(0));

        transition.Show(null, Ms(100), Ms(1000));

        Assert.AreEqual(SKColors.Black, Draw(transition.Sample(Ms(1100))));
    }

    // ── Layers ─────────────────────────────────────────────────────────────────

    [TestMethod]
    public void NothingLive_IsOpaqueBlack() => Assert.AreEqual(SKColors.Black, Draw(Nothing));

    [TestMethod]
    public void MotionBackground_ShowsThroughATransparentSlide_AtItsOpacity()
    {
        using var motion = Picture(new SKColor(200, 100, 0));
        var slide = new SlideFrame(new SlideRenderSpec(new TransparentBackground(), Array.Empty<RenderElement>()), null, 1f, 0);

        Assert.AreEqual(new SKColor(200, 100, 0), Draw(slide, motion, 1f));

        var half = Draw(slide, motion, 0.5f);
        Assert.AreEqual(100, half.Red, 2);
        Assert.AreEqual(50, half.Green, 2);
        Assert.AreEqual(255, half.Alpha);
    }

    [TestMethod]
    public void AnOpaqueSlide_CoversTheMotionBackground()
    {
        using var motion = Picture(SKColors.Green);

        Assert.AreEqual(SKColors.Red, Draw(new SlideFrame(Solid(SKColors.Red), null, 1f, 0), motion, 1f));
    }

    [TestMethod]
    public void AVideoSlide_CoversEverything_AndIsBlackBeforeItsFirstFrame()
    {
        using var motion = Picture(SKColors.Green);
        using var video = Picture(SKColors.Yellow);
        var slide = new SlideFrame(Solid(SKColors.Red), null, 1f, 0);

        Assert.AreEqual(SKColors.Yellow, Draw(slide, motion, 1f, isVideoSlide: true, video));
        Assert.AreEqual(SKColors.Black, Draw(slide, motion, 1f, isVideoSlide: true));
    }
}

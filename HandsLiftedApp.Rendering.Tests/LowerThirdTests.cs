using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class LowerThirdTests
{
    private static LowerThirdLayout Lyrics(string text) => LowerThirdLayout.Create(new LowerThirdLyrics(text));

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    // ── Fade ───────────────────────────────────────────────────────────────────

    [TestMethod]
    public void Transition_FromNothing_FadesTheWholeFrameIn()
    {
        var transition = new LowerThirdTransition();
        var a = Lyrics("a");

        transition.Show(a, Ms(100), Ms(1000));
        var half = transition.Sample(Ms(1050));
        var done = transition.Sample(Ms(1100));

        Assert.IsNull(half.Under);
        Assert.AreSame(a, half.Over);
        Assert.AreEqual(1f, half.OverOpacity);
        Assert.AreEqual(0.5f, half.OutputAlpha, 0.001f);
        Assert.IsTrue(half.IsAnimating);
        Assert.AreEqual(1f, done.OutputAlpha);
        Assert.IsFalse(done.IsAnimating);
    }

    [TestMethod]
    public void Transition_BetweenTwo_FadesTheNewOneOverTheOpaqueOld()
    {
        var transition = new LowerThirdTransition();
        var a = Lyrics("a");
        var b = Lyrics("b");
        transition.Show(a, TimeSpan.Zero, Ms(0));

        transition.Show(b, Ms(100), Ms(1000));
        var frame = transition.Sample(Ms(1025));

        Assert.AreSame(a, frame.Under);
        Assert.AreSame(b, frame.Over);
        Assert.AreEqual(0.25f, frame.OverOpacity, 0.001f);
        Assert.AreEqual(1f, frame.OutputAlpha);
    }

    [TestMethod]
    public void Transition_ToNothing_FadesTheWholeFrameOut()
    {
        var transition = new LowerThirdTransition();
        var a = Lyrics("a");
        transition.Show(a, TimeSpan.Zero, Ms(0));

        transition.Show(null, Ms(100), Ms(1000));
        var frame = transition.Sample(Ms(1075));
        var done = transition.Sample(Ms(2000));

        Assert.AreSame(a, frame.Under);
        Assert.IsNull(frame.Over);
        Assert.AreEqual(0.25f, frame.OutputAlpha, 0.001f);
        Assert.IsNull(done.Under);
        Assert.IsNull(done.Over);
    }

    [TestMethod]
    public void Transition_Interrupted_StartsFromThePreviousTarget()
    {
        var transition = new LowerThirdTransition();
        var a = Lyrics("a");
        var b = Lyrics("b");
        var c = Lyrics("c");
        transition.Show(a, TimeSpan.Zero, Ms(0));
        transition.Show(b, Ms(100), Ms(0));

        transition.Show(c, Ms(100), Ms(10));
        var frame = transition.Sample(Ms(20));

        Assert.AreSame(b, frame.Under);
        Assert.AreSame(c, frame.Over);
    }

    [TestMethod]
    public void Transition_Replace_SwapsTheTextWithoutRestartingTheFade()
    {
        var transition = new LowerThirdTransition();
        transition.Show(Lyrics("a"), TimeSpan.Zero, Ms(0));
        var before = transition.Sample(Ms(500));
        var edited = Lyrics("edited");

        transition.Replace(edited);
        var after = transition.Sample(Ms(500));

        Assert.AreSame(edited, after.Over);
        Assert.IsFalse(after.IsAnimating);
        Assert.AreNotEqual(before.Version, after.Version);
    }

    // ── Layout ─────────────────────────────────────────────────────────────────

    [TestMethod]
    public void Layout_LongLyricLine_IsShrunkToFit()
    {
        var shortLine = Lyrics("Amazing grace");
        var longLine = Lyrics(string.Join(" ", Enumerable.Repeat("Amazing grace", 20)));

        Assert.AreEqual(1f, shortLine.Scale);
        Assert.IsTrue(longLine.Scale < 1f);
        Assert.AreEqual(0f, longLine.Origin.X, 0.5f);
    }

    [TestMethod]
    public void Layout_LongCopyright_WrapsInsteadOfShrinking()
    {
        var copyright = string.Join(" ", Enumerable.Repeat("Publishing", 30));

        var layout = LowerThirdLayout.Create(new LowerThirdSongTitle("Title", copyright));

        Assert.IsTrue(layout.Runs.Select(r => r.Baseline).Distinct().Count() > 2);
    }

    [TestMethod]
    public void Layout_CharactersTheFontLacks_UseAFallbackFace()
    {
        var layout = Lyrics("Grace 恩典");
        var primary = layout.Runs[0].Typeface;

        foreach (var run in layout.Runs)
            foreach (var rune in run.Text.EnumerateRunes())
                if (rune.Value != ' ')
                    Assert.AreNotEqual(0, run.Typeface.GetGlyph(rune.Value), $"No glyph for {rune}");
        Assert.IsTrue(layout.Runs.Any(r => r.Typeface.FamilyName != primary.FamilyName));
    }

    // ── Pixels ─────────────────────────────────────────────────────────────────

    private static SKColor[] Render(LowerThirdFrame frame)
    {
        var bytes = new byte[1920 * 1080 * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            LowerThirdRenderer.RenderStraightAlpha(
                frame, handle.AddrOfPinnedObject(), 1920, 1080, SKColorType.Bgra8888, backgroundPath: null);
        }
        finally
        {
            handle.Free();
        }

        return Enumerable.Range(0, 1920 * 1080)
            .Select(i => new SKColor(bytes[i * 4 + 2], bytes[i * 4 + 1], bytes[i * 4], bytes[i * 4 + 3]))
            .ToArray();
    }

    [TestMethod]
    public void Render_TextIsStraightAlphaOnTransparency_AndScaledByTheOutputAlpha()
    {
        var layout = Lyrics("Amazing grace");

        var full = Render(new LowerThirdFrame(null, layout, 1f, 1f, false, 0));
        var half = Render(new LowerThirdFrame(null, layout, 1f, 0.5f, true, 0));

        Assert.AreEqual(0, full[0].Alpha);
        Assert.AreEqual(255, full.Max(c => c.Alpha));
        Assert.AreEqual(128, half.Max(c => c.Alpha));
        // Straight alpha: a soft edge keeps the text colour; premultiplied it would be nearly black.
        var edge = full.First(c => c.Alpha is > 100 and < 160);
        Assert.AreEqual(0x1f, edge.Red, 4);
        Assert.AreEqual(0x17, edge.Green, 4);
    }

    [TestMethod]
    public void Render_NothingToShow_IsFullyTransparent()
    {
        var pixels = Render(new LowerThirdFrame(null, null, 1f, 1f, false, 0));

        Assert.IsTrue(pixels.All(c => c.Alpha == 0));
    }
}

using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Tests.TestSupport;

/// <summary>
/// Tolerance-based golden-image comparison for the slide renderer.
/// Baselines live in <c>HandsLiftedApp.Tests/Render/Golden</c> (committed). They pin what the renderer draws today, so a
/// refactor of the rendering code can prove it did not change the output. They are NOT cross-machine pixel-exact:
/// font rasterisation differs per OS (see the cloud-slides brainstorm), so a small fraction of pixels may differ.
/// Regenerate after an intended visual change with the environment variable <c>UPDATE_GOLDENS=1</c> (then review the PNGs).
/// On failure the actual image and a diff image are written to <c>golden-failures</c> next to the test binaries.
/// </summary>
internal static class GoldenImage
{
    /// <summary>A pixel counts as different when any channel differs by more than this (0-255).</summary>
    private const int ChannelTolerance = 16;

    /// <summary>Fraction of pixels allowed to differ (anti-aliasing noise).</summary>
    private const double MaxDifferingFraction = 0.002;

    private static string SourceDir([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static string GoldenDir => Path.GetFullPath(Path.Combine(SourceDir(), "..", "Render", "Golden"));

    private static bool UpdateMode => Environment.GetEnvironmentVariable("UPDATE_GOLDENS") == "1";

    public static void AssertMatches(string name, SKBitmap actual)
    {
        var goldenPath = Path.Combine(GoldenDir, name + ".png");

        if (UpdateMode)
        {
            Directory.CreateDirectory(GoldenDir);
            Save(actual, goldenPath);
            return;
        }

        if (!File.Exists(goldenPath))
            Assert.Fail($"No golden image '{name}.png'. Run the tests once with UPDATE_GOLDENS=1 to create it, then review it: {goldenPath}");

        using var expected = SKBitmap.Decode(goldenPath);
        Assert.IsNotNull(expected, $"Could not decode golden image {goldenPath}");

        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            SaveFailure(name, actual, null);
            Assert.Fail($"'{name}': size {actual.Width}x{actual.Height}, golden is {expected.Width}x{expected.Height}.");
        }

        var exp = expected.Pixels;
        var act = actual.Pixels;
        var diff = new SKBitmap(actual.Width, actual.Height);
        var diffPixels = new SKColor[exp.Length];
        int differing = 0;
        for (int i = 0; i < exp.Length; i++)
        {
            var e = exp[i];
            var a = act[i];
            int d = Math.Max(Math.Max(Math.Abs(e.Red - a.Red), Math.Abs(e.Green - a.Green)),
                             Math.Max(Math.Abs(e.Blue - a.Blue), Math.Abs(e.Alpha - a.Alpha)));
            if (d > ChannelTolerance)
            {
                differing++;
                diffPixels[i] = SKColors.Red;
            }
            else
            {
                diffPixels[i] = new SKColor(a.Red, a.Green, a.Blue, 60);
            }
        }

        double fraction = (double)differing / exp.Length;
        if (fraction > MaxDifferingFraction)
        {
            diff.Pixels = diffPixels;
            var dir = SaveFailure(name, actual, diff);
            diff.Dispose();
            Assert.Fail($"'{name}': {differing} pixels ({fraction:P3}) differ from the golden image (allowed {MaxDifferingFraction:P1}). Actual and diff written to {dir}");
        }

        diff.Dispose();
    }

    private static string SaveFailure(string name, SKBitmap actual, SKBitmap? diff)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "golden-failures");
        Directory.CreateDirectory(dir);
        Save(actual, Path.Combine(dir, name + ".actual.png"));
        if (diff != null) Save(diff, Path.Combine(dir, name + ".diff.png"));
        return dir;
    }

    private static void Save(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }
}

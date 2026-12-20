using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Platform;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class AudioLevelMeterUiTests
{
    private const int WindowWidth = 300;

    // Bar rows inside the 18 DIP meter: L bar 0-6, 2 DIP gap, R bar 9-15 (sample the middle of each).
    private const int RowL = 3;
    private const int RowR = 12;

    private static (AudioLevelMeter Meter, Window Window) Host(double levelL, double levelR)
    {
        var meter = new AudioLevelMeter
        {
            LevelL = levelL,
            LevelR = levelR,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        var window = new Window { Width = WindowWidth, Height = 60, Background = Brushes.Black, Content = meter };
        window.Show();
        UiTestHelpers.Settle();
        return (meter, window);
    }

    /// <summary>Reads one row of the captured frame as (r, g, b) triples.</summary>
    private static (byte R, byte G, byte B)[] ReadRow(Window window, int y)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.IsNotNull(frame, "headless frame capture returned nothing");
        using var fb = frame.Lock();
        var bgra = fb.Format == PixelFormat.Bgra8888;
        Assert.IsTrue(bgra || fb.Format == PixelFormat.Rgba8888, $"unexpected frame format {fb.Format}");

        var width = Math.Min(fb.Size.Width, WindowWidth);
        var bytes = new byte[width * 4];
        Marshal.Copy(fb.Address + y * fb.RowBytes, bytes, 0, bytes.Length);
        var row = new (byte, byte, byte)[width];
        for (var x = 0; x < width; x++)
        {
            var (c0, c1, c2) = (bytes[x * 4], bytes[x * 4 + 1], bytes[x * 4 + 2]);
            row[x] = bgra ? (c2, c1, c0) : (c0, c1, c2);
        }
        return row;
    }

    // The dark track is about #2a2a2a; any bar colour has a channel well above this.
    private static bool IsLit((byte R, byte G, byte B) p) => Math.Max(p.R, Math.Max(p.G, p.B)) > 100;

    [TestMethod]
    public async Task Meter_DrawsBarsProportionalToLevel()
    {
        await HeadlessSession.Run(() =>
        {
            var (meter, window) = Host(levelL: -30, levelR: -60);
            Assert.AreEqual(WindowWidth, meter.Bounds.Width, 0.5);
            Assert.AreEqual(18, meter.Bounds.Height, 0.5);
            window.Screenshot("audio-meter-half");

            var litL = ReadRow(window, RowL).Count(IsLit);
            Assert.AreEqual(WindowWidth / 2, litL, 4, "-30 dB on a -60..0 scale fills half of the bar");

            var litR = ReadRow(window, RowR).Count(IsLit);
            Assert.AreEqual(0, litR, "a channel at the floor draws no lit pixels");
        });
    }

    [TestMethod]
    public async Task Meter_ColoursGreenYellowRed()
    {
        await HeadlessSession.Run(() =>
        {
            var (_, window) = Host(levelL: -1, levelR: -60);
            window.Screenshot("audio-meter-hot");

            var row = ReadRow(window, RowL);
            var low = row[WindowWidth / 5];      // -48 dB
            var mid = row[WindowWidth * 8 / 10]; // -12 dB
            var top = row[WindowWidth - 8];      // about -1.6 dB
            Assert.IsTrue(low.G > low.R + 40, $"low part should be green, was {low}");
            Assert.IsTrue(mid.R > 150 && mid.G > 120 && mid.B < 80, $"-12 dB should be yellow, was {mid}");
            Assert.IsTrue(top.R > 150 && top.G < 100, $"near 0 dB should be red, was {top}");
        });
    }

    [TestMethod]
    public async Task Meter_PeakTick_DrawnOnlyAboveFloor()
    {
        await HeadlessSession.Run(() =>
        {
            var (meter, window) = Host(levelL: -60, levelR: -60);
            Assert.AreEqual(0, ReadRow(window, RowL).Count(IsLit), "no peak, no level: nothing lit");

            meter.PeakL = -20;
            UiTestHelpers.Settle();
            var lit = ReadRow(window, RowL).Select((p, x) => (p, x)).Where(t => IsLit(t.p)).ToList();
            Assert.IsTrue(lit.Count is > 0 and <= 4, $"a peak tick of a few pixels, got {lit.Count}");
            Assert.AreEqual(WindowWidth * 2 / 3, lit[0].x, 4, "-20 dB sits two thirds along the bar");
        });
    }
}

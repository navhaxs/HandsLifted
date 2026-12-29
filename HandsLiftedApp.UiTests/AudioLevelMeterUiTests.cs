using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Platform;
using HandsLiftedApp.Core.Audio;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Render;
using HandsLiftedApp.Core.Render.VideoLayer;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.UiTests.Support;
using HandsLiftedApp.Views.ControlModules;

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

    private static (VideoSlideControlView View, Window Window) HostVideoControls(VideoSlideInstance slide)
    {
        var view = new VideoSlideControlView { DataContext = slide };
        var window = new Window { Width = 420, Height = 300, Content = view };
        window.Show();
        UiTestHelpers.Settle();
        return (view, window);
    }

    [TestMethod]
    public async Task VideoSlideControlView_ContainsMeterBoundToSlide()
    {
        await HeadlessSession.Run(() =>
        {
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4");
            slide.SetLevelsForTest(-30, -12);
            var (view, window) = HostVideoControls(slide);

            var meter = view.Find<AudioLevelMeter>();
            Assert.IsNotNull(meter, "the video controls must host an AudioLevelMeter");
            Assert.AreEqual(-30, meter.LevelL);
            Assert.AreEqual(-12, meter.LevelR);
            window.Screenshot("audio-meter-in-video-controls");

            slide.SetLevelsForTest(-6, -6);
            UiTestHelpers.Settle();
            Assert.AreEqual(-6, meter.LevelL, "meter follows later level changes");
        });
    }

    // Playback belongs to VideoSlidePlayer, driven by the active slide. Views (windows) coming and going must not
    // enter or leave the slide. Level polling is the visible trace of enter/leave on a slide with no mpv context.
    [TestMethod]
    public async Task VideoSlidePlayer_EntersOncePerSlide_ViewsDoNotMatter()
    {
        await HeadlessSession.Run(() =>
        {
            // The fade-out of the old video is run at once; the new one enters when it is over.
            var player = new VideoSlidePlayer(() => null)
            {
                _schedule = (_, action) =>
                {
                    action();
                    return new NoopDisposable();
                }
            };
            var a = new VideoSlideInstance("C:\\does-not-exist.mp4", new CountingSource());
            var b = new VideoSlideInstance("C:\\does-not-exist-2.mp4", new CountingSource());

            player.Show(a);
            UiTestHelpers.Settle();
            Assert.IsTrue(a.IsLevelPolling, "active video slide starts");

            // Several windows open and close over the playing slide.
            var windows = new List<Window>();
            for (var i = 0; i < 3; i++)
            {
                var w = new Window { Width = 100, Height = 100, Content = new MpvVideoSlideRenderer { DataContext = a } };
                w.Show();
                windows.Add(w);
            }
            UiTestHelpers.Settle();
            windows[0].Close();
            windows[1].Close();
            UiTestHelpers.Settle();
            Assert.IsTrue(a.IsLevelPolling, "closing windows must not stop the video");

            windows[2].Close();
            UiTestHelpers.Settle();
            Assert.IsTrue(a.IsLevelPolling, "closing the last window must not stop the video either");

            player.Show(a);
            UiTestHelpers.Settle();
            Assert.IsTrue(a.IsLevelPolling, "re-publishing the same slide is a no-op");

            player.Show(b);
            UiTestHelpers.Settle();
            Assert.IsFalse(a.IsLevelPolling, "a new slide stops the old one");
            Assert.IsTrue(b.IsLevelPolling);

            player.Show(null);
            UiTestHelpers.Settle();
            Assert.IsFalse(b.IsLevelPolling, "no active video slide stops playback");
        });
    }

    // Navigating away from a video slide fades its layer out (views and NDI follow VideoLayerService) instead of
    // cutting it: the slide stays published, at opacity 0, until the fade is over.
    [TestMethod]
    public async Task VideoSlidePlayer_LeavingAVideo_FadesTheLayerOutBeforeRemovingIt()
    {
        await HeadlessSession.Run(() =>
        {
            var scheduled = new List<Action>();
            var player = new VideoSlidePlayer(() => null)
            {
                _schedule = (_, action) =>
                {
                    scheduled.Add(action);
                    return new NoopDisposable();
                }
            };
            var a = new VideoSlideInstance("C:\\does-not-exist.mp4", new CountingSource());
            var b = new VideoSlideInstance("C:\\does-not-exist-2.mp4", new CountingSource());
            var opacities = new List<double>();
            var durations = new List<TimeSpan>();
            player.FadeDuration = () => TimeSpan.FromMilliseconds(321);
            using var sub = VideoLayerService.Opacity.Subscribe(f =>
            {
                opacities.Add(f.Opacity);
                durations.Add(f.Duration);
            });

            player.Show(a);
            Assert.AreSame(a, VideoLayerService.CurrentSlide);
            Assert.AreEqual(1d, opacities[^1]);

            player.Show(null);
            Assert.AreSame(a, VideoLayerService.CurrentSlide, "still on screen while it fades out");
            Assert.AreEqual(0d, opacities[^1], "fading out");
            Assert.AreEqual(TimeSpan.FromMilliseconds(321), durations[^1], "as long as the user's fade duration");
            Assert.AreEqual(1, scheduled.Count);

            scheduled[0]();
            Assert.IsNull(VideoLayerService.CurrentSlide, "removed once the fade is over");

            // Video to video: the first fades out, then the second takes the layer.
            player.Show(a);
            player.Show(b);
            Assert.AreSame(a, VideoLayerService.CurrentSlide);
            Assert.AreEqual(0d, opacities[^1]);
            scheduled[^1]();
            Assert.AreSame(b, VideoLayerService.CurrentSlide);
            Assert.AreEqual(1d, opacities[^1]);

            // Song, then a video again within the fade: the old video must not come back.
            player.Show(null);
            player.Show(a);
            Assert.AreSame(b, VideoLayerService.CurrentSlide, "b is still fading out");
            Assert.AreEqual(0d, opacities[^1]);
            scheduled[^1]();
            Assert.AreSame(a, VideoLayerService.CurrentSlide);

            player.Dispose();
            Assert.IsNull(VideoLayerService.CurrentSlide);
        });
    }

    private sealed class NoopDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }

    [TestMethod]
    public async Task VideoSlideControlView_LabelsChannelsAndShowsVolumeValue()
    {
        await HeadlessSession.Run(() =>
        {
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4");
            var (view, window) = HostVideoControls(slide);
            window.Screenshot("audio-meter-labels");

            var meter = view.Find<AudioLevelMeter>()!;
            var left = view.FindByText<TextBlock>("L");
            var right = view.FindByText<TextBlock>("R");
            Assert.IsNotNull(left, "missing L channel label");
            Assert.IsNotNull(right, "missing R channel label");

            // L sits above R, and both labels line up with the meter rows.
            var meterTop = meter.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;
            var leftTop = left.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;
            var rightTop = right.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;
            Assert.IsTrue(leftTop < rightTop, "L label must be above the R label");
            Assert.AreEqual(meterTop, leftTop, 3, "L label should start at the top bar");
            Assert.AreEqual(meterTop + 9, rightTop, 3, "R label should start at the bottom bar");

            // No mpv in headless: the slider value is unknown, so the label shows mpv's default volume.
            Assert.IsNotNull(view.FindByText<TextBlock>("100%"), "missing volume value label");
        });
    }

    [TestMethod]
    public async Task VideoSlide_OnLeaveSlide_ResetsLevelsToFloor()
    {
        await HeadlessSession.Run(() =>
        {
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4");
            slide.SetLevelsForTest(-10, -10);
            slide.OnLeaveSlide();
            Assert.AreEqual(-60, slide.LevelL);
            Assert.AreEqual(-60, slide.LevelR);
            Assert.AreEqual(-60, slide.PeakL);
            Assert.AreEqual(-60, slide.PeakR);
        });
    }

    // ---- VideoSlideInstance polling lifecycle (Review Focus 5) ----

    /// <summary>Steady stereo audio with an advancing clock; <see cref="Reads"/> counts model updates.</summary>
    private sealed class CountingSource : IAudioLevelSource
    {
        private double _pts;
        public int Reads;
        public bool Paused => false;
        public double Volume => 100;
        public bool Mute => false;

        public double? AudioPts
        {
            get
            {
                Interlocked.Increment(ref Reads);
                _pts += 0.05;
                return _pts;
            }
        }

        public string? ChannelMetadata(int channel) => channel == 1 ? "-20" : "-30";
    }

    private static async Task<bool> WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            await Task.Delay(20);
        }
        UiTestHelpers.Settle();
        return condition();
    }

    /// <summary>Lets the dispatcher run for <paramref name="ms"/> so any stray timer would get to tick.</summary>
    private static async Task Pump(int ms)
    {
        for (var i = 0; i < ms / 20; i++)
        {
            UiTestHelpers.Settle();
            await Task.Delay(20);
        }
    }

    [TestMethod]
    public async Task VideoSlide_EnterSlide_PollsAndLevelsFollowSource()
    {
        await HeadlessSession.Run(async () =>
        {
            var source = new CountingSource();
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4", source);
            Assert.IsFalse(slide.IsLevelPolling, "no polling before the slide is entered");

            slide.OnEnterSlide();
            try
            {
                Assert.IsTrue(slide.IsLevelPolling);
                // The levels are smoothed, so wait for them to converge on the source's -20 / -30 dB.
                Assert.IsTrue(await WaitFor(() => Math.Abs(slide.LevelL - -20) < 1.5), $"LevelL never reached -20, was {slide.LevelL}");
                Assert.IsTrue(await WaitFor(() => Math.Abs(slide.LevelR - -30) < 1.5), $"LevelR never reached -30, was {slide.LevelR}");
                Assert.IsTrue(slide.PeakL >= slide.LevelL - 0.01, "peak is never below the level");
            }
            finally
            {
                slide.OnLeaveSlide();
            }
        });
    }

    [TestMethod]
    public async Task VideoSlide_DoubleEnter_ThenLeave_StopsAllPolling()
    {
        await HeadlessSession.Run(async () =>
        {
            var source = new CountingSource();
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4", source);

            // LivePane, the projector and the stage display each attach a renderer that enters the slide.
            slide.OnEnterSlide();
            slide.OnEnterSlide();
            Assert.IsTrue(await WaitFor(() => source.Reads > 3), "polling never started");

            slide.OnLeaveSlide();
            Assert.IsFalse(slide.IsLevelPolling);
            Assert.AreEqual(-60, slide.LevelL);
            Assert.AreEqual(-60, slide.LevelR);

            var readsAtLeave = source.Reads;
            await Pump(300);
            Assert.AreEqual(readsAtLeave, source.Reads, "a second timer from the double enter kept polling");
        });
    }

    [TestMethod]
    public async Task VideoSlide_Dispose_StopsPollingAndResetsLevels()
    {
        await HeadlessSession.Run(async () =>
        {
            var source = new CountingSource();
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4", source);
            slide.OnEnterSlide();
            Assert.IsTrue(await WaitFor(() => source.Reads > 3 && slide.LevelL > -30), "polling never started");

            slide.Dispose();
            Assert.IsFalse(slide.IsLevelPolling);
            Assert.AreEqual(-60, slide.LevelL);

            var readsAtDispose = source.Reads;
            await Pump(300);
            Assert.AreEqual(readsAtDispose, source.Reads, "the source was read after Dispose");
        });
    }

    [TestMethod]
    public async Task VideoSlide_EnterAfterDispose_DoesNotStartPolling()
    {
        await HeadlessSession.Run(async () =>
        {
            var source = new CountingSource();
            var slide = new VideoSlideInstance("C:\\does-not-exist.mp4", source);
            slide.Dispose();

            slide.OnEnterSlide();
            await Pump(300);

            Assert.IsFalse(slide.IsLevelPolling);
            Assert.AreEqual(0, source.Reads, "a disposed slide must not read the source");
            slide.OnLeaveSlide();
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

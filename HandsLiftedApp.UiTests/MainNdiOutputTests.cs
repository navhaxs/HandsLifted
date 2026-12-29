using System.Runtime.InteropServices;
using AvaloniaNDI;
using HandsLiftedApp.Core.Render.Ndi;
using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.UiTests;

/// <summary>The main NDI output's render thread, against a sender that records what it is given.</summary>
[TestClass]
public class MainNdiOutputTests
{
    private sealed record Sent(byte Blue, byte Green, byte Red, byte Alpha, int ThreadId);

    private sealed class FakeSink : INdiFrameSink
    {
        private readonly object _gate = new();
        private readonly List<Sent> _frames = new();

        public volatile bool Receivers = true;
        public volatile bool Disposed;

        public bool HasReceivers => Receivers;

        public List<Sent> Frames
        {
            get { lock (_gate) return _frames.ToList(); }
        }

        // The centre pixel.
        public void SendVideo(IntPtr pixels, int width, int height, int stride)
        {
            var bytes = new byte[4];
            Marshal.Copy(pixels + height / 2 * stride + width / 2 * 4, bytes, 0, 4);
            lock (_gate) _frames.Add(new Sent(bytes[0], bytes[1], bytes[2], bytes[3], Environment.CurrentManagedThreadId));
            Thread.Sleep(16); // as the real sender, which keeps to the frame rate
        }

        public void Dispose() => Disposed = true;
    }

    /// <summary>A video whose frames the test hands out, each one plain colour.</summary>
    private sealed class FakeFrames : IVideoFrames
    {
        private readonly object _gate = new();
        private SKColor _colour;
        private long _version;

        public volatile bool Disposed;

        public long Version
        {
            get { lock (_gate) return _version; }
        }

        public event Action? FrameReady;

        public void Play(SKColor colour)
        {
            lock (_gate)
            {
                _colour = colour;
                _version++;
            }

            FrameReady?.Invoke();
        }

        public bool CopyLatest(IntPtr destination, int destinationStride)
        {
            SKColor colour;
            lock (_gate)
            {
                if (_version == 0 || Disposed) return false;
                colour = _colour;
            }

            var row = new byte[destinationStride];
            for (var i = 0; i < row.Length; i += 4)
                (row[i], row[i + 1], row[i + 2], row[i + 3]) = (colour.Blue, colour.Green, colour.Red, 255);
            for (var y = 0; y < 1080; y++)
                Marshal.Copy(row, 0, destination + y * destinationStride, row.Length);
            return true;
        }

        public void Dispose() => Disposed = true;
    }

    private static SlideRenderSpec Solid(SKColor colour) => new(new SolidBackground(colour), Array.Empty<RenderElement>());

    private static void WaitFor(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for {what}");
            Thread.Sleep(10);
        }
    }

    private static void WaitForRed(FakeSink sink, int red, string what) =>
        WaitFor(() => sink.Frames.Count > 0 && sink.Frames[^1].Red == red, what);

    [TestMethod]
    public Task Show_SendsACrossFade_FromItsOwnThread() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new MainNdiOutput(sink, () => 0);
        var uiThread = Environment.CurrentManagedThreadId;
        WaitFor(() => sink.Frames.Count > 0, "the first, black frame");
        Assert.AreEqual(0, sink.Frames[0].Red);
        Assert.AreEqual(255, sink.Frames[0].Alpha);

        // The UI thread is blocked from here on: frames must keep coming anyway.
        output.Show(Solid(SKColors.Red), TimeSpan.FromMilliseconds(400));
        WaitForRed(sink, 255, "the finished slide");

        var frames = sink.Frames;
        Assert.IsTrue(frames.Any(f => f.Red is > 0 and < 255), "no in-between frame");
        Assert.IsTrue(frames.All(f => f.Alpha == 255 && f.ThreadId != uiThread));
    });

    [TestMethod]
    public Task UnchangedPicture_IsRepeatedSlowly() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new MainNdiOutput(sink, () => 0);
        output.Show(Solid(SKColors.Red), TimeSpan.Zero);
        WaitForRed(sink, 255, "the slide");

        var before = sink.Frames.Count;
        Thread.Sleep(1200);

        // Two or three repeats at one every 500 ms; at full rate it would be dozens.
        Assert.IsTrue(sink.Frames.Count - before is >= 1 and <= 4, $"{sink.Frames.Count - before} frames");
    });

    [TestMethod]
    public Task MotionBackground_SendsEachNewFrame_AtItsOpacity() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        var opacity = 1.0;
        using var output = new MainNdiOutput(sink, () => Volatile.Read(ref opacity));
        var motion = new FakeFrames();
        output.SetMotion(motion);

        motion.Play(new SKColor(200, 0, 0));
        WaitForRed(sink, 200, "the first motion frame");
        motion.Play(new SKColor(100, 0, 0));
        WaitForRed(sink, 100, "the next motion frame");

        Volatile.Write(ref opacity, 0.5);
        WaitForRed(sink, 50, "the faded frame");

        output.SetMotion(null);
        WaitForRed(sink, 0, "black once it is gone");
        Assert.IsTrue(motion.Disposed);
    });

    [TestMethod]
    public Task VideoSlide_StaysBlack_UntilAFrameNewerThanTheSlide() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new MainNdiOutput(sink, () => 0);
        output.Show(Solid(SKColors.Red), TimeSpan.Zero);
        WaitForRed(sink, 255, "the slide");

        var video = new FakeFrames();
        video.Play(new SKColor(90, 0, 0)); // left over from the video before
        output.SetVideo(video);
        WaitForRed(sink, 0, "black");
        Thread.Sleep(100);
        Assert.AreEqual(0, sink.Frames[^1].Red);

        video.Play(new SKColor(180, 0, 0));
        WaitForRed(sink, 180, "the video");

        output.SetVideo(null);
        WaitForRed(sink, 255, "the slide again");
        Assert.IsTrue(video.Disposed);
    });

    [TestMethod]
    public Task VideoAwaitingStart_IgnoresFramesOfThePreviousVideo_UntilItStarts() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new MainNdiOutput(sink, () => 0);
        output.Show(Solid(SKColors.Red), TimeSpan.Zero);
        WaitForRed(sink, 255, "the slide");

        // The shared context goes on playing video A after the slide changed to video B.
        var video = new FakeFrames();
        output.SetVideoAwaitingStart(video);
        video.Play(new SKColor(90, 0, 0));
        video.Play(new SKColor(91, 0, 0));
        WaitForRed(sink, 0, "black");
        Thread.Sleep(150);
        Assert.IsFalse(sink.Frames.Any(f => f.Red is 90 or 91), "an old frame leaked through");

        output.VideoStarted(video);
        Thread.Sleep(100);
        Assert.IsFalse(sink.Frames.Any(f => f.Red is 90 or 91), "frames from before the start must stay hidden");

        video.Play(new SKColor(180, 0, 0));
        WaitForRed(sink, 180, "the new video");
    });

    [TestMethod]
    public Task VideoSlide_FadingOut_ShowsTheSlideThroughIt() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        var videoOpacity = 1.0;
        using var output = new MainNdiOutput(sink, () => 0, () => Volatile.Read(ref videoOpacity));
        output.Show(Solid(new SKColor(200, 0, 0)), TimeSpan.Zero);
        WaitForRed(sink, 200, "the slide");

        var video = new FakeFrames();
        output.SetVideo(video);
        video.Play(new SKColor(100, 0, 0));
        WaitForRed(sink, 100, "the video, opaque");

        // Half faded: half of 100 plus half of 200.
        Volatile.Write(ref videoOpacity, 0.5);
        WaitFor(() => sink.Frames[^1].Red is >= 148 and <= 152, "the video half faded over the slide");

        Volatile.Write(ref videoOpacity, 0);
        WaitForRed(sink, 200, "the slide alone");
    });

    [TestMethod]
    public Task NoReceivers_SendsNothing_UntilOneConnects() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink { Receivers = false };
        using var output = new MainNdiOutput(sink, () => 0);
        output.Show(Solid(SKColors.Red), TimeSpan.Zero);
        Thread.Sleep(300);
        Assert.AreEqual(0, sink.Frames.Count);

        sink.Receivers = true;

        WaitFor(() => sink.Frames.Count > 0, "a frame after connecting");
        Assert.AreEqual(255, sink.Frames[0].Red);
    });

    [TestMethod]
    public Task Dispose_StopsSending_AndLetsGoOfEverything() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        var output = new MainNdiOutput(sink, () => 1);
        var motion = new FakeFrames();
        var video = new FakeFrames();
        output.SetMotion(motion);
        output.SetVideo(video);
        WaitFor(() => sink.Frames.Count > 0, "a frame");

        output.Dispose();
        output.Dispose();
        var count = sink.Frames.Count;
        Thread.Sleep(700);

        Assert.IsTrue(sink.Disposed && motion.Disposed && video.Disposed);
        Assert.AreEqual(count, sink.Frames.Count);
    });
}

using System.Runtime.InteropServices;
using AvaloniaNDI;
using HandsLiftedApp.Core.Render.Ndi;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.UiTests;

/// <summary>The lyrics NDI output's render thread, against a sender that records what it is given.</summary>
[TestClass]
public class LowerThirdNdiOutputTests
{
    private sealed class FakeSink : INdiFrameSink
    {
        private readonly object _gate = new();
        private readonly List<(int MaxAlpha, int ThreadId)> _frames = new();

        public volatile bool Receivers = true;
        public volatile bool Disposed;

        public bool HasReceivers => Receivers;

        public List<(int MaxAlpha, int ThreadId)> Frames
        {
            get { lock (_gate) return _frames.ToList(); }
        }

        public void SendVideo(IntPtr pixels, int width, int height, int stride)
        {
            var bytes = new byte[stride * height];
            Marshal.Copy(pixels, bytes, 0, bytes.Length);
            var max = 0;
            for (var i = 3; i < bytes.Length; i += 4)
                max = Math.Max(max, bytes[i]);
            lock (_gate) _frames.Add((max, Environment.CurrentManagedThreadId));
            Thread.Sleep(16); // as the real sender, which keeps to the frame rate
        }

        public void Dispose() => Disposed = true;
    }

    private static SongSlide Song(string text) => new(null, null, "id") { Text = text };

    private static void WaitFor(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Timed out waiting for {what}");
            Thread.Sleep(10);
        }
    }

    [TestMethod]
    public Task Show_SongSlide_SendsAFadeEndingOpaque_FromItsOwnThread() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new LowerThirdNdiOutput(sink);
        var uiThread = Environment.CurrentManagedThreadId;
        WaitFor(() => sink.Frames.Count > 0, "the first, empty frame");
        Assert.AreEqual(0, sink.Frames[0].MaxAlpha);

        // The UI thread is blocked from here on: frames must keep coming anyway.
        output.Show(Song("Amazing grace"), TimeSpan.FromMilliseconds(300));
        WaitFor(() => sink.Frames[^1].MaxAlpha == 255, "the finished frame");

        var frames = sink.Frames;
        Assert.IsTrue(frames.Any(f => f.MaxAlpha is > 0 and < 255), "no in-between frame");
        Assert.IsTrue(frames.All(f => f.ThreadId != uiThread));
    });

    [TestMethod]
    public Task UnchangedPicture_IsRepeatedSlowly() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new LowerThirdNdiOutput(sink);
        output.Show(Song("Amazing grace"), TimeSpan.Zero);
        WaitFor(() => sink.Frames.Count > 0 && sink.Frames[^1].MaxAlpha == 255, "the slide");

        var before = sink.Frames.Count;
        Thread.Sleep(1200);

        // Two or three repeats at one every 500 ms; at full rate it would be dozens.
        Assert.IsTrue(sink.Frames.Count - before is >= 1 and <= 4, $"{sink.Frames.Count - before} frames");
    });

    [TestMethod]
    public Task EditingTheLiveSlide_SendsANewFrameAtOnce() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        using var output = new LowerThirdNdiOutput(sink);
        var slide = Song("");
        output.Show(slide, TimeSpan.Zero);
        WaitFor(() => sink.Frames.Count > 0, "a frame");
        Thread.Sleep(50);
        var before = sink.Frames.Count;

        slide.Text = "Edited";

        var deadline = DateTime.UtcNow.AddMilliseconds(300);
        while (sink.Frames.Count == before && DateTime.UtcNow < deadline)
            Thread.Sleep(5);
        Assert.IsTrue(sink.Frames.Count > before, "the edit waited for the slow repeat");
    });

    [TestMethod]
    public Task NoReceivers_SendsNothing_UntilOneConnects() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink { Receivers = false };
        using var output = new LowerThirdNdiOutput(sink);
        output.Show(Song("Amazing grace"), TimeSpan.Zero);
        Thread.Sleep(300);
        Assert.AreEqual(0, sink.Frames.Count);

        sink.Receivers = true;

        WaitFor(() => sink.Frames.Count > 0, "a frame after connecting");
        Assert.AreEqual(255, sink.Frames[0].MaxAlpha);
    });

    [TestMethod]
    public Task Dispose_StopsSendingAndDisposesTheSender() => HeadlessSession.Run(() =>
    {
        var sink = new FakeSink();
        var output = new LowerThirdNdiOutput(sink);
        WaitFor(() => sink.Frames.Count > 0, "a frame");

        output.Dispose();
        output.Dispose();
        var count = sink.Frames.Count;
        Thread.Sleep(700);

        Assert.IsTrue(sink.Disposed);
        Assert.AreEqual(count, sink.Frames.Count);
    });
}

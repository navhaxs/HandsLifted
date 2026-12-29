using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using AvaloniaNDI;
using HandsLiftedApp.Rendering;
using Serilog;
using SkiaSharp;

namespace HandsLiftedApp.Core.Render.Ndi;

/// <summary>
/// The main NDI output. The UI thread says which slide is live and which videos are playing; a thread of its own
/// composes the frames and sends them. Nothing depends on a window being shown, and nothing waits on the UI thread.
/// </summary>
public sealed class MainNdiOutput : IDisposable
{
    private const int Width = 1920;
    private const int Height = 1080;
    private const int Stride = Width * 4;

    // An unchanging picture is repeated this often, for receivers that joined or dropped a frame.
    private static readonly TimeSpan StaticInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan IdlePoll = TimeSpan.FromMilliseconds(100);
    // Between frames of a playing video, so that a fade of its opacity is not missed.
    private static readonly TimeSpan PlayingPoll = TimeSpan.FromMilliseconds(16);

    /// <summary>A video being shown. Only frames numbered above <see cref="After"/> belong to it.</summary>
    private sealed record Layer(IVideoFrames Frames, long After);

    /// <summary>Everything that decides what a frame looks like, apart from the progress of a slide fade.</summary>
    private readonly record struct Picture(
        int Slide, Layer? Motion, long MotionVersion, float MotionOpacity, Layer? Video, long VideoVersion,
        float VideoOpacity);

    private readonly INdiFrameSink _sink;
    private readonly Func<double> _motionOpacity;
    private readonly Func<double> _videoOpacity;
    private readonly SlideTransition _slides = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AutoResetEvent _changed = new(false);
    private readonly Thread _thread;
    private readonly object _gate = new();
    private Layer? _motion;
    private Layer? _video;
    private volatile bool _stopping;
    private bool _disposed;

    /// <param name="motionOpacity">The motion background's opacity at this moment. Asked on the output's thread.</param>
    /// <param name="videoOpacity">The video slide layer's opacity at this moment (default: fully opaque).</param>
    public MainNdiOutput(INdiFrameSink sink, Func<double> motionOpacity, Func<double>? videoOpacity = null)
    {
        _sink = sink;
        _motionOpacity = motionOpacity;
        _videoOpacity = videoOpacity ?? (() => 1d);
        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "MainNdi" };
        _thread.Start();
    }

    /// <summary>Cross-fades the slide layer to <paramref name="slide"/>.</summary>
    public void Show(SlideRenderSpec? slide, TimeSpan fade)
    {
        if (_disposed) return;
        _slides.Show(slide, fade, _clock.Elapsed);
        _changed.Set();
    }

    /// <summary>The motion background now playing, or null. The output takes over the handle and disposes it.</summary>
    public void SetMotion(IVideoFrames? frames) => Replace(ref _motion, frames, after: 0);

    /// <summary>
    /// The video of the video slide now live, or null if the live slide is not one. Call it before the file is loaded:
    /// frames the source already has belong to what played before. The output takes over the handle and disposes it.
    /// </summary>
    public void SetVideo(IVideoFrames? frames) => Replace(ref _video, frames, frames?.Version ?? 0);

    /// <summary>
    /// Like <see cref="SetVideo(IVideoFrames?)"/>, but shows no frame at all until <see cref="VideoStarted"/>. For a
    /// context that is still playing the previous video (or idling) when the slide changes: its frames up to the
    /// moment the new file really starts are not the new slide's, whatever their number.
    /// </summary>
    public void SetVideoAwaitingStart(IVideoFrames? frames) =>
        Replace(ref _video, frames, frames == null ? 0 : long.MaxValue);

    /// <summary>
    /// The file of the video slide has started playing: from now on, frames newer than this moment are shown. Ignored
    /// if <paramref name="frames"/> is no longer the live video. Any thread.
    /// </summary>
    public void VideoStarted(IVideoFrames frames)
    {
        if (_disposed) return;
        lock (_gate)
        {
            if (_video == null || !ReferenceEquals(_video.Frames, frames)) return;
            _video = _video with { After = frames.Version };
        }

        _changed.Set();
    }

    private void Replace(ref Layer? layer, IVideoFrames? frames, long after)
    {
        if (_disposed)
        {
            frames?.Dispose();
            return;
        }

        Layer? old;
        if (frames != null) frames.FrameReady += OnFrameReady;
        lock (_gate)
        {
            old = layer;
            layer = frames == null ? null : new Layer(frames, after);
        }

        // Outside the lock: letting go of a source can wait for its thread.
        Release(old);
        _changed.Set();
    }

    private void Release(Layer? layer)
    {
        if (layer == null) return;
        layer.Frames.FrameReady -= OnFrameReady;
        layer.Frames.Dispose();
    }

    private void OnFrameReady() => _changed.Set();

    private void RenderLoop()
    {
        var pixels = Marshal.AllocHGlobal(Stride * Height);
        var motionPixels = new FrameCopy();
        var videoPixels = new FrameCopy();
        var colorType = OperatingSystem.IsMacOS() ? SKColorType.Rgba8888 : SKColorType.Bgra8888;
        Picture? sent = null; // null: the next frame goes out whatever it holds
        var sentAnimating = false;
        var sentAt = TimeSpan.Zero;

        try
        {
            while (!_stopping)
            {
                try
                {
                    if (!_sink.HasReceivers)
                    {
                        sent = null;
                        _changed.WaitOne(IdlePoll);
                        continue;
                    }

                    Layer? motion, video;
                    lock (_gate) (motion, video) = (_motion, _video);

                    var slide = _slides.Sample(_clock.Elapsed);
                    var opacity = motion == null ? 0f : (float)_motionOpacity();
                    var motionVersion = motion?.Frames.Version ?? 0;
                    var videoVersion = video?.Frames.Version ?? 0;
                    var videoOpacity = video == null ? 1f : (float)Math.Clamp(_videoOpacity(), 0d, 1d);
                    var picture = new Picture(slide.Version, motion, motionVersion, opacity, video, videoVersion,
                        videoOpacity);

                    // "Was animating" sends the finished frame once after a fade.
                    var sinceSent = _clock.Elapsed - sentAt;
                    if (sent == picture && !sentAnimating && !slide.IsAnimating && sinceSent < StaticInterval)
                    {
                        var poll = motion == null && video == null ? IdlePoll : PlayingPoll;
                        var wait = StaticInterval - sinceSent;
                        _changed.WaitOne(wait < poll ? wait : poll);
                        continue;
                    }

                    var hasMotion = motion != null && motionPixels.Update(motion, motionVersion);
                    var hasVideo = video != null && videoPixels.Update(video, videoVersion);

                    Compose(pixels, colorType, slide, hasMotion ? motionPixels : null, opacity,
                        video != null, hasVideo ? videoPixels : null, videoOpacity);
                    _sink.SendVideo(pixels, Width, Height, Stride); // blocks to keep to the frame rate
                    sent = picture;
                    sentAnimating = slide.IsAnimating;
                    sentAt = _clock.Elapsed;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "[NDI] Main output frame failed");
                    _changed.WaitOne(TimeSpan.FromSeconds(5));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(pixels);
            motionPixels.Dispose();
            videoPixels.Dispose();
        }
    }

    private static void Compose(IntPtr pixels, SKColorType colorType, SlideFrame slide, FrameCopy? motion,
        float motionOpacity, bool isVideoSlide, FrameCopy? video, float videoOpacity)
    {
        var info = new SKImageInfo(Width, Height, colorType, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info, pixels, Stride)
                            ?? throw new InvalidOperationException($"SKSurface.Create failed for {Width}x{Height}.");
        using var motionImage = motion?.ToImage();
        using var videoImage = video?.ToImage();
        MainFrameRenderer.Draw(surface.Canvas, slide, motionImage, motionOpacity, isVideoSlide, videoImage, Width, Height, videoOpacity);
        surface.Canvas.Flush();
    }

    /// <summary>This thread's own copy of a video's latest frame, so mpv can carry on while it is drawn.</summary>
    private sealed class FrameCopy : IDisposable
    {
        private readonly IntPtr _pixels = Marshal.AllocHGlobal(Stride * Height);
        private Layer? _layer;
        private long _version;

        /// <summary>False if <paramref name="layer"/> has no frame of its own yet.</summary>
        public bool Update(Layer layer, long version)
        {
            if (version <= layer.After) return false;
            if (ReferenceEquals(layer, _layer) && version == _version) return true;
            if (!layer.Frames.CopyLatest(_pixels, Stride)) return false;

            _layer = layer;
            _version = version;
            return true;
        }

        public SKImage ToImage() =>
            SKImage.FromPixels(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque), _pixels, Stride);

        public void Dispose() => Marshal.FreeHGlobal(_pixels);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _stopping = true;
        _changed.Set();
        if (!_thread.Join(TimeSpan.FromSeconds(2)))
            Log.Warning("[NDI] Main output thread did not exit within 2 s");

        Layer? motion, video;
        lock (_gate)
        {
            (motion, video) = (_motion, _video);
            _motion = _video = null;
        }

        Release(motion);
        Release(video);
        _sink.Dispose();
    }
}

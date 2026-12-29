using System;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Render.Ndi;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Data.Slides;
using LibMpv.Client;
using Serilog;

namespace HandsLiftedApp.Core.Render.VideoLayer
{
    /// <summary>
    /// The one thing that plays video slides on the shared <c>Globals.Instance.MpvContextInstance</c>. Driven by the
    /// active slide (<see cref="Show"/>), never by views: the main window, projector, stage display and NDI output only
    /// copy frames, so opening or closing any of them cannot start or stop playback. UI thread only.
    /// Only LivePane (MainWindow, always open) owns one.
    /// </summary>
    public sealed class VideoSlidePlayer : IDisposable
    {
        private readonly Func<MpvContext?> _contextProvider;
        private VideoSlideInstance? _slide;
        private MpvFrameSource? _frames;

        public VideoSlidePlayer() : this(() => Globals.Instance.MpvContextInstance)
        {
        }

        // Test seam: a null context plays nothing but still enters and leaves slides.
        internal VideoSlidePlayer(Func<MpvContext?> contextProvider) => _contextProvider = contextProvider;

        internal VideoSlideInstance? Current => _slide;

        /// <summary>
        /// Makes <paramref name="slide"/> the playing one (null or a non-video slide: nothing). The same slide again is a
        /// no-op, so re-publishing the active slide never restarts it.
        /// </summary>
        public void Show(Slide? slide)
        {
            var video = slide as VideoSlideInstance;
            if (ReferenceEquals(video, _slide)) return;

            var previous = _slide;
            _slide = video;
            previous?.OnLeaveSlide();
            _pending?.Dispose();
            _pending = null;
            _startGate?.Dispose();
            _startGate = null;

            var duration = FadeDuration();

            // The video still on screen: the previous slide, or one that is already fading out.
            var leaving = previous ?? _leaving;
            if (leaving != null)
            {
                // Navigating away from a playing video: it keeps playing while the layer fades out (in every view and
                // on NDI), then it is stopped and the layer shows whatever is next (FinishLeave).
                _leaving = leaving;
                VideoLayerService.FadeTo(0, duration);
                _pending = _schedule(duration, () => FinishLeave(leaving));
                return;
            }

            if (video == null)
            {
                ReleaseFrames();
                VideoLayerService.Show(null, 0, duration);
                return;
            }

            // Held for as long as a video slide is active, so a view letting go can never be the last holder
            // (the last release stops playback). Before OnEnterSlide's loadfile: starting to render stops the context.
            AcquireFrames();
            VideoLayerService.Show(video, 1, duration);
            video.OnEnterSlide();
        }

        /// <summary>How long the layer fades in and out: the user's slide fade duration. Asked at each slide change.</summary>
        public Func<TimeSpan> FadeDuration { get; set; } = () => TimeSpan.FromMilliseconds(200);

        // The fade-out is over: nothing shows the previous video any more.
        private void FinishLeave(VideoSlideInstance previous)
        {
            _pending = null;
            _leaving = null;
            previous.StopPlayback();

            var next = _slide;
            if (next == null)
            {
                ReleaseFrames();
                VideoLayerService.Show(null, 0, TimeSpan.Zero);
                return;
            }

            AcquireFrames();
            var context = _contextProvider();
            if (context == null)
            {
                VideoLayerService.Show(next, 1, FadeDuration());
            }
            else
            {
                // The context still holds the last picture of the video that just stopped. The layer stays clear until
                // the new file really plays, then fades into it. The gate exists before OnEnterSlide can load the file.
                VideoLayerService.Show(next, 0, TimeSpan.Zero);
                _startGate = new VideoStartGate(next, context,
                    () => Dispatcher.UIThread.Post(() => FadeInStartedVideo(next)));
            }

            next.OnEnterSlide();
        }

        private void FadeInStartedVideo(VideoSlideInstance video)
        {
            if (!ReferenceEquals(_slide, video) || !ReferenceEquals(VideoLayerService.CurrentSlide, video)) return;
            VideoLayerService.FadeTo(1, FadeDuration());
        }

        private IDisposable? _pending;
        private VideoStartGate? _startGate;
        private VideoSlideInstance? _leaving; // fading out; still playing

        // Test seam: runs the action after a delay on the UI thread.
        internal Func<TimeSpan, Action, IDisposable> _schedule = (delay, action) =>
            DispatcherTimer.RunOnce(action, delay);

        private void AcquireFrames()
        {
            if (_frames != null) return;
            var context = _contextProvider();
            if (context == null) return;

            try
            {
                _frames = MpvFrameSource.Acquire(context);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[VideoSlidePlayer] Could not start rendering the video context");
            }
        }

        private void ReleaseFrames()
        {
            var frames = _frames;
            _frames = null;
            try
            {
                frames?.Release();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "[VideoSlidePlayer] Error stopping rendering");
            }
        }

        public void Dispose()
        {
            // Immediately: nothing fades while the app or pane goes away.
            _pending?.Dispose();
            _pending = null;
            _startGate?.Dispose();
            _startGate = null;
            var previous = _slide;
            var leaving = _leaving;
            _slide = null;
            _leaving = null;
            previous?.OnLeaveSlide();
            (previous ?? leaving)?.StopPlayback();
            ReleaseFrames();
            VideoLayerService.Show(null, 0, TimeSpan.Zero);
        }
    }
}

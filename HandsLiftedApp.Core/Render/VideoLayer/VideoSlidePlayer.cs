using System;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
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

            if (video == null)
            {
                ReleaseFrames();
                return;
            }

            // Held for as long as a video slide is active, so a view letting go can never be the last holder
            // (the last release stops playback). Before OnEnterSlide's loadfile: starting to render stops the context.
            AcquireFrames();
            video.OnEnterSlide();
        }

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

        public void Dispose() => Show(null);
    }
}

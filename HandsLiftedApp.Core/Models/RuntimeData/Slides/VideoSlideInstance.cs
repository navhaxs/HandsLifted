using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Audio;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.XTransitioningContentControl;
using LibMpv.Client;
using LibMpv.Context;
using LibMpv.Context.MVVM;
using ReactiveUI;
using System.Threading;
using Serilog;

namespace HandsLiftedApp.Core.Models.RuntimeData.Slides
{
    /*
 *
MPV has a lot of different properties, command and options.
This example provides an idea on how to use some of them.

Read MPV documentation:

- https://mpv.io/manual/master/#properties
- https://mpv.io/manual/master/#options
- https://mpv.io/manual/master/#list-of-input-commands

 */
    public class VideoSlideInstance : VideoSlide, ISlideRender, IDisposable
    {
        // Globals.Instance.MpvContextInstance is an app-lifetime singleton (see CLAUDE.md) -
        // subscribing to it without ever unsubscribing pins this instance (and everything it
        // references) alive for the rest of the process. Capture the exact context subscribed
        // to here so Dispose() can unhook from that same instance later.
        private readonly MpvContext? _subscribedContext;

        // ISlideRender's transition slot. It used to live on Slide (HandsLiftedApp.Data) but is Avalonia-only, so it
        // moved here: nothing assigns it, the legacy XTransitioningContentControl was its only reader.
        public Avalonia.Animation.IPageTransition? PageTransition { get; set; }

        public VideoSlideInstance(string videoPath = "C:\\VisionScreens\\TestImages\\WA22 Speaker Interview.mp4") :
            base(videoPath)
        {
            var Context = Globals.Instance.MpvContextInstance;

            if (Context != null)
            {
                // Register properties for observation
                foreach (var observableProperty in observableProperties)
                    Context.ObserveProperty(observableProperty.LibMpvName, observableProperty.LibMpvFormat, 0);

                // Register router LibMpv => MVVM
                Context.PropertyChanged += MpvContextPropertyChanged;

                // Log decode/open failures (e.g. stalled cloud-synced file) instead of failing silently
                Context.EndFile += OnEndFile;

                _subscribedContext = Context;
                _levelModel = new AudioLevelMeterModel(
                    new MpvAudioLevelSource(() => Globals.Instance.MpvContextInstance));
            }
        }

        // Test seam: a slide whose meter reads a fake source and which never touches the shared mpv context.
        internal VideoSlideInstance(string videoPath, IAudioLevelSource levelSource) : base(videoPath)
        {
            _levelModel = new AudioLevelMeterModel(levelSource);
        }

        // ---- Audio level meter (LivePane video controls) ----
        // Polled on the UI thread while the slide is live; see AudioLevelMeterModel for what the numbers mean.
        private static readonly TimeSpan LevelPollInterval = TimeSpan.FromMilliseconds(50);
        private readonly AudioLevelMeterModel? _levelModel;
        private DispatcherTimer? _levelTimer;
        private readonly Stopwatch _levelClock = new();
        private bool _disposed;
        private double _levelL = AudioLevelMeterModel.FloorDb;
        private double _levelR = AudioLevelMeterModel.FloorDb;
        private double _peakL = AudioLevelMeterModel.FloorDb;
        private double _peakR = AudioLevelMeterModel.FloorDb;

        /// <summary>Left channel level in dB (-60..0), gain-adjusted and smoothed.</summary>
        public double LevelL { get => _levelL; private set => this.RaiseAndSetIfChanged(ref _levelL, value); }

        public double LevelR { get => _levelR; private set => this.RaiseAndSetIfChanged(ref _levelR, value); }

        public double PeakL { get => _peakL; private set => this.RaiseAndSetIfChanged(ref _peakL, value); }

        public double PeakR { get => _peakR; private set => this.RaiseAndSetIfChanged(ref _peakR, value); }

        internal bool IsLevelPolling => _levelTimer != null;

        internal void SetLevelsForTest(double l, double r)
        {
            LevelL = l;
            LevelR = r;
        }

        private static void OnUiThread(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess()) action();
            else Dispatcher.UIThread.Post(action);
        }

        private void StartLevelPolling()
        {
            if (_levelModel == null) return;
            OnUiThread(() =>
            {
                if (_disposed || _levelTimer != null) return;
                _levelModel.Reset();
                _levelClock.Restart();
                _levelTimer = new DispatcherTimer { Interval = LevelPollInterval };
                _levelTimer.Tick += LevelTimerTick;
                _levelTimer.Start();
            });
        }

        private void StopLevelPolling()
        {
            OnUiThread(() =>
            {
                if (_levelTimer != null)
                {
                    _levelTimer.Stop();
                    _levelTimer.Tick -= LevelTimerTick;
                    _levelTimer = null;
                }

                _levelModel?.Reset();
                LevelL = LevelR = PeakL = PeakR = AudioLevelMeterModel.FloorDb;
            });
        }

        private void LevelTimerTick(object? sender, EventArgs e)
        {
            if (_disposed || _levelModel == null) return;
            var dt = _levelClock.Elapsed;
            _levelClock.Restart();
            var (l, r) = _levelModel.Update(dt);
            LevelL = l;
            LevelR = r;
            var (pl, pr) = _levelModel.Peaks;
            PeakL = pl;
            PeakR = pr;
        }

        public void Dispose()
        {
            _disposed = true;
            StopLevelPolling();

            _enterSlideCts?.Cancel();
            _enterSlideCts?.Dispose();
            _enterSlideCts = null;

            if (_subscribedContext != null)
            {
                _subscribedContext.PropertyChanged -= MpvContextPropertyChanged;
                _subscribedContext.EndFile -= OnEndFile;
            }
        }

        private void OnEndFile(object? sender, MpvEndFileEventArgs e)
        {
            if (e.Reason == mpv_end_file_reason.MPV_END_FILE_REASON_ERROR)
            {
                var errorMessage = libmpv.mpv_error_string(e.Error);
                Log.Error("[VideoSlide] Decode failure for {FilePath}: {Reason}", SourceMediaFilePath, errorMessage);

                // mpv raises EndFile on its own thread; MainWindow marshals toasts to the UI thread.
                MessageBus.Current.SendMessage(new HandsLiftedApp.Core.Models.UI.ToastMessage
                {
                    Text = $"Couldn't play \"{System.IO.Path.GetFileName(SourceMediaFilePath)}\": {errorMessage}",
                    DurationMs = 5000
                });
            }
        }

        // Route property changed events to MVVM context
        private void MpvContextPropertyChanged(object? sender, MpvPropertyEventArgs e)
        {
            if (!String.IsNullOrEmpty(e.Name))
            {
                // If there will be a lot of properties, it might be better to do a dictionary lookup
                var observableProperty = observableProperties.FirstOrDefault(it => it.LibMpvName == e.Name);
                if (observableProperty != null)
                {
                    this.RaisePropertyChanged(observableProperty.MvvmName);
                    this.RaisePropertyChanged("Pretty" + observableProperty.MvvmName);

                    if (observableProperty.MvvmName == "TimePos")
                    {
                        this.RaisePropertyChanged("PrettyRemainingTime");
                    }
                }
            }
        }

        public long? Duration
        {
            get
            {
                try
                {
                    return Globals.Instance.MpvContextInstance?.GetPropertyLong("duration");
                }
                catch (MpvException ex)
                {
                    return null;
                }
            }
            set
            {
                if (value == null) return;
                try
                {
                    Globals.Instance.MpvContextInstance?.SetPropertyLong("duration", value.Value);
                }
                catch (MpvException ex)
                {
                }
            }
        }


        public string? PrettyDuration
        {
            get
            {
                if (Duration != null)
                {
                    return TimeSpan.FromSeconds((double)Duration).ToString(@"hh\:mm\:ss");
                }

                return null;
            }
        }

        public string? PrettyRemainingTime
        {
            get
            {
                try
                {
                    if (Duration != null && TimePos != null)
                    {
                        return TimeSpan.FromSeconds((double)Duration - (double)TimePos).ToString(@"hh\:mm\:ss");
                    }
                }
                catch (Exception)
                {
                }

                return null;
            }
        }


        public long? TimePos
        {
            get
            {
                try
                {
                    return Globals.Instance.MpvContextInstance?.GetPropertyLong("time-pos");
                }
                catch (MpvException ex)
                {
                    return null;
                }
            }
            set
            {
                if (value == null) return;
                try
                {
                    Globals.Instance.MpvContextInstance?.SetPropertyLong("time-pos", value.Value);
                }
                catch (MpvException ex)
                {
                }
            }
        }

        public string? PrettyTimePos
        {
            get
            {
                try
                {
                    if (TimePos != null)
                    {
                        return TimeSpan.FromSeconds((double)TimePos).ToString(@"hh\:mm\:ss");
                    }
                }
                catch (Exception)
                {
                }

                return null;
            }
        }

        public bool? Paused
        {
            get => Globals.Instance.MpvContextInstance?.GetPropertyFlag("pause");
            set
            {
                if (value == null) return;
                Globals.Instance.MpvContextInstance?.SetPropertyFlag("pause", value.Value);
            }
        }

        public bool? Mute
        {
            get => Globals.Instance.MpvContextInstance?.GetPropertyFlag("mute");
            set
            {
                if (value == null) return;
                Globals.Instance.MpvContextInstance?.SetPropertyFlag("mute", value.Value);
            }
        }

        public double? Volume
        {
            get => Globals.Instance.MpvContextInstance?.GetPropertyDouble("volume");
            set
            {
                if (value == null) return;
                Globals.Instance.MpvContextInstance?.SetPropertyDouble("volume", value.Value);
            }
        }

        static PropertyToObserve[] observableProperties =
        [
            new() { MvvmName = nameof(Duration), LibMpvName = "duration", LibMpvFormat = mpv_format.MPV_FORMAT_INT64 },
            new() { MvvmName = nameof(TimePos), LibMpvName = "time-pos", LibMpvFormat = mpv_format.MPV_FORMAT_INT64 },
            new() { MvvmName = nameof(Paused), LibMpvName = "pause", LibMpvFormat = mpv_format.MPV_FORMAT_FLAG },
            // new() { MvvmName=nameof(PlaybackSpeed), LibMpvName="speed", LibMpvFormat = mpv_format.MPV_FORMAT_DOUBLE }
            new() { MvvmName = nameof(Mute), LibMpvName = "mute", LibMpvFormat = mpv_format.MPV_FORMAT_FLAG },
            new() { MvvmName = nameof(Volume), LibMpvName = "volume", LibMpvFormat = mpv_format.MPV_FORMAT_DOUBLE }
        ];

        private CancellationTokenSource? _enterSlideCts;

        // Called by VideoSlidePlayer only, never by views.
        public override void OnEnterSlide()
        {
            base.OnEnterSlide();
            StartLevelPolling();

            _enterSlideCts?.Cancel(); // Cancel any previous token
            _enterSlideCts = new CancellationTokenSource();
            var token = _enterSlideCts.Token;

            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(2400, token);
                    if (!token.IsCancellationRequested)
                    {
                        PlayFromStart();
                    }
                }
                catch (OperationCanceledException)
                {
                    // Task was cancelled, do nothing
                }
            }, token);
        }
        
        /// <summary>Raised (on the calling thread) just before the file is loaded into the shared video context.</summary>
        public event Action? PlaybackStarting;

        public void PlayFromStart()
        {
            Log.Information("MPV loadfile");
            PlaybackStarting?.Invoke();
            
            // Log current relevant MPV properties
            try 
            {
                var videoDisplay = Globals.Instance.MpvContextInstance.GetPropertyString("video-display");
                var wid = Globals.Instance.MpvContextInstance.GetPropertyString("wid");
                Log.Information($"MPV properties - video-display: {videoDisplay}, wid: {wid}");
            }
            catch (MpvException ex)
            {
                Log.Error(ex, "Failed to get MPV properties");
            }

            Globals.Instance.MpvContextInstance.Command("loadfile", SourceMediaFilePath, "replace");
            Globals.Instance.MpvContextInstance.SetPropertyFlag("pause", false);
        }

        public override void OnLeaveSlide()
        {
            StopLevelPolling();
            _enterSlideCts?.Cancel();
            _enterSlideCts?.Dispose();
            _enterSlideCts = null;

            // Playback is not stopped here: VideoSlidePlayer keeps the video going while the layer fades out, then
            // calls StopPlayback.
            base.OnLeaveSlide();
        }

        /// <summary>Stops the shared video context. Called by VideoSlidePlayer only.</summary>
        public void StopPlayback() => Globals.Instance.MpvContextInstance?.Command("stop");
    }
}
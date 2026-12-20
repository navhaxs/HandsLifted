using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.Views.Render
{
    /// <summary>
    /// Lower-thirds renderer (lyrics NDI output). Cross-fades between slides the way
    /// <c>SlideCanvas</c> does on the projector: two fixed layers, "Under" (the previous slide, fully
    /// opaque) and "Over" (the new slide, opacity = progress), driven by one timer. Every change is a
    /// synchronous reassignment, so a fast run of slide changes can never leave a layer half-faded or
    /// hidden (the TransitioningContentControl this replaced cancelled transitions mid-flight and left
    /// layers at the wrong opacity, which showed as flicker).
    /// </summary>
    public partial class AltSlideRenderer : UserControl
    {
        private static readonly TimeSpan DefaultFadeDuration = TimeSpan.FromMilliseconds(250);

        /// <summary>Asked for the fade length at the start of each slide change (host keeps it in step with the main slides).</summary>
        public Func<TimeSpan>? FadeDurationProvider { get; set; }

        private TimeSpan _fadeDuration = DefaultFadeDuration;

        // The two layers swap roles on every change, so the layer showing the previous slide is never
        // rebuilt: re-assigning its Content would build a fresh tree that the NDI capture can grab
        // empty or half laid out (that was a flicker on every slide change).
        private ContentControl _under;
        private ContentControl _over;
        private DispatcherTimer? _timer;
        private Stopwatch? _stopwatch;
        private object? _current;
        private bool _fadeUnderOut;
        private bool _fadeInFromNothing;

        /// <summary>
        /// Whole-output alpha (0..1) for fades to/from "no lower third". The host applies it to the
        /// alpha channel of the captured frame (<c>NDISendContainer.AlphaMultiplier</c>).
        /// </summary>
        public double OutputAlpha { get; private set; } = 1d;

        public event Action<double>? OutputAlphaChanged;

        private void SetOutputAlpha(double value)
        {
            OutputAlpha = value;
            OutputAlphaChanged?.Invoke(value);
        }

        public AltSlideRenderer()
        {
            InitializeComponent();

            _under = this.FindControl<ContentControl>("LayerA")!;
            _over = this.FindControl<ContentControl>("LayerB")!;

            DataContextChanged += (_, _) => ShowSlide(DataContext);
            ShowSlide(DataContext);
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        // Song and song-title slides have a lower third; anything else renders nothing.
        private static bool HasLowerThird(object? slide) => slide is SongSlideInstance or SongTitleSlideInstance;

        private void ShowSlide(object? next)
        {
            if (ReferenceEquals(next, _current))
                return;

            StopTimer();
            var previous = _current;
            _current = next;

            if (!IsLive)
            {
                _over.Content = next;
                ShowStatic();
                return;
            }

            // Swap roles: the layer that showed the previous TARGET (not whatever was half-faded)
            // goes underneath at full opacity, as SlideCanvas does when a transition is interrupted,
            // with its already-built content untouched. The other layer takes the new slide.
            (_under, _over) = (_over, _under);
            _under.ZIndex = 0;
            _under.Opacity = 1;
            _under.IsVisible = previous != null;
            _over.ZIndex = 1;
            _over.IsVisible = true;
            _over.Content = next;

            // Only one layer has content when fading in from nothing or out to nothing. That fade is
            // not done with a layer Opacity: it is published as OutputAlpha and applied by the NDI
            // container to the alpha channel only. A visual-tree fade of an opaque-backed layer over a
            // transparent surface is quantised in 8-bit premultiplied colour, which showed as coloured
            // outlines around the text. Fading between two lower thirds is still a normal layer
            // cross-fade (the opaque slide underneath hides the quantisation).
            _fadeUnderOut = !HasLowerThird(next);
            _fadeInFromNothing = !_fadeUnderOut && !HasLowerThird(previous);
            _over.Opacity = (_fadeUnderOut || _fadeInFromNothing) ? 1 : 0;
            SetOutputAlpha(_fadeInFromNothing ? 0d : 1d);

            _fadeDuration = FadeDurationProvider?.Invoke() ?? DefaultFadeDuration;
            _stopwatch = Stopwatch.StartNew();
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnTick);
            _timer.Start();
        }

        private void ShowStatic()
        {
            _under.Content = null;
            _under.IsVisible = false;
            _under.Opacity = 1;
            _over.IsVisible = true;
            _over.Opacity = 1;
            SetOutputAlpha(1d);
        }

        private void OnTick(object? sender, EventArgs e)
        {
            if (_stopwatch == null)
                return;

            var progress = _fadeDuration > TimeSpan.Zero
                ? Math.Clamp(_stopwatch.Elapsed / _fadeDuration, 0d, 1d)
                : 1d;
            if (_fadeUnderOut)
                SetOutputAlpha(1 - progress);
            else if (_fadeInFromNothing)
                SetOutputAlpha(progress);
            else
                _over.Opacity = progress;

            if (progress >= 1d)
            {
                StopTimer();
                ShowStatic();
            }
        }

        private void StopTimer()
        {
            _timer?.Stop();
            _timer = null;
            _stopwatch?.Stop();
            _stopwatch = null;
        }

        public static readonly DirectProperty<AltSlideRenderer, bool> IsLiveProperty =
            AvaloniaProperty.RegisterDirect<AltSlideRenderer, bool>(
                nameof(IsLive),
                o => o.IsLive,
                (o, v) => o.IsLive = v);

        private bool _items = true;

        /// <summary>False for designer previews: slides change instantly with no fade.</summary>
        public bool IsLive
        {
            get { return _items; }
            set
            {
                SetAndRaise(IsLiveProperty, ref _items, value);

                if (value == false && _under != null && _over != null)
                {
                    StopTimer();
                    ShowStatic();
                }
            }
        }
    }
}

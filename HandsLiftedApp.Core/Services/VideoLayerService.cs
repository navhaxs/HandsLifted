using System;
using System.Diagnostics;
using System.Reactive.Subjects;
using Avalonia.Animation.Easings;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;

namespace HandsLiftedApp.Core.Services;

/// <summary>An opacity the video layer is heading for, and how long it takes to get there.</summary>
public readonly record struct VideoLayerFade(double Opacity, TimeSpan Duration);

/// <summary>
/// What the video slide layer shows: the video slide to draw and how faded it is. Published by
/// <c>VideoSlidePlayer</c> (the only driver); the main window, projector and stage display views and the main NDI
/// output follow it. The slide stays published while it fades out after the user navigated away, which is why views
/// follow this and not the active slide. Fades last as long as the user's slide fade duration.
/// </summary>
public static class VideoLayerService
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly ClockFade Fade = new();
    private static readonly BehaviorSubject<VideoSlideInstance?> SlideSubject = new(null);
    private static readonly BehaviorSubject<VideoLayerFade> FadeSubject = new(new VideoLayerFade(0, TimeSpan.Zero));

    /// <summary>The video slide the layer shows, or null. Published on the UI thread.</summary>
    public static IObservable<VideoSlideInstance?> Slide => SlideSubject;

    /// <summary>The opacity the layer is heading for and the time it takes; views animate to it. UI thread.</summary>
    public static IObservable<VideoLayerFade> Opacity => FadeSubject;

    /// <summary>The opacity at this moment, part-way through a fade or not. Any thread.</summary>
    public static double OpacityNow => Fade.Sample(Clock.Elapsed);

    public static VideoSlideInstance? CurrentSlide => SlideSubject.Value;

    /// <summary>Shows <paramref name="slide"/> and fades to <paramref name="opacity"/>.</summary>
    internal static void Show(VideoSlideInstance? slide, double opacity, TimeSpan duration)
    {
        SlideSubject.OnNext(slide);
        FadeTo(opacity, duration);
    }

    internal static void FadeTo(double opacity, TimeSpan duration)
    {
        Fade.To(opacity, duration, Clock.Elapsed);
        FadeSubject.OnNext(new VideoLayerFade(opacity, duration));
    }

    /// <summary>Opacity by the clock with the easing the views animate with, readable from any thread.</summary>
    private sealed class ClockFade
    {
        private static readonly CubicEaseInOut Easing = new();
        private readonly object _gate = new();
        private double _from;
        private double _to;
        private TimeSpan _start;
        private TimeSpan _duration;

        public void To(double opacity, TimeSpan duration, TimeSpan now)
        {
            lock (_gate)
            {
                _from = SampleLocked(now);
                _to = opacity;
                _start = now;
                _duration = duration;
            }
        }

        public double Sample(TimeSpan now)
        {
            lock (_gate) return SampleLocked(now);
        }

        private double SampleLocked(TimeSpan now)
        {
            if (_duration <= TimeSpan.Zero) return _to;
            var progress = Math.Clamp((now - _start) / _duration, 0d, 1d);
            return progress >= 1d ? _to : _from + (_to - _from) * Easing.Ease(progress);
        }
    }
}

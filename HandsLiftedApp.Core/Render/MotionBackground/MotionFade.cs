using System;
using Avalonia.Animation.Easings;

namespace HandsLiftedApp.Core.Render.MotionBackground;

/// <summary>
/// The opacity of the motion background video by the clock, with the same duration and easing the views animate
/// with, so that it can be read from any thread.
/// </summary>
public sealed class MotionFade
{
    /// <summary>Keep in step with the Opacity transition in MotionBackgroundObserver.axaml.</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(500);

    private static readonly CubicEaseInOut Easing = new();

    private readonly object _gate = new();
    private double _from;
    private double _to;
    private TimeSpan _start;

    /// <summary>Heads for <paramref name="opacity"/> from wherever the fade is now.</summary>
    public void To(double opacity, TimeSpan now)
    {
        lock (_gate)
        {
            if (opacity == _to) return;
            _from = Sample(now);
            _to = opacity;
            _start = now;
        }
    }

    public double Sample(TimeSpan now)
    {
        lock (_gate)
        {
            var progress = Math.Clamp((now - _start) / Duration, 0d, 1d);
            return progress >= 1d ? _to : _from + (_to - _from) * Easing.Ease(progress);
        }
    }
}

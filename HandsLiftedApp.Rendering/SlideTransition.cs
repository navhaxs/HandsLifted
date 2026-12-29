using System;

namespace HandsLiftedApp.Rendering;

/// <summary>What to draw for the slide layer at one instant, as the arguments of <see cref="SlideRenderer.Draw"/>.</summary>
/// <param name="Version">Changes whenever what is shown changes, other than by the passing of time.</param>
public readonly record struct SlideFrame(
    SlideRenderSpec? Current,
    SlideRenderSpec? Previous,
    float Progress,
    int Version)
{
    public bool IsAnimating => Progress < 1f;
}

/// <summary>
/// Clock-based cross-fade between slides, for drawing on a thread other than the one that changes them. Behaves as
/// <c>SlideCanvas</c> does on screen: a new slide during a fade starts again from the slide that was coming in.
/// </summary>
public sealed class SlideTransition
{
    private readonly object _gate = new();
    private SlideRenderSpec? _current;
    private SlideRenderSpec? _previous;
    private TimeSpan _start;
    private TimeSpan _duration;
    private int _version;

    public void Show(SlideRenderSpec? next, TimeSpan duration, TimeSpan now)
    {
        lock (_gate)
        {
            _previous = _current;
            _current = next;
            _start = now;
            _duration = duration;
            _version++;
        }
    }

    public SlideFrame Sample(TimeSpan now)
    {
        lock (_gate)
        {
            var progress = _duration > TimeSpan.Zero
                ? (float)Math.Clamp((now - _start) / _duration, 0d, 1d)
                : 1f;

            // A finished fade must not keep the old slide: the renderer draws its background if there is no new one.
            if (progress >= 1f) _previous = null;

            return new SlideFrame(_current, _previous, progress, _version);
        }
    }
}

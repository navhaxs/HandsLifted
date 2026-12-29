using System;

namespace HandsLiftedApp.Rendering;

/// <summary>What to draw for the lower third at one instant.</summary>
/// <param name="Under">The outgoing layer, drawn fully opaque.</param>
/// <param name="Over">The incoming layer, drawn over it at <paramref name="OverOpacity"/>.</param>
/// <param name="OutputAlpha">Scales the alpha of the whole frame (fades to and from "no lower third").</param>
/// <param name="Version">Changes whenever what is shown changes, other than by the passing of time.</param>
public readonly record struct LowerThirdFrame(
    LowerThirdLayout? Under,
    LowerThirdLayout? Over,
    float OverOpacity,
    float OutputAlpha,
    bool IsAnimating,
    int Version);

/// <summary>
/// Clock-based fade between lower thirds. Thread-safe: the UI thread changes what is shown, the render thread samples.
/// </summary>
/// <remarks>
/// Between two lower thirds the new one fades in over the old, which stays opaque. To or from "no lower third" the
/// frame's alpha fades instead: fading a layer over a transparent surface would be quantised in premultiplied colour,
/// which shows as coloured outlines around the text.
/// </remarks>
public sealed class LowerThirdTransition
{
    private readonly object _gate = new();
    private LowerThirdLayout? _previous;
    private LowerThirdLayout? _target;
    private TimeSpan _start;
    private TimeSpan _duration;
    private int _version;

    /// <summary>Starts a fade to <paramref name="next"/>. An unfinished fade jumps to its end first.</summary>
    public void Show(LowerThirdLayout? next, TimeSpan duration, TimeSpan now)
    {
        lock (_gate)
        {
            _previous = _target;
            _target = next;
            _start = now;
            _duration = duration;
            _version++;
        }
    }

    /// <summary>Changes what the current slide says (it was edited) without starting a fade.</summary>
    public void Replace(LowerThirdLayout? current)
    {
        lock (_gate)
        {
            _target = current;
            _version++;
        }
    }

    public LowerThirdFrame Sample(TimeSpan now)
    {
        lock (_gate)
        {
            var progress = _duration > TimeSpan.Zero
                ? (float)Math.Clamp((now - _start) / _duration, 0d, 1d)
                : 1f;

            if (progress >= 1f || (_previous == null && _target == null))
                return new LowerThirdFrame(null, _target, 1f, 1f, false, _version);
            if (_target == null)
                return new LowerThirdFrame(_previous, null, 1f, 1f - progress, true, _version);
            if (_previous == null)
                return new LowerThirdFrame(null, _target, 1f, progress, true, _version);
            return new LowerThirdFrame(_previous, _target, progress, 1f, true, _version);
        }
    }
}

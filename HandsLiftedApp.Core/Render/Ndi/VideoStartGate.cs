using System;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using LibMpv.Client;

namespace HandsLiftedApp.Core.Render.Ndi;

/// <summary>
/// Calls back once when a video slide's file has really started playing. The shared video context keeps producing
/// frames of the previous video (or its last frame, or idle ones) from the slide change until then, and those must
/// not be shown: they flickered on NDI, and faded back in on screen, when moving between two video slides.
/// Create it before the slide enters (before <c>loadfile</c> is possible).
/// </summary>
public sealed class VideoStartGate : IDisposable
{
    private readonly VideoSlideInstance _slide;
    private readonly MpvContext _context;
    private readonly Action _started;
    private readonly object _gate = new();
    private bool _waiting;
    private bool _disposed;

    /// <param name="started">Raised on mpv's event thread.</param>
    public VideoStartGate(VideoSlideInstance slide, MpvContext context, Action started)
    {
        (_slide, _context, _started) = (slide, context, started);
        _slide.PlaybackStarting += OnStarting;
    }

    // Before loadfile, so that the restart of the new file cannot be missed.
    private void OnStarting()
    {
        lock (_gate)
        {
            if (_disposed || _waiting) return;
            _waiting = true;
            _context.PlaybackRestart += OnRestart;
        }
    }

    private void OnRestart(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            if (!_waiting) return;
            _waiting = false;
            _context.PlaybackRestart -= OnRestart;
        }

        _started();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _slide.PlaybackStarting -= OnStarting;
            if (_waiting) _context.PlaybackRestart -= OnRestart;
            _waiting = false;
        }
    }
}

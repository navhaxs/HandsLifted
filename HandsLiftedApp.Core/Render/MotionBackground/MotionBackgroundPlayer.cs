using System;
using System.Globalization;
using System.IO;
using System.Reactive.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Services;
using LibMpv.Client;
using HandsLiftedApp.Core.Utils;
using Serilog;

namespace HandsLiftedApp.Core.Render.MotionBackground;

/// <summary>
/// Plays the motion background: owns its mpv context and frame source, and fades between videos. No UI: what is to be
/// shown is published through <see cref="MotionBackgroundService"/>. There is one, driven by MotionBackgroundLayer.
/// Call on the UI thread.
/// </summary>
public sealed class MotionBackgroundPlayer : IDisposable
{
    private readonly Func<TimeSpan, Action, IDisposable> _schedule;
    private readonly Action<Action> _post;

    private MpvContext? _context;
    private MpvFrameSource? _frames;
    private string? _path;
    private bool _isFirstFrameReceived;
    private double _speed = 1.0;
    private bool _isDisposed;

    // Set while the current video is fading out; _next is what starts after it (null: nothing).
    private IDisposable? _fadeOut;
    private string? _next;

    /// <param name="schedule">Runs an action on the UI thread after a delay; disposing the result cancels it.</param>
    /// <param name="post">Gets an action from mpv's event thread onto the UI thread.</param>
    public MotionBackgroundPlayer(Func<TimeSpan, Action, IDisposable>? schedule = null, Action<Action>? post = null)
    {
        _schedule = schedule ?? ((delay, action) =>
            Observable.Timer(delay).ObserveOn(ImmediateAvaloniaScheduler.Instance).Subscribe(_ => action()));
        _post = post ?? (action => Dispatcher.UIThread.Post(action));
    }

    /// <summary>mpv playback speed, kept across videos.</summary>
    public double Speed
    {
        set
        {
            _speed = value;
            ApplySpeed();
        }
    }

    /// <summary>Shows the video at <paramref name="path"/> (null for none), fading from whatever is showing.</summary>
    public void Show(string? path)
    {
        if (_isDisposed) return;

        if (_fadeOut != null)
        {
            if (path != null && IsCurrent(path))
            {
                Log.Debug("[MotionBg] The video fading out was asked for again: fading it back in");
                CancelFadeOut();
                FadeIn();
                return;
            }

            _next = path;
            // Nothing is coming, so nothing else would release the slide-transition gate.
            if (path == null) MotionBackgroundService.SetTransitioning(false);
            return;
        }

        if (_context == null)
        {
            if (path != null) Start(path);
            return;
        }

        if (path != null)
        {
            if (IsCurrent(path)) return;

            // Tell the slide canvases to fade their text out and in with the videos.
            MotionBackgroundService.CrossFadeOutDuration = MotionFade.Duration;
            MotionBackgroundService.CrossFadeInDuration = MotionFade.Duration;
            MotionBackgroundService.SetTransitioning(true);
        }

        _next = path;
        MotionBackgroundService.FadeVideoTo(0);
        _fadeOut = _schedule(MotionFade.Duration, () =>
        {
            var next = _next;
            CancelFadeOut();
            Stop();
            if (next != null) Start(next);
        });
    }

    private bool IsCurrent(string path) => string.Equals(_path, path, StringComparison.OrdinalIgnoreCase);

    private void CancelFadeOut()
    {
        _fadeOut?.Dispose();
        _fadeOut = null;
        _next = null;
    }

    private void Start(string path)
    {
        if (!File.Exists(path))
        {
            Log.Warning("[MotionBg] Video file not found: {FilePath}", path);
            ShowNothing();
            return;
        }

        try
        {
            var context = MotionBackgroundService.CreateMotionMpvContext();
            if (context == null)
            {
                ShowNothing();
                return;
            }

            _context = context;
            _path = path;
            _isFirstFrameReceived = false;
            context.VideoReconfig += OnVideoReconfig;
            context.EndFile += OnEndFile;

            // Before loadfile: starting to render stops whatever the context is playing.
            _frames = MpvFrameSource.Acquire(context);
            ApplySpeed();
            context.Command("loadfile", path);
            MotionBackgroundService.PublishActiveContext(context);
            Log.Debug("[MotionBg] Playback started for: {FilePath}", path);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[MotionBg] Error starting playback for: {FilePath}", path);
            Stop();
            ShowNothing();
        }
    }

    private void Stop()
    {
        var context = _context;
        _path = null;
        if (context == null) return;

        _context = null;
        context.VideoReconfig -= OnVideoReconfig;
        context.EndFile -= OnEndFile;

        MotionBackgroundService.FadeVideoTo(0);
        // The views let go of the frames here, before the context goes.
        MotionBackgroundService.PublishActiveContext(null);

        try
        {
            _frames?.Release();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[MotionBg] Error stopping rendering");
        }

        _frames = null;

        // Destroying an mpv context can take hundreds of milliseconds.
        Task.Run(() =>
        {
            var dying = context;
            MotionBackgroundService.DisposeContext(ref dying);
        });
    }

    private void FadeIn()
    {
        MotionBackgroundService.FadeVideoTo(1);
        // Release the slide-transition gate so text fades in with the video.
        MotionBackgroundService.SetTransitioning(false);
    }

    private void ShowNothing()
    {
        MotionBackgroundService.FadeVideoTo(0);
        MotionBackgroundService.SetTransitioning(false);
    }

    private void ApplySpeed()
    {
        try
        {
            _context?.SetPropertyString("speed", _speed.ToString("0.###", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "[MotionBg] Failed to set playback speed {Speed}", _speed);
        }
    }

    // mpv event thread.
    private void OnVideoReconfig(object? sender, EventArgs e) => _post(() =>
    {
        if (!ReferenceEquals(sender, _context) || _isFirstFrameReceived) return;
        _isFirstFrameReceived = true;

        Log.Debug("[MotionBg] First frame decoded for: {FilePath}", _path);
        // A video that is already on its way out stays on its way out.
        if (_fadeOut == null) FadeIn();
    });

    // mpv event thread.
    private void OnEndFile(object? sender, MpvEndFileEventArgs e)
    {
        if (e.Reason != mpv_end_file_reason.MPV_END_FILE_REASON_ERROR) return;
        var error = libmpv.mpv_error_string(e.Error);

        _post(() =>
        {
            if (!ReferenceEquals(sender, _context)) return;
            Log.Error("[MotionBg] Decode failure for {FilePath}: {Reason}", _path, error);
            CancelFadeOut();
            Stop();
            ShowNothing();
        });
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        CancelFadeOut();
        Stop();
        // No slide callback should be left waiting on the gate during shutdown.
        MotionBackgroundService.SetTransitioning(false);
    }
}

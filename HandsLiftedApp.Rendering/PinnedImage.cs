using System;
using System.Threading.Tasks;
using Serilog;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>
/// One image (the logo) kept decoded in memory, outside the renderer's LRU, so showing it never re-reads
/// the file (it may live on a slow network share).
///
/// It stays fresh without ever making a slide wait on the disk:
/// <list type="bullet">
/// <item>The bitmap being drawn (<see cref="TryGetLive"/>) never changes while a slide is on screen.</item>
/// <item>A changed file is noticed by a background stat and decoded into a separate <em>pending</em> slot.</item>
/// <item>Pending becomes live only at the start of the next slide load (<see cref="RefreshAndPromoteAsync"/>).</item>
/// <item>That load waits at most <c>maxWait</c> for the check. A healthy disk answers in time, so the new
/// file shows on the first load after an edit; a stalled share is skipped and the result is picked up by
/// the load after.</item>
/// <item>A failed decode (e.g. the file is half-written) keeps the old bitmap and is retried next check.</item>
/// </list>
/// Replaced bitmaps are left to the GC: a draw may still be holding one.
/// </summary>
public static class PinnedImage
{
    private const int MaxWidth = 1920;
    private const int MaxHeight = 1080;

    private static readonly object Gate = new();

    private static SKBitmap? _live;
    private static string? _livePath;
    private static DateTime? _liveStamp;

    private static SKBitmap? _pending;
    private static string? _pendingPath;
    private static DateTime? _pendingStamp;

    private static Task? _check;
    private static long _lastCheckEnded;

    /// <summary>The bitmap to draw for <paramref name="path"/>, or null when that path is not pinned.</summary>
    internal static SKBitmap? TryGetLive(string path)
    {
        lock (Gate)
        {
            return _live != null && _livePath == path ? _live : null;
        }
    }

    /// <summary>
    /// Decodes <paramref name="path"/> now (call from a background thread) and makes it the live image.
    /// No-op when it is already pinned. Drops anything pending.
    /// </summary>
    public static void Pin(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        lock (Gate)
        {
            if (_livePath == path && _live != null) return;
        }

        var stamp = RenderServices.Assets.GetStamp(path);
        var decoded = SlideRenderer.DecodeScaled(path, MaxWidth, MaxHeight, fit: true);
        if (decoded == null) return;

        lock (Gate)
        {
            _live = decoded;
            _livePath = path;
            _liveStamp = stamp;
            _pending = null;
            _pendingPath = null;
            _pendingStamp = null;
        }
    }

    /// <summary>
    /// Call at the start of a slide load. Promotes a finished update, then checks the file in the background
    /// (at most once per <paramref name="minInterval"/>) and waits up to <paramref name="maxWait"/> for it; if it
    /// finished in time and found a change, that change is promoted too. Never throws, never waits longer than
    /// <paramref name="maxWait"/>.
    /// </summary>
    public static async Task RefreshAndPromoteAsync(string path, TimeSpan maxWait, TimeSpan minInterval)
    {
        Promote(path);

        Task? check;
        lock (Gate)
        {
            if (_livePath != path) return; // not pinned (yet): Pin() owns the first load

            if (_check is { IsCompleted: false })
            {
                check = _check;
            }
            else if (minInterval > TimeSpan.Zero && _lastCheckEnded != 0 &&
                     System.Diagnostics.Stopwatch.GetElapsedTime(_lastCheckEnded) < minInterval)
            {
                return;
            }
            else
            {
                check = _check = Task.Run(() => CheckOnce(path));
            }
        }

        try
        {
            if (await Task.WhenAny(check, Task.Delay(maxWait)).ConfigureAwait(false) == check)
            {
                Promote(path);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Pinned image check failed for {Path}", path);
        }
    }

    private static void Promote(string path)
    {
        lock (Gate)
        {
            if (_pending == null) return;

            if (_pendingPath == path && _livePath == path)
            {
                _live = _pending;
                _liveStamp = _pendingStamp;
            }

            _pending = null;
            _pendingPath = null;
            _pendingStamp = null;
        }
    }

    private static void CheckOnce(string path)
    {
        try
        {
            var stamp = RenderServices.Assets.GetStamp(path);
            if (stamp == null) return; // missing right now: keep what we have

            lock (Gate)
            {
                var known = _pending != null && _pendingPath == path ? _pendingStamp : _liveStamp;
                if (_livePath != path || known == stamp) return;
            }

            var decoded = SlideRenderer.DecodeScaled(path, MaxWidth, MaxHeight, fit: true);
            if (decoded == null) return; // unreadable / half written: keep the old one, try again next check

            lock (Gate)
            {
                if (_livePath != path) return; // the logo path changed while we were decoding
                _pending = decoded;
                _pendingPath = path;
                _pendingStamp = stamp;
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Pinned image check failed for {Path}", path);
        }
        finally
        {
            lock (Gate)
            {
                _lastCheckEnded = System.Diagnostics.Stopwatch.GetTimestamp();
            }
        }
    }

    /// <summary>Test hook: forget everything.</summary>
    internal static void Reset()
    {
        lock (Gate)
        {
            _live = _pending = null;
            _livePath = _pendingPath = null;
            _liveStamp = _pendingStamp = null;
            _check = null;
            _lastCheckEnded = 0;
        }
    }
}

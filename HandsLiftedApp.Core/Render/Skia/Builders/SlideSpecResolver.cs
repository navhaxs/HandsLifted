// HandsLiftedApp.Core/Render/Skia/Builders/SlideSpecResolver.cs
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

/// <summary>
/// Single shared copy of the "Slide -> SlideRenderSpec" switch. Previously duplicated
/// independently in LivePane.axaml.cs, ProjectorWindow.axaml.cs and DefaultLayout.axaml.cs —
/// kept here so callers that only need a spec (not a view) don't need their own copy, and so
/// future slide types only need to be added in one place.
/// </summary>
public static class SlideSpecResolver
{
    public static SlideRenderSpec? Resolve(Slide? slide, string? logoPath) => slide switch
    {
        SongSlideInstance s      => SongSlideSpecBuilder.Build(s),
        SongTitleSlideInstance t => SongTitleSlideSpecBuilder.Build(t),
        ScriptureSlideInstance sc => ScriptureParagraphSpecBuilder.Build(sc),
        ImageSlideInstance img   => IsValidMediaPath(img.SourceMediaFilePath)
            ? new SlideRenderSpec(FittedImage(img.SourceMediaFilePath), Array.Empty<RenderElement>())
            : null,
        // logoPath comes from ResolveLogoPath, which has already validated it (once, cached): no File.Exists here.
        LogoSlide                => !string.IsNullOrWhiteSpace(logoPath)
            ? new SlideRenderSpec(FittedImage(logoPath), Array.Empty<RenderElement>())
            : null,
        HandsLiftedApp.Data.Data.Models.Slides.CustomSlide cs => CustomSlideSpecBuilder.Build(cs),
        _                        => null,
    };

    // Image and logo slides keep the picture's aspect ratio (scaled to fit, never stretched), on opaque black.
    private static ImageBackground FittedImage(string path) =>
        new(path, SkiaSharp.SKColors.Black, 1f, Fit: true);

    /// <summary>
    /// Resolves the logo path to display: the playlist's own logo slide if set and valid,
    /// falling back to the app-wide default logo (mirrors the fallback Globals.LogoBitmap
    /// already applies for the Designer preview: Playlist.LogoBitmap ?? AppPreferences.LogoBitmap).
    /// </summary>
    /// <remarks>
    /// The result is cached against the two configured paths, so a slide change never touches the disk
    /// (the logo often lives on a network share, and a stalled share used to freeze the UI thread here).
    /// The file is only checked, and decoded into memory (<see cref="PinnedImage"/>), when either
    /// configured path changes. A missing logo is re-checked after <see cref="MissingLogoRetry"/> so a
    /// share that comes back online is picked up. Edits to the file itself are picked up by
    /// <see cref="ResolveLogoPathAsync"/> (background check, applied at the next slide load).
    /// </remarks>
    public static string? ResolveLogoPath(PlaylistInstance? playlist)
    {
        var (playlistLogo, appLogo) = ConfiguredLogoPaths(playlist);
        return TryGetCachedLogo(playlistLogo, appLogo, out var cached)
            ? cached
            : ComputeLogo(playlistLogo, appLogo);
    }

    /// <summary>
    /// Same as <see cref="ResolveLogoPath"/>, but never blocks the caller on the disk: a cold cache is filled
    /// on a background thread, and a logo already in memory is re-checked for edits (<see cref="PinnedImage"/>),
    /// waiting at most <see cref="LogoCheckMaxWait"/> so a stalled share cannot hold up a slide change.
    /// </summary>
    public static async Task<string?> ResolveLogoPathAsync(PlaylistInstance? playlist)
    {
        var (playlistLogo, appLogo) = ConfiguredLogoPaths(playlist);
        if (!TryGetCachedLogo(playlistLogo, appLogo, out var cached))
        {
            return await Task.Run(() => ComputeLogo(playlistLogo, appLogo));
        }

        if (cached != null)
        {
            await PinnedImage.RefreshAndPromoteAsync(cached, LogoCheckMaxWait, LogoCheckMinInterval);
        }

        return cached;
    }

    /// <summary>
    /// The logo path for a slide load. Only a logo slide waits for it (bounded, see above); for every other
    /// slide it is just a cached lookup, with the freshness check running in the background so the next
    /// logo slide is up to date.
    /// </summary>
    public static Task<string?> ResolveLogoForSlideAsync(Slide? slide, PlaylistInstance? playlist)
    {
        if (slide is LogoSlide) return ResolveLogoPathAsync(playlist);

        _ = ResolveLogoPathAsync(playlist); // fire and forget: never throws, never touches the UI thread
        var (playlistLogo, appLogo) = ConfiguredLogoPaths(playlist);
        return Task.FromResult(TryGetCachedLogo(playlistLogo, appLogo, out var cached) ? cached : null);
    }

    private static readonly TimeSpan LogoCheckMaxWait = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan LogoCheckMinInterval = TimeSpan.FromSeconds(1);

    private static (string? Playlist, string? App) ConfiguredLogoPaths(PlaylistInstance? playlist) =>
        (playlist?.LogoGraphicFile, HandsLiftedApp.Core.Globals.Instance.AppPreferences?.LogoGraphicFile);

    private static readonly TimeSpan MissingLogoRetry = TimeSpan.FromSeconds(15);
    private static readonly object LogoLock = new();
    private static (string? Playlist, string? App, string? Resolved, long Stamp)? _logoCache;

    private static bool TryGetCachedLogo(string? playlistLogo, string? appLogo, out string? resolved)
    {
        lock (LogoLock)
        {
            if (_logoCache is { } c && c.Playlist == playlistLogo && c.App == appLogo
                && (c.Resolved != null || Stopwatch.GetElapsedTime(c.Stamp) < MissingLogoRetry))
            {
                resolved = c.Resolved;
                return true;
            }
        }

        resolved = null;
        return false;
    }

    private static string? ComputeLogo(string? playlistLogo, string? appLogo)
    {
        string? resolved = null;
        var p = NormalizeMediaPath(playlistLogo);
        if (IsValidMediaPath(p))
        {
            resolved = p;
        }
        else
        {
            var a = NormalizeMediaPath(appLogo);
            if (IsValidMediaPath(a)) resolved = a;
        }

        // Keep the decoded logo in memory so showing it never re-reads the file.
        if (resolved != null) PinnedImage.Pin(resolved);

        lock (LogoLock)
        {
            _logoCache = (playlistLogo, appLogo, resolved, Stopwatch.GetTimestamp());
        }

        return resolved;
    }

    /// <summary>
    /// Repairs paths where the serializer has mangled an avares:// URI into a Windows-style
    /// absolute path (e.g. "C:\...\avares:\Assembly\Assets\...").
    /// Returns the corrected avares:// URI, or the original path unchanged for normal files.
    /// </summary>
    public static string? NormalizeMediaPath(string? path) => HandsLiftedApp.Rendering.MediaPaths.Normalize(path);

    // Returns true when a media path is expected to resolve to real content.
    // avares:// URIs are always treated as valid (checked at render time).
    // File system paths are only valid when the file actually exists, so that
    // a missing file produces a null spec (smooth fade to black) rather than
    // an ImageBackground spec whose bitmap silently fails to load mid-transition.
    public static bool IsValidMediaPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith("avares://", StringComparison.OrdinalIgnoreCase)) return true;
        return System.IO.File.Exists(path);
    }
}

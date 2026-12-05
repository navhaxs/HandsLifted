namespace HandsLiftedApp.Portal;

public enum MediaStatus
{
    /// <summary>The file is available (and, when a checksum was requested and the ref carries one, it matched).</summary>
    Ok,
    /// <summary>No file at the resolved location, or this store cannot resolve this kind of ref.</summary>
    Missing,
    /// <summary>The file exists but its MD5 differs from <see cref="MediaRef.Md5"/>.</summary>
    ChecksumMismatch,
}

/// <summary>
/// Where media bytes come from. The renderer and mpv want real file paths, so <see cref="TryGetLocalPath"/> is the main entry on
/// the desktop; <see cref="OpenAsync"/> / <see cref="EnsureLocalAsync"/> exist for stores that must fetch (a future server or
/// Drive-API store). UI-free: implementations live with the host (desktop: Core).
/// </summary>
public interface IMediaStore
{
    /// <summary>True when the media can be used right now without fetching anything.</summary>
    bool IsAvailableLocally(MediaRef media);

    /// <summary>A file-system path for the media, or null when it is not on disk (missing, or not a file such as an embedded asset).</summary>
    string? TryGetLocalPath(MediaRef media);

    /// <summary>Opens the media for reading; null when it is not available. The caller disposes the stream.</summary>
    Task<Stream?> OpenAsync(MediaRef media, CancellationToken cancellationToken = default);

    /// <summary>Makes the media available locally (a no-op for stores whose files are already on disk). Throws <see cref="FileNotFoundException"/> when it cannot.</summary>
    Task EnsureLocalAsync(MediaRef media, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Reports whether the media is present and, when <paramref name="verifyChecksum"/> is set and the ref has an MD5, whether it is unchanged (reads the whole file: can be slow for video).</summary>
    Task<MediaStatus> CheckAsync(MediaRef media, bool verifyChecksum = false, CancellationToken cancellationToken = default);
}

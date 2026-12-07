using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.Media
{
    /// <summary>Where a portal file's bytes come from on this computer right now.</summary>
    public enum MediaSource
    {
        /// <summary>A local file this computer was told to use instead (see <see cref="ServerMediaStore.SetOverride"/>).</summary>
        LocalOverride,
        /// <summary>Downloaded from the portal into the cache.</summary>
        Cached,
        /// <summary>Not here yet: nothing downloaded and no local file chosen.</summary>
        NotDownloaded,
        /// <summary>A local file was chosen but it is gone (disk unplugged, file moved): the cache or a download is used instead.</summary>
        OverrideMissing,
    }

    /// <summary>One portal media file this computer knows about, and where it is coming from.</summary>
    public sealed record MediaEntry(MediaRef Media, MediaSource Source, string? Path, string? OverridePath);

    /// <summary>What a prefetch did: files fetched, files that were already here, and one message per file that could not be had.</summary>
    public sealed record MediaPrefetchResult(int Downloaded, int AlreadyHere, IReadOnlyList<string> Failed)
    {
        public static MediaPrefetchResult None { get; } = new(0, 0, Array.Empty<string>());
    }

    /// <summary>
    /// Media kept on the portal (<see cref="MediaKind.Server"/>), cached on this computer so playback never touches the network:
    /// libmpv and the renderer get a plain file from <see cref="TryGetLocalPath"/>, and a file is downloaded ahead of time
    /// (<see cref="EnsureLocalAsync"/> / <see cref="PrefetchAsync"/>), checked against the ref's MD5 BEFORE it is put in place, so a
    /// damaged or half-finished download is never played. Media ids never change content, so a cached file is never stale.
    ///
    /// Cache layout: <c>{dir}/{media id}{extension of the name}</c> (the extension lets players pick a decoder) plus
    /// <c>server-media-index.json</c> remembering each id's name and MD5, so a path in the cache can be turned back into the exact
    /// ref it came from (see <see cref="CreatePathMap"/>): without that, a theme pulled from the portal would look edited here.
    ///
    /// **Local override** (per computer, never synced): a portal file can be told to use a file on this computer instead. It wins over
    /// the cache and over any download, so a service can run from a known local copy with the network down. Overrides live in their
    /// own file (not in the cache folder, which is safe to delete) and are looked up by media id, not by name.
    /// </summary>
    public sealed class ServerMediaStore : IMediaStore
    {
        /// <summary>Streams the media with this id into the stream (see <c>PortalClient.DownloadMediaAsync</c>).</summary>
        public delegate Task Downloader(string mediaId, Stream destination, IProgress<double>? progress, CancellationToken cancellationToken);

        private const string IndexFileName = "server-media-index.json";
        private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private readonly string _directory;
        private readonly Func<Downloader?> _downloader;
        private readonly object _indexLock = new();
        private readonly SemaphoreSlim _downloads = new(1, 1);
        private readonly string _overridesFile;
        private Dictionary<string, IndexEntry>? _index;
        private Dictionary<string, OverrideEntry>? _overrides;

        private sealed record IndexEntry(string Name, string? Md5);

        private sealed record OverrideEntry(string Path, string Name, string? Md5);

        /// <param name="directory">The cache folder (created when first needed).</param>
        /// <param name="downloader">The current downloader, or null when there is no signed-in portal session (offline).</param>
        /// <param name="overridesFile">Where the local overrides are kept (default: next to the cache; the app passes a file in the app data folder).</param>
        public ServerMediaStore(string directory, Func<Downloader?> downloader, string? overridesFile = null)
        {
            _directory = Path.GetFullPath(directory);
            _downloader = downloader;
            _overridesFile = overridesFile ?? Path.Combine(_directory, "local-overrides.json");
        }

        public string Directory => _directory;

        /// <summary>The media id of a Server ref, only if it is a GUID (it becomes part of a file name, so nothing else is accepted).</summary>
        private static string? IdOf(MediaRef media) =>
            media.Kind == MediaKind.Server && Guid.TryParse(media.ServerFileId, out var id) ? id.ToString("D") : null;

        private static string ExtensionOf(string name)
        {
            var ext = Path.GetExtension(name ?? "");
            return ext.Length is > 1 and <= 8 && ext.Skip(1).All(char.IsAsciiLetterOrDigit) ? ext.ToLowerInvariant() : "";
        }

        /// <summary>Where the ref's file is (or would be) in the cache, whether or not it has been downloaded; null for other kinds.</summary>
        public string? CachePathOf(MediaRef media) =>
            IdOf(media) is { } id ? Path.Combine(_directory, id + ExtensionOf(media.Name)) : null;

        public bool IsAvailableLocally(MediaRef media) => TryGetLocalPath(media) != null;

        public string? TryGetLocalPath(MediaRef media)
        {
            if (OverridePathOf(media) is { } overridden && File.Exists(overridden)) return overridden;
            var path = CachePathOf(media);
            return path != null && File.Exists(path) ? path : null;
        }

        public Task<Stream?> OpenAsync(MediaRef media, CancellationToken cancellationToken = default)
        {
            var path = TryGetLocalPath(media);
            Stream? stream = path == null
                ? null
                : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return Task.FromResult(stream);
        }

        public async Task EnsureLocalAsync(MediaRef media, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            var path = CachePathOf(media) ?? throw new FileNotFoundException($"'{media.Name}' is not a portal file.");
            if (TryGetLocalPath(media) != null) { progress?.Report(1); return; } // a local override or the cache: no network needed

            var download = _downloader() ?? throw new FileNotFoundException(
                $"'{media.Name}' is not on this computer yet and the portal is not signed in, so it cannot be fetched.", path);

            await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
            var part = path + ".part";
            try
            {
                if (TryGetLocalPath(media) != null) { progress?.Report(1); return; } // another caller fetched it while this one waited

                System.IO.Directory.CreateDirectory(_directory);
                try
                {
                    await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                        await download(IdOf(media)!, output, progress, cancellationToken).ConfigureAwait(false);

                    if (!string.IsNullOrWhiteSpace(media.Md5) && await Md5OfAsync(part, cancellationToken).ConfigureAwait(false) is var actual
                        && !string.Equals(actual, media.Md5.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"'{media.Name}' was damaged in transit (its checksum does not match), so it was not kept.");

                    File.Move(part, path, overwrite: true);
                }
                catch (PortalException e)
                {
                    throw new FileNotFoundException($"'{media.Name}' could not be fetched: {e.Message}", path, e);
                }
                finally
                {
                    try { File.Delete(part); } catch (IOException) { /* nothing useful to do: it is overwritten next time */ }
                }

                Remember(media);
                progress?.Report(1);
            }
            finally
            {
                _downloads.Release();
            }
        }

        public async Task<MediaStatus> CheckAsync(MediaRef media, bool verifyChecksum = false, CancellationToken cancellationToken = default)
        {
            var path = TryGetLocalPath(media);
            if (path == null) return MediaStatus.Missing;
            if (!verifyChecksum || string.IsNullOrWhiteSpace(media.Md5)) return MediaStatus.Ok;
            return string.Equals(await Md5OfAsync(path, cancellationToken).ConfigureAwait(false), media.Md5.Trim(), StringComparison.OrdinalIgnoreCase)
                ? MediaStatus.Ok
                : MediaStatus.ChecksumMismatch;
        }

        /// <summary>
        /// Fetches whatever of these refs is not here yet, one at a time. A file that cannot be had is reported and the rest carry
        /// on: a failure here must never block a pull or a service.
        /// </summary>
        public async Task<MediaPrefetchResult> PrefetchAsync(
            IEnumerable<MediaRef> refs, IProgress<string>? status = null, CancellationToken cancellationToken = default)
        {
            int downloaded = 0, here = 0;
            var failed = new List<string>();
            var wanted = refs.Where(r => IdOf(r) != null).GroupBy(r => IdOf(r)!).Select(g => g.First()).ToList();
            for (var i = 0; i < wanted.Count; i++)
            {
                var media = wanted[i];
                if (IsAvailableLocally(media)) { here++; continue; }
                try
                {
                    status?.Report($"Downloading {media.Name} ({i + 1} of {wanted.Count})...");
                    await EnsureLocalAsync(media, null, cancellationToken).ConfigureAwait(false);
                    downloaded++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    failed.Add($"{media.Name}: {e.Message}");
                }
            }

            return new MediaPrefetchResult(downloaded, here, failed);
        }

        /// <summary>
        /// The <see cref="MediaPathMap"/> songs and themes use on this computer: a Server ref becomes its cache path, and a path in
        /// the cache becomes the same Server ref again (name and checksum from the index), so a pulled theme hashes the same as it
        /// did when it was applied. Every other path stays a Local ref, as with the default map.
        /// </summary>
        public MediaPathMap CreatePathMap() => new()
        {
            ToRef = path => RefForCachePath(path) ?? RefForOverridePath(path) ?? new MediaRef(MediaKind.Local, path),
            ToPath = media =>
            {
                var cached = CachePathOf(media);
                if (cached == null) return media.Name;
                Remember(media);
                // the local file this computer was told to use wins while it exists; otherwise the cache path (downloaded or not yet)
                return OverridePathOf(media) is { } overridden && File.Exists(overridden) ? overridden : cached;
            },
        };

        // ---- local overrides ----

        /// <summary>The local file chosen for this media (it may no longer exist), or null when none was chosen.</summary>
        public string? OverridePathOf(MediaRef media)
        {
            var key = IdOf(media);
            if (key == null) return null;
            lock (_indexLock)
            {
                return LoadOverrides().TryGetValue(key, out var entry) ? entry.Path : null;
            }
        }

        /// <summary>Whether <paramref name="path"/> is the file this media's checksum describes: Ok, ChecksumMismatch (a different or
        /// re-encoded file) or Missing. A ref without a checksum cannot be compared, so any existing file is Ok.</summary>
        public async Task<MediaStatus> CheckFileAsync(MediaRef media, string path, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(path)) return MediaStatus.Missing;
            if (string.IsNullOrWhiteSpace(media.Md5)) return MediaStatus.Ok;
            return string.Equals(await Md5OfAsync(path, cancellationToken).ConfigureAwait(false), media.Md5.Trim(), StringComparison.OrdinalIgnoreCase)
                ? MediaStatus.Ok
                : MediaStatus.ChecksumMismatch;
        }

        /// <summary>Makes this computer use <paramref name="path"/> for the media. The file must exist, be an absolute path and not
        /// be inside the cache. Whether it is the portal's exact file is the caller's call (see <see cref="CheckFileAsync"/>).</summary>
        public void SetOverride(MediaRef media, string path)
        {
            var key = IdOf(media) ?? throw new ArgumentException("Only portal files can use a local file.", nameof(media));
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose a file by its full path.", nameof(path));
            var full = Path.GetFullPath(path);
            if (!File.Exists(full)) throw new FileNotFoundException("That file does not exist.", full);
            if (RelativeFilePathResolver.IsUnderDirectory(_directory, full)) throw new ArgumentException("Choose a file outside the portal media cache.", nameof(path));
            lock (_indexLock)
            {
                LoadOverrides()[key] = new OverrideEntry(full, media.Name, media.Md5);
                SaveOverrides();
            }

            Remember(media); // the file list shows it by name
        }

        /// <summary>Goes back to the cached/downloaded copy. Returns false when there was no override.</summary>
        public bool ClearOverride(MediaRef media)
        {
            var key = IdOf(media);
            if (key == null) return false;
            lock (_indexLock)
            {
                if (!LoadOverrides().Remove(key)) return false;
                SaveOverrides();
                return true;
            }
        }

        /// <summary>The portal files this computer knows about (every one a pull has seen), with where each comes from.</summary>
        public IReadOnlyList<MediaEntry> Known()
        {
            List<(string Key, IndexEntry? Index, OverrideEntry? Over)> all;
            lock (_indexLock)
            {
                var index = LoadIndex();
                var overrides = LoadOverrides();
                all = index.Keys.Union(overrides.Keys)
                    .Select(k => (k, index.GetValueOrDefault(k), overrides.GetValueOrDefault(k))).ToList();
            }

            return all.Select(x =>
            {
                var media = new MediaRef(MediaKind.Server, x.Index?.Name ?? x.Over!.Name, x.Index?.Md5 ?? x.Over?.Md5, ServerFileId: x.Key);
                var cached = CachePathOf(media);
                var cachedHere = cached != null && File.Exists(cached);
                if (x.Over is { } o)
                    return File.Exists(o.Path)
                        ? new MediaEntry(media, MediaSource.LocalOverride, o.Path, o.Path)
                        : new MediaEntry(media, MediaSource.OverrideMissing, cachedHere ? cached : null, o.Path);
                return new MediaEntry(media, cachedHere ? MediaSource.Cached : MediaSource.NotDownloaded, cachedHere ? cached : null, null);
            }).OrderBy(e => e.Media.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private MediaRef? RefForOverridePath(string path)
        {
            if (!Path.IsPathFullyQualified(path)) return null;
            lock (_indexLock)
            {
                foreach (var (key, entry) in LoadOverrides())
                {
                    if (!string.Equals(entry.Path, path, PathComparison)) continue;
                    LoadIndex().TryGetValue(key, out var known);
                    return new MediaRef(MediaKind.Server, known?.Name ?? entry.Name, known?.Md5 ?? entry.Md5, ServerFileId: key);
                }
            }

            return null;
        }

        private Dictionary<string, OverrideEntry> LoadOverrides()
        {
            if (_overrides != null) return _overrides;
            try
            {
                _overrides = File.Exists(_overridesFile)
                    ? JsonSerializer.Deserialize<Dictionary<string, OverrideEntry>>(File.ReadAllText(_overridesFile)) ?? new()
                    : new();
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                Serilog.Log.Warning(e, "ServerMediaStore: could not read {File}; no local overrides are in effect", _overridesFile);
                _overrides = new();
            }

            return _overrides;
        }

        private void SaveOverrides()
        {
            var folder = Path.GetDirectoryName(_overridesFile);
            if (!string.IsNullOrEmpty(folder)) System.IO.Directory.CreateDirectory(folder);
            var temp = _overridesFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_overrides));
            File.Move(temp, _overridesFile, overwrite: true); // a failure surfaces to the caller: an override that was not saved must not look saved
        }

        private MediaRef? RefForCachePath(string path)
        {
            if (!Path.IsPathFullyQualified(path) || !RelativeFilePathResolver.IsUnderDirectory(_directory, path)) return null;
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id)) return null;
            var key = id.ToString("D");
            lock (_indexLock)
            {
                return LoadIndex().TryGetValue(key, out var entry) ? new MediaRef(MediaKind.Server, entry.Name, entry.Md5, ServerFileId: key) : null;
            }
        }

        private void Remember(MediaRef media)
        {
            var key = IdOf(media);
            if (key == null) return;
            lock (_indexLock)
            {
                var index = LoadIndex();
                var entry = new IndexEntry(media.Name, media.Md5);
                if (index.TryGetValue(key, out var old) && old == entry) return;
                index[key] = entry;
                try
                {
                    System.IO.Directory.CreateDirectory(_directory);
                    var temp = Path.Combine(_directory, IndexFileName + ".tmp");
                    File.WriteAllText(temp, JsonSerializer.Serialize(index));
                    File.Move(temp, Path.Combine(_directory, IndexFileName), overwrite: true);
                }
                catch (IOException e)
                {
                    Serilog.Log.Warning(e, "ServerMediaStore: could not save the cache index in {Directory}", _directory);
                }
            }
        }

        private Dictionary<string, IndexEntry> LoadIndex()
        {
            if (_index != null) return _index;
            try
            {
                var file = Path.Combine(_directory, IndexFileName);
                _index = File.Exists(file)
                    ? JsonSerializer.Deserialize<Dictionary<string, IndexEntry>>(File.ReadAllText(file)) ?? new()
                    : new();
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                _index = new(); // a damaged index only loses names: they come back with the next pull
            }

            return _index;
        }

        private static async Task<string> Md5OfAsync(string path, CancellationToken cancellationToken)
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return Convert.ToHexString(await MD5.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }
    }
}

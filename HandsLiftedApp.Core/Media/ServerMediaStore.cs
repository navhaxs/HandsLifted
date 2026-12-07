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
    /// </summary>
    public sealed class ServerMediaStore : IMediaStore
    {
        /// <summary>Streams the media with this id into the stream (see <c>PortalClient.DownloadMediaAsync</c>).</summary>
        public delegate Task Downloader(string mediaId, Stream destination, IProgress<double>? progress, CancellationToken cancellationToken);

        private const string IndexFileName = "server-media-index.json";

        private readonly string _directory;
        private readonly Func<Downloader?> _downloader;
        private readonly object _indexLock = new();
        private readonly SemaphoreSlim _downloads = new(1, 1);
        private Dictionary<string, IndexEntry>? _index;

        private sealed record IndexEntry(string Name, string? Md5);

        /// <param name="directory">The cache folder (created when first needed).</param>
        /// <param name="downloader">The current downloader, or null when there is no signed-in portal session (offline).</param>
        public ServerMediaStore(string directory, Func<Downloader?> downloader)
        {
            _directory = Path.GetFullPath(directory);
            _downloader = downloader;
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
            if (File.Exists(path)) { progress?.Report(1); return; }

            var download = _downloader() ?? throw new FileNotFoundException(
                $"'{media.Name}' is not on this computer yet and the portal is not signed in, so it cannot be fetched.", path);

            await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
            var part = path + ".part";
            try
            {
                if (File.Exists(path)) { progress?.Report(1); return; } // another caller fetched it while this one waited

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
            ToRef = path => RefForCachePath(path) ?? new MediaRef(MediaKind.Local, path),
            ToPath = media =>
            {
                var cached = CachePathOf(media);
                if (cached == null) return media.Name;
                Remember(media);
                return cached;
            },
        };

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

using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Serilog;

namespace HandsLiftedApp.Core.Utils
{
    /// <summary>
    /// Decodes still-image thumbnails for tiles (media library browser, slide lists). Kept apart from
    /// <c>BitmapLoader.Cache</c> (20 slots, 1920 px, used by live slides) so browsing a huge folder
    /// can never evict or compete with slide bitmaps:
    /// <list type="bullet">
    /// <item>decodes at tile size, not slide size;</item>
    /// <item>its own LRU bounded by decoded bytes;</item>
    /// <item>concurrent requests for one path share one decode;</item>
    /// <item>requests for paths the UI has since released (<see cref="Want"/>/<see cref="Release"/>) are
    /// dropped before touching the disk.</item>
    /// </list>
    /// </summary>
    public static class LibraryThumbnailPipeline
    {
        public const int DecodeWidth = 640;
        private const long ByteBudget = 128L * 1024 * 1024;

        private static readonly object CacheLock = new();
        private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap, long Bytes)>> Cache = new();
        private static readonly LinkedList<(string Key, Bitmap Bitmap, long Bytes)> Lru = new();
        private static long _cachedBytes;

        private static readonly ConcurrentDictionary<string, Task<Bitmap?>> InFlight = new();

        // Paths that lazy tiles currently want. A path present with count 0 was wanted and then
        // released (tile scrolled away / folder left): its queued load is stale. Paths never
        // registered (non-lazy consumers) are never considered stale.
        private static readonly object WantLock = new();
        private static readonly Dictionary<string, int> Wanted = new();

        public static void Want(string path)
        {
            lock (WantLock)
            {
                Wanted[path] = Wanted.GetValueOrDefault(path) + 1;
            }
        }

        public static void Release(string path)
        {
            lock (WantLock)
            {
                if (Wanted.TryGetValue(path, out var c))
                {
                    Wanted[path] = Math.Max(0, c - 1);
                }
            }
        }

        public static bool IsStale(string path)
        {
            lock (WantLock)
            {
                return Wanted.TryGetValue(path, out var c) && c <= 0;
            }
        }

        private static void ForgetIfIdle(string path)
        {
            lock (WantLock)
            {
                if (Wanted.TryGetValue(path, out var c) && c <= 0) Wanted.Remove(path);
            }
        }

        public static Bitmap? TryGetCached(string path)
        {
            lock (CacheLock)
            {
                if (!Cache.TryGetValue(path, out var node)) return null;
                Lru.Remove(node);
                Lru.AddFirst(node);
                return node.Value.Bitmap;
            }
        }

        /// <summary>
        /// Loads (or returns the cached/in-flight) thumbnail. <paramref name="gate"/> limits how many
        /// decodes run at once; it is awaited before any disk access.
        /// </summary>
        public static Task<Bitmap?> LoadAsync(string path, SemaphoreSlim gate)
        {
            var cached = TryGetCached(path);
            if (cached != null) return Task.FromResult<Bitmap?>(cached);

            return InFlight.GetOrAdd(path, p => Task.Run(async () =>
            {
                try
                {
                    return await DecodeAsync(p, gate).ConfigureAwait(false);
                }
                finally
                {
                    InFlight.TryRemove(p, out _);
                }
            }));
        }

        private static async Task<Bitmap?> DecodeAsync(string path, SemaphoreSlim gate)
        {
            StallDiagnostics.ThumbWaiting(1);
            await gate.WaitAsync().ConfigureAwait(false);
            StallDiagnostics.ThumbWaiting(-1);
            StallDiagnostics.ThumbInFlight(1);
            try
            {
                if (IsStale(path))
                {
                    ForgetIfIdle(path);
                    return null; // left the viewport / folder while queued: skip the read entirely
                }

                if (!File.Exists(path)) return null;

                // Read through our own buffered stream; Skia decodes straight from it.
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                    bufferSize: 81920, FileOptions.SequentialScan);
                var bitmap = Bitmap.DecodeToWidth(stream, DecodeWidth);
                Add(path, bitmap);
                return bitmap;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Thumbnail decode failed for {Path}", path);
                return null;
            }
            finally
            {
                StallDiagnostics.ThumbInFlight(-1);
                gate.Release();
            }
        }

        private static void Add(string key, Bitmap bitmap)
        {
            var bytes = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
            lock (CacheLock)
            {
                if (Cache.TryGetValue(key, out var existing))
                {
                    _cachedBytes -= existing.Value.Bytes;
                    Lru.Remove(existing);
                }

                var node = Lru.AddFirst((key, bitmap, bytes));
                Cache[key] = node;
                _cachedBytes += bytes;

                // Evicted bitmaps are NOT disposed: a tile may still be showing one, and the
                // GC/finalizer frees the native memory once the last control lets go.
                while (_cachedBytes > ByteBudget && Lru.Count > 1)
                {
                    var last = Lru.Last!;
                    Lru.RemoveLast();
                    Cache.Remove(last.Value.Key);
                    _cachedBytes -= last.Value.Bytes;
                }
            }
        }
    }
}

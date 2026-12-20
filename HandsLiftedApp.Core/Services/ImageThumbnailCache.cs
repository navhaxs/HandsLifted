using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media.Imaging;

namespace HandsLiftedApp.Core.Services;

/// <summary>
/// Byte-capped LRU of generated image-slide thumbnails, keyed by (file, last-write time, pixel width). Lets a
/// thumbnail size that was already rendered (slider back to a previous notch, the same picture on several slides,
/// a re-sync that reproduces the same file) be reused instead of re-decoding and re-downscaling the full picture.
/// Thread safe. Evicted bitmaps are deliberately NOT disposed: a slide may still be showing one, and the GC
/// finalizer releases it once nothing references it.
/// </summary>
public sealed class ImageThumbnailCache
{
    public static ImageThumbnailCache Shared { get; } = new(96L * 1024 * 1024);

    private readonly record struct Key(string Path, long Stamp, int Width);

    private readonly object _gate = new();
    private readonly Dictionary<Key, LinkedListNode<(Key Key, Bitmap Bitmap, long Bytes)>> _map = new();
    private readonly LinkedList<(Key Key, Bitmap Bitmap, long Bytes)> _lru = new(); // first = most recent
    private readonly long _maxBytes;
    private long _bytes;

    public ImageThumbnailCache(long maxBytes) => _maxBytes = maxBytes;

    public int Count { get { lock (_gate) return _map.Count; } }
    public long Bytes { get { lock (_gate) return _bytes; } }

    /// <summary>Cached thumbnail at <paramref name="width"/>, or one created by <paramref name="create"/> and stored.</summary>
    public Bitmap? GetOrCreate(string? path, int width, Func<Bitmap?> create)
    {
        if (string.IsNullOrEmpty(path))
            return create();

        var key = new Key(path, StampOf(path), width);
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Bitmap;
            }
        }

        var bitmap = create(); // outside the lock: decoding/resizing is slow
        if (bitmap == null)
            return null;

        var bytes = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing)) // another thread won the race: share its bitmap
                return existing.Value.Bitmap;

            _map[key] = _lru.AddFirst((key, bitmap, bytes));
            _bytes += bytes;
            while (_bytes > _maxBytes && _lru.Count > 1)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }
        }
        return bitmap;
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
            _bytes = 0;
        }
    }

    private static long StampOf(string path)
    {
        if (path.StartsWith("avares://", StringComparison.OrdinalIgnoreCase)) return 0;
        try { return File.GetLastWriteTimeUtc(path).Ticks; }
        catch { return 0; }
    }
}

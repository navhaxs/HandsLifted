using System;
using System.Collections.Generic;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>
/// A bitmap borrowed from a cache: it stays valid until the lease is disposed, even if another thread evicts it
/// meanwhile. Dispose the lease, never the bitmap.
/// </summary>
internal sealed class BitmapLease : IDisposable
{
    private Action? _release;

    public BitmapLease(SKBitmap bitmap, Action? release = null)
    {
        Bitmap = bitmap;
        _release = release;
    }

    public SKBitmap Bitmap { get; }

    public void Dispose()
    {
        _release?.Invoke();
        _release = null;
    }
}

/// <summary>
/// Thread-safe LRU of decoded bitmaps that owns them. Drawing happens on several threads (UI, thumbnail queue, NDI),
/// so an evicted bitmap is disposed only once nobody holds a lease on it.
/// </summary>
internal sealed class BitmapLeaseCache<TKey> where TKey : notnull
{
    private sealed class Entry
    {
        public required SKBitmap Bitmap;
        public required LinkedListNode<TKey> Node;
        public int Leases;
        public bool Evicted;
    }

    private readonly object _gate = new();
    private readonly Dictionary<TKey, Entry> _entries = new();
    private readonly LinkedList<TKey> _order = new(); // first = least recently used
    private readonly int _capacity;

    public BitmapLeaseCache(int capacity) => _capacity = capacity;

    public BitmapLease? TryAcquire(TKey key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
                return null;

            _order.Remove(entry.Node);
            _order.AddLast(entry.Node);
            return Lease(entry);
        }
    }

    /// <summary>
    /// Takes ownership of <paramref name="bitmap"/> and leases it. If another thread added the key meanwhile,
    /// <paramref name="bitmap"/> is disposed and the existing one is leased instead.
    /// </summary>
    public BitmapLease Add(TKey key, SKBitmap bitmap)
    {
        lock (_gate)
        {
            if (TryAcquire(key) is { } existing)
            {
                bitmap.Dispose(); // never shared
                return existing;
            }

            while (_entries.Count >= _capacity)
                EvictOldest();

            var entry = new Entry { Bitmap = bitmap, Node = _order.AddLast(key) };
            _entries[key] = entry;
            return Lease(entry);
        }
    }

    // Must be called under _gate.
    private BitmapLease Lease(Entry entry)
    {
        entry.Leases++;
        return new BitmapLease(entry.Bitmap, () => Release(entry));
    }

    private void Release(Entry entry)
    {
        lock (_gate)
        {
            if (--entry.Leases == 0 && entry.Evicted)
                entry.Bitmap.Dispose();
        }
    }

    // Must be called under _gate.
    private void EvictOldest()
    {
        var key = _order.First!.Value;
        _order.RemoveFirst();
        if (!_entries.Remove(key, out var entry))
            return;

        entry.Evicted = true;
        if (entry.Leases == 0)
            entry.Bitmap.Dispose();
    }
}

using System.Collections.Concurrent;
using HandsLiftedApp.Portal;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.WebCore;

/// <summary>
/// The renderer's <see cref="IAssetSource"/> in the browser: there are no files, so the page fetches an image (a portal media item)
/// and hands the bytes over with <c>Api.AddAsset</c> under the path <see cref="PathOf"/> gives. Media items are immutable (a new
/// content is a new id), so a stored asset never goes stale.
/// </summary>
public sealed class WebAssets : IAssetSource
{
    private readonly ConcurrentDictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string path, byte[] data) => _assets[path] = data;

    public bool Has(string path) => _assets.ContainsKey(path);

    public Stream? Open(string path) => _assets.TryGetValue(path, out var data) ? new MemoryStream(data, writable: false) : null;

    public DateTime? GetStamp(string path) => _assets.ContainsKey(path) ? DateTime.MinValue : null;

    /// <summary>The asset path of a portal media reference (kind Server), or null when it is not one this page can load.</summary>
    public static string? PathOf(MediaRef? media) =>
        media is { Kind: MediaKind.Server, ServerFileId: { Length: > 0 } id } ? "media://" + id : null;
}

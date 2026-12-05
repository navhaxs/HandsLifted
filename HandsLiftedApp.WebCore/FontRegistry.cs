using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.WebCore;

/// <summary>
/// Fonts handed over by the page as bytes (WASM cannot see system fonts). Picks the registered face of the requested family
/// closest in weight (same italic-ness preferred); an unknown family falls back to the first registered family. Every call
/// returns a fresh typeface the caller owns (CLAUDE.md SkiaSharp rule).
/// </summary>
public sealed class FontRegistry : IFontProvider
{
    private sealed record Face(string Family, int Weight, bool Italic, byte[] Data);

    private readonly List<Face> _faces = new();

    public void Add(string family, int weight, bool italic, byte[] data) =>
        _faces.Add(new Face(family, weight, italic, data));

    public IReadOnlyList<string> Families => _faces.Select(f => f.Family).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public SKTypeface Get(string family, int weight, bool italic)
    {
        if (_faces.Count == 0) return SKTypeface.Default;

        var ofFamily = _faces.Where(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase)).ToList();
        if (ofFamily.Count == 0)
        {
            var first = _faces[0].Family;
            ofFamily = _faces.Where(f => f.Family == first).ToList();
        }

        var best = ofFamily
            .OrderBy(f => f.Italic == italic ? 0 : 1)
            .ThenBy(f => Math.Abs(f.Weight - weight))
            .First();
        return SKTypeface.FromData(SKData.CreateCopy(best.Data)) ?? SKTypeface.Default;
    }
}

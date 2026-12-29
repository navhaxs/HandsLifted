// HandsLiftedApp.Core/Render/Skia/RenderServices.cs
// UI-free (SkiaSharp + BCL only): moves into the rendering library unchanged. The host (desktop app, WASM page, tests)
// replaces the defaults at startup if it needs different fonts or asset locations.
using System;
using System.IO;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>Looks up typefaces. Every call must return a fresh <see cref="SKTypeface"/> that the caller owns and disposes.</summary>
public interface IFontProvider
{
    /// <param name="weight">Numeric weight, 100-900 (400 normal, 700 bold).</param>
    SKTypeface Get(string family, int weight, bool italic);

    /// <summary>A typeface that has <paramref name="codepoint"/>, for text the requested family cannot show, or null.</summary>
    SKTypeface? MatchCharacter(int codepoint, int weight, bool italic) => null;
}

/// <summary>Opens the images (backgrounds, custom-slide pictures) the renderer draws.</summary>
public interface IAssetSource
{
    /// <summary>Opens the image, or null if it does not exist. The caller disposes the stream.</summary>
    Stream? Open(string path);

    /// <summary>
    /// Cache-validation stamp: changes when the asset's content changes, <see cref="DateTime.MinValue"/> for assets that
    /// never change (built-in resources), null if the asset does not exist.
    /// </summary>
    DateTime? GetStamp(string path);
}

/// <summary>The process-wide font and asset providers used by the spec builders, drawer and renderer.</summary>
public static class RenderServices
{
    /// <summary>Fonts from a user folder; the default <see cref="Fonts"/> consults these before the OS fonts.</summary>
    public static CustomFontRegistry CustomFonts { get; } = new();

    public static IFontProvider Fonts { get; set; } = new CompositeFontProvider(CustomFonts, new SystemFontProvider());

    public static IAssetSource Assets { get; set; } = new FileAssetSource();
}

/// <summary>A custom (folder) font wins over an installed font of the same family name; anything else is the fallback's.</summary>
public sealed class CompositeFontProvider : IFontProvider
{
    private readonly CustomFontRegistry _custom;
    private readonly IFontProvider _fallback;

    public CompositeFontProvider(CustomFontRegistry custom, IFontProvider fallback)
    {
        _custom = custom;
        _fallback = fallback;
    }

    public SKTypeface Get(string family, int weight, bool italic) =>
        _custom.Open(family, weight, italic) ?? _fallback.Get(family, weight, italic);

    public SKTypeface? MatchCharacter(int codepoint, int weight, bool italic) =>
        _fallback.MatchCharacter(codepoint, weight, italic);
}

public sealed class SystemFontProvider : IFontProvider
{
    public SKTypeface Get(string family, int weight, bool italic)
    {
        var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        return SKTypeface.FromFamilyName(family, (SKFontStyleWeight)weight, SKFontStyleWidth.Normal, slant)
               ?? SKTypeface.Default;
    }

    public SKTypeface? MatchCharacter(int codepoint, int weight, bool italic)
    {
        var slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        return SKFontManager.Default.MatchCharacter(
            null, (SKFontStyleWeight)weight, SKFontStyleWidth.Normal, slant, null, codepoint);
    }
}

/// <summary>Plain files on disk.</summary>
public class FileAssetSource : IAssetSource
{
    public virtual Stream? Open(string path) => File.Exists(path) ? File.OpenRead(path) : null;

    public virtual DateTime? GetStamp(string path) => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
}

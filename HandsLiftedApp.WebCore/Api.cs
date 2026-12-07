using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Portal;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Builders;
using SkiaSharp;

namespace HandsLiftedApp.WebCore;

public static class Program
{
    public static void Main() { }
}

/// <summary>
/// What the page can call. Everything crosses the boundary as strings (the Portal JSON contract) or bytes (fonts in, RGBA pixels
/// out), so the TypeScript side never sees a .NET type and a different backend or UI can reuse the core unchanged.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class Api
{
    private static readonly FontRegistry Fonts = new();
    private static readonly WebAssets Assets = new();
    private static string _timing = "{}";

    /// <summary>Starts the core: ReactiveUI for the Data models and the (empty) font registry. Call once, then <see cref="AddFont"/>.</summary>
    [JSExport]
    public static void Init()
    {
        HeadlessReactiveUI.Init();
        RenderServices.Fonts = Fonts;
        RenderServices.Assets = Assets;
    }

    /// <summary>Hands the renderer an image (PNG/JPEG/...) under the path <c>media://{id}</c> a theme's background picture resolves to.</summary>
    [JSExport]
    public static void AddAsset(string path, byte[] data) => Assets.Add(path, data);

    [JSExport]
    public static bool HasAsset(string path) => Assets.Has(path);

    [JSExport]
    public static void AddFont(string family, int weight, bool italic, byte[] data) => Fonts.Add(family, weight, italic, data);

    [JSExport]
    public static string[] FontFamilies() => Fonts.Families.ToArray();

    /// <summary>A new theme as ThemeRecord JSON, with the desktop's defaults (the page edits this and sends it back to render).</summary>
    [JSExport]
    public static string DefaultThemeJson()
    {
        var theme = new BaseSlideTheme { Name = "New theme" };
        var family = Fonts.Families.FirstOrDefault();
        var record = ThemeMapper.ToRecord(theme, 0, DateTimeOffset.UtcNow);
        if (family != null) record = record with { FontFamily = family };
        return PortalJson.Serialize(record);
    }

    /// <summary>One song slide: the text lines, drawn with the theme. Returns RGBA bytes, <paramref name="width"/> wide and 16:9 (the slide is laid out at 1920x1080 and scaled).</summary>
    [JSExport]
    public static byte[] RenderSong(string themeJson, string lyrics, int width)
    {
        var theme = PortalJson.Deserialize<ThemeRecord>(themeJson)!.ToSnapshot();
        return Draw(() => SongSlideSpecBuilder.Build(lyrics, theme, false), width);
    }

    /// <summary>The song's title slide (title and copyright).</summary>
    [JSExport]
    public static byte[] RenderTitle(string themeJson, string title, string copyright, int width)
    {
        var theme = PortalJson.Deserialize<ThemeRecord>(themeJson)!.ToSnapshot();
        return Draw(() => SongTitleSlideSpecBuilder.Build(title, copyright, theme, false), width);
    }

    /// <summary>Three-way merge of a song (base = the copy both edits started from, mine = the page's, theirs = the server's); see
    /// <see cref="RecordMergeJson"/> for the JSON shapes. The same code the desktop uses.</summary>
    [JSExport]
    public static string MergeSong(string baseJson, string mineJson, string theirsJson, string choicesJson) =>
        RecordMergeJson.Song(baseJson, mineJson, theirsJson, choicesJson);

    [JSExport]
    public static string MergeTheme(string baseJson, string mineJson, string theirsJson, string choicesJson) =>
        RecordMergeJson.Theme(baseJson, mineJson, theirsJson, choicesJson);

    /// <summary>Spec-build and draw times of the last render, as JSON <c>{"buildMs":..,"drawMs":..}</c>.</summary>
    [JSExport]
    public static string LastTiming() => _timing;

    private static byte[] Draw(Func<SlideRenderSpec> build, int width)
    {
        var sw = Stopwatch.StartNew();
        var spec = build();
        var buildMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        // Slides are laid out in 1920x1080 space whatever the output size, so a smaller image must go through the scaled path.
        using var bmp = SlideRenderer.RenderThumbnail(spec, width);
        using var rgba = bmp.ColorType == SKColorType.Rgba8888 ? bmp.Copy() : bmp.Copy(SKColorType.Rgba8888);
        var bytes = rgba.GetPixelSpan().ToArray();
        _timing = string.Create(CultureInfo.InvariantCulture, $"{{\"buildMs\":{buildMs:F1},\"drawMs\":{sw.Elapsed.TotalMilliseconds:F1}}}");
        return bytes;
    }
}

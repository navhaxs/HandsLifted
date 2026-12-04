using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Builders;
using SkiaSharp;

namespace RealSpike;

public static class Program
{
    public static void Main() { }
}

/// <summary>Fonts from bytes handed in by JS (regular, bold, italic, bold-italic Arial).</summary>
internal sealed class BytesFontProvider(byte[] regular, byte[] bold, byte[] italic, byte[] boldItalic) : IFontProvider
{
    public SKTypeface Get(string family, int weight, bool italicFlag)
    {
        var bytes = weight >= 600 ? (italicFlag ? boldItalic : bold) : (italicFlag ? italic : regular);
        return SKTypeface.FromData(SKData.CreateCopy(bytes));
    }
}

internal sealed class MemoryAssetSource : IAssetSource
{
    public Dictionary<string, byte[]> Files { get; } = new();
    public Stream? Open(string path) => Files.TryGetValue(path, out var b) ? new MemoryStream(b) : null;
    public DateTime? GetStamp(string path) => Files.ContainsKey(path) ? DateTime.MinValue : null;
}

[SupportedOSPlatform("browser")]
public static partial class Api
{
    private const string Font = "Arial";
    private const string Lyrics = "Amazing grace, how sweet the sound\nThat saved a wretch like me";
    private static readonly MemoryAssetSource Assets = new();
    private static string _lastInfo = "{}";

    [JSExport]
    public static void Init(byte[] regular, byte[] bold, byte[] italic, byte[] boldItalic)
    {
        RenderServices.Fonts = new BytesFontProvider(regular, bold, italic, boldItalic);
        RenderServices.Assets = Assets;
        Assets.Files["/mem/bg.png"] = MakeImage(640, 360);
        Assets.Files["/mem/custom.png"] = MakeImage(640, 360);
        Assets.Files["/mem/custom-bg.png"] = MakeImage(960, 540);
    }

    private static byte[] MakeImage(int width, int height)
    {
        using var bmp = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                new[] { new SKColor(230, 80, 40), new SKColor(40, 90, 220) }, null, SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static ThemeSnapshot Theme(Func<ThemeSnapshot, ThemeSnapshot>? configure = null)
    {
        var theme = new ThemeSnapshot(
            FontFamily: Font, FontWeight: 400, Italic: false,
            FontSize: 90, LineHeight: 108, LineHeightEm: 1.2f,
            TextColor: SKColors.White, TextAlign: TextAlign.Center,
            AutofitEnabled: true, AutofitMinFontSizeRatio: 0.5f,
            TitleFontSize: 100, CopyrightFontSize: 45,
            TitleVerticalAlign: VerticalAlign.Center, TitleTextAlign: TextAlign.Center, CopyrightTextAlign: TextAlign.Center,
            Shadow: new DropShadowSpec(0, 8, 20, SKColors.Black),
            BackgroundColor: new SKColor(0x14, 0x21, 0x3d), BackgroundOpacity: 100, BackgroundGraphicPath: null);
        return configure?.Invoke(theme) ?? theme;
    }

    private static (SlideRenderSpec spec, SlideRenderSpec? prev, float progress, int thumb) Build(string name)
    {
        switch (name)
        {
            case "song-two-lines": return (SongSlideSpecBuilder.Build(Lyrics, Theme(), false), null, 1f, 0);
            case "song-wrapped":
            {
                var text = "Oh the deep, deep love of Jesus, vast, unmeasured, boundless, free, rolling as a mighty ocean in its fullness over me";
                return (SongSlideSpecBuilder.Build(text, Theme(t => t with { FontSize = 80, LineHeight = 96 }), false), null, 1f, 0);
            }
            case "song-autofit":
            {
                var text = "Line one of a long verse\nLine two of a long verse\nLine three of a long verse\nLine four of a long verse\nLine five of a long verse\nLine six of a long verse";
                return (SongSlideSpecBuilder.Build(text, Theme(t => t with { FontSize = 160, LineHeight = 192, AutofitEnabled = true }), false), null, 1f, 0);
            }
            case "song-right-shadow":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(t => t with { TextAlign = TextAlign.Right, Shadow = new DropShadowSpec(5, 5, 8, SKColors.Black) }), false), null, 1f, 0);
            case "song-bold-left":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(t => t with { FontWeight = 700, TextAlign = TextAlign.Left }), false), null, 1f, 0);
            case "song-italic-lineheight":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(t => t with { Italic = true, LineHeightEm = 1.6f, LineHeight = 144 }), false), null, 1f, 0);
            case "song-image-bg-opacity":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(t => t with { BackgroundGraphicPath = "/mem/bg.png", BackgroundOpacity = 50 }), false), null, 1f, 0);
            case "song-motion-bg":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(t => t with { BackgroundOpacity = 70 }), true), null, 1f, 0);
            case "song-null-theme":
                return (SongSlideSpecBuilder.Build(Lyrics, (ThemeSnapshot?)null, false), null, 1f, 0);
            case "song-title":
                return (SongTitleSlideSpecBuilder.Build("Amazing Grace", "Public Domain", Theme(t => t with { TitleFontSize = 110, CopyrightFontSize = 40 }), false), null, 1f, 0);
            case "scripture-paragraph":
            {
                var lines = new[]
                {
                    new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("John 3:16-17", IsSuperscript: false) }, IsHeader: true),
                    new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("16", true), new ScriptureParagraphRun("For God so loved the world that he gave his", false) }, false),
                    new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("one and only Son, that whoever believes in him", false) }, false),
                    new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("shall not perish but have eternal life. ", false), new ScriptureParagraphRun("17", true), new ScriptureParagraphRun("For God did", false) }, false),
                    new ScriptureParagraphLine(new[] { new ScriptureParagraphRun("not send his Son into the world to condemn the world.", false) }, false),
                };
                return (ScriptureParagraphSpecBuilder.Build(Theme(t => t with { FontSize = 60, LineHeight = 72 }), lines, null), null, 1f, 0);
            }
            case "custom-slide":
            {
                var transparent = new SKColor(0, 0, 0, 0);
                var slide = new CustomSlideSnapshot(new SKColor(0x2b, 0x2d, 0x42), null, new ElementSnapshot[]
                {
                    new TextElementSnapshot(160, 120, 900, 360,
                        "Welcome to church\nThis line is long enough that it has to wrap onto another line",
                        Font, true, false, true, 64, 64, TextAlign.Left, VerticalAlign.Top, SKColors.White, transparent),
                    new ImageElementSnapshot(900, 300, 640, 360, "/mem/custom.png"),
                    new TextElementSnapshot(100, 700, 1100, 260, "Centered in a filled box",
                        Font, false, true, false, 72, 72, TextAlign.Center, VerticalAlign.Center, SKColors.Black, new SKColor(0xed, 0xf2, 0xf4)),
                });
                return (CustomSlideSpecBuilder.Build(slide)!, null, 1f, 0);
            }
            case "custom-slide-image-bg":
            {
                var slide = new CustomSlideSnapshot(SKColors.White, "/mem/custom-bg.png", new ElementSnapshot[]
                {
                    new TextElementSnapshot(200, 400, 1500, 200, "Over a picture",
                        Font, false, false, false, 96, 96, TextAlign.Center, VerticalAlign.Center, SKColors.White, new SKColor(0, 0, 0, 0)),
                });
                return (CustomSlideSpecBuilder.Build(slide)!, null, 1f, 0);
            }
            case "transition-midway":
            {
                var theme = Theme();
                var from = SongSlideSpecBuilder.Build("First slide\nfirst verse", theme, false);
                var to = SongSlideSpecBuilder.Build("Second slide\nsecond verse", theme, false);
                return (to, from, 0.5f, 0);
            }
            case "thumbnail-song":
                return (SongSlideSpecBuilder.Build(Lyrics, Theme(), false), null, 1f, 320);
            default: throw new ArgumentException(name);
        }
    }

    [JSExport]
    public static string[] Scenarios() => new[]
    {
        "song-two-lines", "song-wrapped", "song-autofit", "song-right-shadow", "song-bold-left", "song-italic-lineheight",
        "song-image-bg-opacity", "song-motion-bg", "song-null-theme", "song-title", "scripture-paragraph",
        "custom-slide", "custom-slide-image-bg", "transition-midway", "thumbnail-song",
    };

    [JSExport]
    public static string LastInfoJson() => _lastInfo;

    [JSExport]
    public static byte[] Render(string name)
    {
        var sw = Stopwatch.StartNew();
        var (spec, prev, progress, thumb) = Build(name);
        double buildMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        using var bmp = thumb > 0 ? SlideRenderer.RenderThumbnail(spec, thumb) : SlideRenderer.RenderToSKBitmap(spec, 1920, 1080, prev, progress);
        double drawMs = sw.Elapsed.TotalMilliseconds;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _lastInfo = string.Create(inv, $"{{\"buildMs\":{buildMs},\"drawMs\":{drawMs},\"width\":{bmp.Width},\"height\":{bmp.Height},\"colorType\":\"{bmp.ColorType}\"}}");
        return bmp.GetPixelSpan().ToArray();
    }
}

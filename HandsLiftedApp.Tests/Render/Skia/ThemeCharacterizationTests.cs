using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Tests;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using SongTitleBuilder = HandsLiftedApp.Rendering.Builders.SongTitleSlideSpecBuilder;

namespace HandsLiftedApp.Tests.Render.Skia;

/// <summary>
/// Pins what song, title and scripture slides look like when built from a live theme: element geometry as text
/// (to 0.01 px) plus a golden PNG. Taken before themes became layouts, so an unedited theme must keep passing.
/// Baselines are in HandsLiftedApp.Rendering.Tests/Golden (theme-*).
/// </summary>
[TestClass]
public class ThemeCharacterizationTests
{
    private const string LongTitle =
        "Come Thou Fount of Every Blessing, Tune My Heart to Sing Thy Grace; Streams of Mercy Never Ceasing";

    // Four lines, the third blank.
    private const string LongCopyright =
        "Words: Robert Robinson, 1758 (public domain)\nMusic: Nettleton, traditional American melody\n\nUsed with permission. CCLI Licence #000000";

    private const string LongHeader = "The Gospel According to John, Chapter Three, Verses 16-21";

    // John 3:16-21, World English Bible (public domain).
    private static readonly ScriptureVerseRef[] John3 =
    [
        new(3, 16, "For God so loved the world, that he gave his only born Son, that whoever believes in him should not perish, but have eternal life."),
        new(3, 17, "For God didn’t send his Son into the world to judge the world, but that the world should be saved through him."),
        new(3, 18, "He who believes in him is not judged. He who doesn’t believe has been judged already, because he has not believed in the name of the only born Son of God."),
        new(3, 19, "This is the judgment, that the light has come into the world, and men loved the darkness rather than the light; for their works were evil."),
        new(3, 20, "For everyone who does evil hates the light, and doesn’t come to the light, lest his works would be exposed."),
        new(3, 21, "But he who does the truth comes to the light, that his works may be revealed, that they have been done in God."),
    ];

    [TestMethod]
    public Task SongCenter() => OnUiThread(() =>
        CheckSong("theme-song-center", Theme(), "Amazing grace, how sweet the sound\nThat saved a wretch like me"));

    [TestMethod]
    public Task SongLeftShadow() => OnUiThread(() =>
        CheckSong("theme-song-left-shadow", Theme(t =>
        {
            t.TextAlignment = SlideTextAlignment.Left;
            t.DropShadowOffsetX = 5;
            t.DropShadowOffsetY = 5;
            t.DropShadowBlurRadius = 8;
        }), "Amazing grace, how sweet the sound\nThat saved a wretch like me"));

    [TestMethod]
    public Task SongAutofit() => OnUiThread(() =>
    {
        var theme = Theme();
        var spec = SongSlideSpecBuilder.Build(
            "Amazing grace, how sweet the sound that saved a wretch like me\n" +
            "I once was lost, but now am found, was blind, but now I see\n" +
            "'Twas grace that taught my heart to fear, and grace my fears relieved\n" +
            "How precious did that grace appear the hour I first believed\n" +
            "Through many dangers, toils and snares I have already come\n" +
            "'Tis grace hath brought me safe thus far, and grace will lead me home", theme, false);

        Assert.IsTrue(((TextLineElement)spec.Elements[0]).FontSize < 90, "autofit must shrink for this case to mean anything");
        Check("theme-song-autofit", spec);
    });

    [TestMethod]
    public Task SongNoAutofitLineHeight115() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.AutofitEnabled = false;
            t.FontSize = 87;
            t.LineHeightEm = 1.15M;
        });
        var spec = SongSlideSpecBuilder.Build("Amazing grace, how sweet the sound\nThat saved a wretch like me\nI once was lost", theme, false);

        // 87 * 1.15 = 100.05, truncated by the theme's integer LineHeight.
        Assert.AreEqual(100f, spec.Elements[0].Bounds.Height, 0.001f);
        Check("theme-song-noautofit-em115", spec);
    });

    [TestMethod]
    public Task TitleLongCopyright() => OnUiThread(() =>
    {
        var spec = Title(Theme(), LongTitle, LongCopyright);

        Assert.AreEqual(3, spec.Elements.Count(e => ((TextLineElement)e).FontSize == 100), "title lines");
        Assert.AreEqual(3, spec.Elements.Count(e => ((TextLineElement)e).FontSize == 45), "non-blank copyright lines");
        Check("theme-title-long-copyright", spec);
    });

    [TestMethod]
    public Task TitleBottomWithCopyright() => OnUiThread(() =>
        Check("theme-title-bottom-copyright",
            Title(Theme(t => t.TitleVerticalAlignment = SlideVerticalAlignment.Bottom), LongTitle, LongCopyright)));

    [TestMethod]
    public Task TitleBottomWithoutCopyright() => OnUiThread(() =>
        Check("theme-title-bottom-nocopyright",
            Title(Theme(t => t.TitleVerticalAlignment = SlideVerticalAlignment.Bottom), LongTitle, null)));

    [TestMethod]
    public Task TitleTopRightCopyrightLeft() => OnUiThread(() =>
        Check("theme-title-top-right", Title(Theme(t =>
        {
            t.TitleVerticalAlignment = SlideVerticalAlignment.Top;
            t.TitleTextAlignment = SlideTextAlignment.Right;
            t.CopyrightTextAlignment = SlideTextAlignment.Left;
        }), "Come Thou Fount of Every Blessing", LongCopyright)));

    [TestMethod]
    public Task ScriptureTwoPages() => OnUiThread(() =>
    {
        var theme = Theme();
        // Verses 17-21: two full pages at 90. (The whole of 16-21 needs three.)
        var pages = ScriptureParagraphLayoutEngine.Paginate(John3[1..], "John 3:17-21", theme);

        Assert.AreEqual(2, pages.Count);
        Assert.AreEqual(90f, pages[0].FontSize);
        CheckScripture("theme-scripture-2pages", theme, pages);
    });

    [TestMethod]
    public Task ScriptureShrunk() => OnUiThread(() =>
    {
        var theme = Theme();
        // Verses 16-20 need a third page at 90, so today they shrink (to 88) to fit two.
        var pages = ScriptureParagraphLayoutEngine.Paginate(John3[..5], "John 3:16-20", theme);

        Assert.IsTrue(pages[0].FontSize < 90, "the reading must shrink for this case to mean anything");
        CheckScripture("theme-scripture-shrunk", theme, pages);
    });

    [TestMethod]
    public Task ScriptureLineHeight115Shadow() => OnUiThread(() =>
    {
        var theme = Theme(t =>
        {
            t.FontSize = 87;
            t.LineHeightEm = 1.15M;
            t.DropShadowOffsetX = 5;
            t.DropShadowOffsetY = 5;
            t.DropShadowBlurRadius = 8;
        });
        CheckScripture("theme-scripture-em115-shadow", theme,
            ScriptureParagraphLayoutEngine.Paginate(John3, "John 3:16-21", theme));
    });

    [TestMethod]
    public Task ScriptureLongHeader() => OnUiThread(() =>
    {
        var theme = Theme();
        var pages = ScriptureParagraphLayoutEngine.Paginate(John3, LongHeader, theme);

        Assert.AreEqual(1, pages[0].Lines.Count(l => l.IsHeader), "header lines, shrunk to fit");
        CheckScripture("theme-scripture-long-header", theme, pages);
    });

    private static Task OnUiThread(Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    private static BaseSlideTheme Theme(Action<BaseSlideTheme>? configure = null)
    {
        var theme = new BaseSlideTheme { FontFamilyAsText = "Arial", FontSize = 90, BackgroundColour = ArgbColor.Parse("#14213d") };
        configure?.Invoke(theme);
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static SlideRenderSpec Title(BaseSlideTheme theme, string title, string? copyright) =>
        SongTitleBuilder.Build(title, copyright, theme.ToSnapshot(), false);

    private static void CheckSong(string name, BaseSlideTheme theme, string text) =>
        Check(name, SongSlideSpecBuilder.Build(text, theme, false));

    private static void CheckScripture(string name, BaseSlideTheme theme, IReadOnlyList<ScriptureParagraphPage> pages)
    {
        for (var i = 0; i < pages.Count; i++)
            Check($"{name}-p{i + 1}", ScriptureParagraphSpecBuilder.Build(theme, pages[i].Lines, pages[i].FontSize));
    }

    private static string Dir([CallerFilePath] string p = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p)!, "..", "..", "..", "HandsLiftedApp.Rendering.Tests", "Golden"));

    private static string Dump(SlideRenderSpec spec)
    {
        var sb = new StringBuilder().AppendLine(spec.Background.ToString());
        foreach (var e in spec.Elements)
        {
            var b = e.Bounds;
            var (text, size) = e switch
            {
                TextLineElement t => (t.Text, t.FontSize.ToString("0.##", CultureInfo.InvariantCulture)),
                MultiRunTextLineElement m => (string.Concat(m.Runs.Select(r => r.Text)),
                    string.Join("/", m.Runs.Select(r => r.FontSize.ToString("0.##", CultureInfo.InvariantCulture)))),
                _ => (e.GetType().Name, ""),
            };
            sb.AppendLine(FormattableString.Invariant($"{b.Left:0.##},{b.Top:0.##},{b.Right:0.##},{b.Bottom:0.##} {size} {text}"));
            DumpStyle(sb, e);
        }
        return sb.ToString().ReplaceLineEndings("\n");
    }

    // Everything besides position, size and text that changes what SlideRenderer draws. The elements carry no alignment:
    // it shows in Bounds. The background's values are all in its record ToString().
    private static void DumpStyle(StringBuilder sb, RenderElement element)
    {
        switch (element)
        {
            case TextLineElement t:
                sb.AppendLine(Style(t.Color, t.Shadow, t.Typeface));
                break;
            case MultiRunTextLineElement m:
                sb.AppendLine(Style(m.Color, m.Shadow, m.Typeface));
                foreach (var r in m.Runs)
                    sb.AppendLine(FormattableString.Invariant($"    run [{r.Text}] size {r.FontSize:0.##} baseline {r.BaselineOffsetY:0.##}"));
                break;
            default:
                Assert.Fail($"Dump does not describe {element.GetType().Name}");
                break;
        }
    }

    private static string Style(SKColor colour, DropShadowSpec? shadow, SKTypeface typeface)
    {
        var shadowText = shadow == null
            ? "none"
            : FormattableString.Invariant($"{shadow.OffsetX:0.##},{shadow.OffsetY:0.##} blur {shadow.BlurRadius:0.##} {shadow.Color}");
        return FormattableString.Invariant(
            $"  colour {colour} shadow {shadowText} font {typeface.FamilyName} weight {typeface.FontWeight} width {typeface.FontWidth} {typeface.FontSlant}");
    }

    private static void Check(string name, SlideRenderSpec spec)
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(spec);
        GoldenImage.AssertMatches(name, bitmap);
        var path = Path.Combine(Dir(), name + ".txt");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDENS") == "1") { File.WriteAllText(path, Dump(spec)); return; }
        Assert.AreEqual(File.ReadAllText(path).ReplaceLineEndings("\n"), Dump(spec), name);
    }
}

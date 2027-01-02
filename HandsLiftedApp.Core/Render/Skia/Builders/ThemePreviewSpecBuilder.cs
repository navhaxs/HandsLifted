using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Render.Skia.Builders;

/// <summary>
/// Turns any theme into a sample slide (<see cref="SlideRenderSpec"/>) using the real projector spec builders, so a theme
/// thumbnail looks exactly like the slides the theme produces. Song and general themes show sample lyrics, scripture
/// themes show a sample verse. A live motion video can't appear in a thumbnail, so the background is always the theme's
/// colour/image.
/// </summary>
public static class ThemePreviewSpecBuilder
{
    public const string SampleLyrics =
        "Shine Jesus shine\nFill this land\nWith the Father's glory\nBlaze Spirit blaze\nSet our hearts on fire";

    public const string SampleTitle = "Shine Jesus Shine";

    public const string SampleCopyright = "Words and music by Graham Kendrick\n\u00a9 1987 Make Way Music";

    public const string SampleVerseText =
        "For God so loved the world, that he gave his only begotten Son, that whosoever believeth in him should not perish, but have everlasting life.";

    public const string SampleVerseHeader = "John 3:16";

    public static SlideRenderSpec Build(BaseSlideTheme? theme)
    {
        if (theme == null)
            return new SlideRenderSpec(new SolidBackground(SKColors.Black), Array.Empty<RenderElement>());

        return theme.Type == SlideThemeType.ScriptureTheme
            ? BuildScripture(theme)
            : BuildSong(theme);
    }

    /// <summary>One layout of the theme as a slide with sample text: the theme designer's preview.</summary>
    public static SlideRenderSpec Build(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        switch (kind)
        {
            case ThemeLayoutKind.SongTitle:
                return HandsLiftedApp.Rendering.Builders.SongTitleSlideSpecBuilder.Build(
                    SampleTitle, SampleCopyright, theme.ToSnapshot(), hasMotionBackground: false);
            case ThemeLayoutKind.FirstSlide:
            case ThemeLayoutKind.FollowingSlides:
                var pages = SampleReadingPages(theme);
                var page = pages[kind == ThemeLayoutKind.FirstSlide ? 0 : Math.Min(1, pages.Count - 1)];
                return ScriptureParagraphSpecBuilder.Build(theme, page.Lines, page.FontSize);
            default:
                return BuildSong(theme);
        }
    }

    private const string SampleReadingHeader = "John 3:16-18";

    private static readonly string[] SampleReading =
    {
        SampleVerseText,
        "For God sent not his Son into the world to condemn the world, but that the world through him might be saved.",
        "He that believeth on him is not condemned: but he that believeth not is condemned already.",
    };

    // A reading long enough to have a following slide, however much the theme fits on the first.
    private static List<ScriptureParagraphPage> SampleReadingPages(BaseSlideTheme theme)
    {
        for (var repeats = 1; ; repeats *= 2)
        {
            var verses = Enumerable.Range(0, repeats * SampleReading.Length)
                .Select(i => new ScriptureVerseRef(3, 16 + i, SampleReading[i % SampleReading.Length]))
                .ToList();
            var pages = ScriptureParagraphLayoutEngine.Paginate(verses, SampleReadingHeader, theme);
            if (pages.Count > 1 || repeats >= 8) return pages;
        }
    }

    // Both use the pure spec-builder overloads: a runtime slide instance would subscribe itself to the theme (a leak that
    // makes every later theme edit queue a full-size render per leaked slide) and queue renders of its own.
    private static SlideRenderSpec BuildSong(BaseSlideTheme theme) =>
        SongSlideSpecBuilder.Build(SampleLyrics, theme, hasMotionBackground: false);

    private static SlideRenderSpec BuildScripture(BaseSlideTheme theme)
    {
        var verses = new List<ScriptureVerseRef> { new(3, 16, SampleVerseText) };
        var pages = ScriptureParagraphLayoutEngine.Paginate(verses, SampleVerseHeader, theme);

        return pages.Count > 0
            ? ScriptureParagraphSpecBuilder.Build(theme, pages[0].Lines, pages[0].FontSize)
            : ScriptureParagraphSpecBuilder.Build(theme, Array.Empty<ScriptureParagraphLine>(), null);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Rendering.Builders;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    public readonly record struct ScriptureParagraphPage(IReadOnlyList<ScriptureParagraphLine> Lines, float FontSize);

    public static class ScriptureParagraphLayoutEngine
    {
        // The geometry is shared with the spec builder, which lives in the UI-free rendering library.
        public const int CanvasWidth = ScriptureLayoutConstants.CanvasWidth;
        public const int CanvasHeight = ScriptureLayoutConstants.CanvasHeight;
        public const float HorizontalMargin = ScriptureLayoutConstants.HorizontalMargin;
        public const float VerticalMargin = ScriptureLayoutConstants.VerticalMargin;
        public const float HeaderFontSizeRatio = ScriptureLayoutConstants.HeaderFontSizeRatio;
        public const float SuperscriptFontSizeRatio = ScriptureLayoutConstants.SuperscriptFontSizeRatio;
        public const float SuperscriptBaselineOffsetRatio = ScriptureLayoutConstants.SuperscriptBaselineOffsetRatio;
        public const float HeaderSpacingBelow = ScriptureLayoutConstants.HeaderSpacingBelow;
        private const float ShrinkStep = 2f;

        // Paginates at the theme's own font size. The only exception: if that leaves a reading a
        // few lines over, step the size down (never below FontSize * (1 - ScriptureMaxShrinkRatio))
        // looking for a size that needs fewer pages, so the tail isn't stranded alone on a
        // near-empty slide. A reading that is much too long for one slide never shrinks beyond
        // the tolerance - it splits across slides at (almost) the configured size. The song-lyric
        // autofit settings (AutofitEnabled/AutofitMinFontSizeRatio) are deliberately ignored.
        public static List<ScriptureParagraphPage> Paginate(
            IReadOnlyList<ScriptureVerseRef> verses, string headerText, BaseSlideTheme theme) =>
            Paginate(verses, headerText, theme.ToSnapshot(), (float)theme.ScriptureMaxShrinkRatio);

        public static List<ScriptureParagraphPage> Paginate(
            IReadOnlyList<ScriptureVerseRef> verses, string headerText, ThemeSnapshot theme, float maxShrinkRatio)
        {
            var bestPages = PaginateAtFontSize(verses, headerText, theme, theme.FontSize);

            float maxShrink = Math.Clamp(maxShrinkRatio, 0f, 1f);
            if (maxShrink <= 0f)
                return bestPages;

            float floor = theme.FontSize * (1f - maxShrink);
            for (float candidate = theme.FontSize - ShrinkStep; candidate >= floor && bestPages.Count > 1; candidate -= ShrinkStep)
            {
                var candidatePages = PaginateAtFontSize(verses, headerText, theme, candidate);
                if (candidatePages.Count < bestPages.Count)
                    bestPages = candidatePages;
            }

            return bestPages;
        }

        // Page 1 fills the First slide layout's body box (the Following one when there is no header), every later page
        // the Following layout's, each wrapped at its own box's width and font.
        private static List<ScriptureParagraphPage> PaginateAtFontSize(
            IReadOnlyList<ScriptureVerseRef> verses, string headerText, ThemeSnapshot theme, float bodyFontSize)
        {
            bool hasHeader = !string.IsNullOrWhiteSpace(headerText);

            var firstLayout = ScripturePageLayout.For(theme, hasHeader, bodyFontSize);
            using var first = new BodyBox(firstLayout);
            using var following = new BodyBox(ScripturePageLayout.For(theme, hasHeader: false, bodyFontSize));

            var currentPageLines = new List<ScriptureParagraphLine>();
            if (firstLayout.Header != null)
            {
                // The header has its own box, so its lines take no room from the body's.
                var (_, headerLines) = ScriptureHeaderFit.Fit(headerText, firstLayout.Header, firstLayout.Scale);
                currentPageLines.AddRange(headerLines.Select(HeaderLine));
            }

            var bodyUnits = TokenizeVerses(verses);
            var pages = new List<ScriptureParagraphPage>();
            var box = first;
            float heightUsed = 0f;
            bool hasBodyLine = false;

            for (int next = 0; next < bodyUnits.Count;)
            {
                int start = next;
                var line = NextLine(bodyUnits, ref next, box);

                if (hasBodyLine && heightUsed + box.LineHeight > box.MaxHeight + 0.5f)
                {
                    next = start; // wrap it again at the next page's width
                    pages.Add(new ScriptureParagraphPage(currentPageLines, bodyFontSize));
                    currentPageLines = new List<ScriptureParagraphLine>();
                    heightUsed = 0f;
                    hasBodyLine = false;
                    box = following;
                    continue;
                }

                currentPageLines.Add(line);
                heightUsed += box.LineHeight;
                hasBodyLine = true;
            }

            pages.Add(new ScriptureParagraphPage(currentPageLines, bodyFontSize));
            return pages;
        }

        /// <summary>A body box at the page's shrink, with the paints that measure its text.</summary>
        private sealed class BodyBox : IDisposable
        {
            private readonly SKTypeface _typeface;
            private readonly SKFont _bodyFont;
            private readonly SKFont _superscriptFont;

            public BodyBox(ScripturePageLayout page)
            {
                var box = page.Body;
                float size = page.Size(box);
                _typeface = RenderServices.Fonts.Get(box.Style.FontFamily, box.Style.FontWeight, box.Style.Italic);
                _bodyFont = new SKFont(_typeface, size);
                _superscriptFont = new SKFont(_typeface, size * SuperscriptFontSizeRatio);
                Body = new SKPaint(_bodyFont);
                Superscript = new SKPaint(_superscriptFont);
                Width = box.Rect.Width;
                MaxHeight = box.Rect.Height;
                LineHeight = size * box.LineHeightEm;
            }

            public SKPaint Body { get; }
            public SKPaint Superscript { get; }
            public float Width { get; }
            public float MaxHeight { get; }
            public float LineHeight { get; }

            public void Dispose()
            {
                Body.Dispose();
                Superscript.Dispose();
                _bodyFont.Dispose();
                _superscriptFont.Dispose();
                _typeface.Dispose();
            }
        }

        // One run per word, with each space as its own run.
        private static ScriptureParagraphLine HeaderLine(string text)
        {
            var runs = new List<ScriptureParagraphRun>();
            foreach (var word in text.Split(' '))
            {
                if (runs.Count > 0) runs.Add(new ScriptureParagraphRun(" ", IsSuperscript: false));
                runs.Add(new ScriptureParagraphRun(word, IsSuperscript: false));
            }

            return new ScriptureParagraphLine(runs, IsHeader: true);
        }

        // A "unit" is one or two runs that must never be split across a line wrap:
        // a plain word is a 1-run unit; a verse's superscript marker + its first word
        // is a 2-run unit, so the marker can never end up orphaned alone at the end of
        // a line with its word pushed to the next line.
        private readonly record struct WrapUnit(IReadOnlyList<ScriptureParagraphRun> Runs);

        private static List<WrapUnit> TokenizeVerses(IReadOnlyList<ScriptureVerseRef> verses)
        {
            var units = new List<WrapUnit>();
            int? previousChapter = null;

            foreach (var v in verses)
            {
                string marker = previousChapter.HasValue && previousChapter.Value != v.Chapter
                    ? $"{v.Chapter}:{v.Verse}"
                    : $"{v.Verse}";
                previousChapter = v.Chapter;

                var words = v.Text.Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0)
                {
                    units.Add(new WrapUnit(new[] { new ScriptureParagraphRun(marker, IsSuperscript: true) }));
                    continue;
                }

                units.Add(new WrapUnit(new[]
                {
                    new ScriptureParagraphRun(marker, IsSuperscript: true),
                    new ScriptureParagraphRun(words[0], IsSuperscript: false)
                }));

                for (int w = 1; w < words.Length; w++)
                    units.Add(new WrapUnit(new[] { new ScriptureParagraphRun(words[w], IsSuperscript: false) }));
            }

            return units;
        }

        // Takes units from next onwards until the box's width is full (always at least one).
        private static ScriptureParagraphLine NextLine(List<WrapUnit> units, ref int next, BodyBox box)
        {
            var runs = new List<ScriptureParagraphRun>();
            float width = 0f;

            for (; next < units.Count; next++)
            {
                var runsToAdd = runs.Count == 0 ? units[next].Runs : PrependSpace(units[next].Runs);
                float unitWidth = MeasureRuns(runsToAdd, box.Body, box.Superscript);
                if (runs.Count > 0 && width + unitWidth > box.Width)
                    break;

                runs.AddRange(runsToAdd);
                width += unitWidth;
            }

            return new ScriptureParagraphLine(runs, IsHeader: false);
        }

        // Inter-unit spacing is its own standalone (non-superscript) run rather than being
        // fused onto whichever run happens to be first in the unit. Fusing it in would corrupt
        // a verse marker's Text (e.g. "2:1" becoming " 2:1") whenever the marker+word unit isn't
        // the very first unit on a wrapped line -- the normal, common case. Keeping the space as
        // its own run means every marker/word run's Text always matches its token exactly, while
        // the space still travels atomically with the rest of the unit (same AddRange batch), so
        // it can never itself be split from its unit or end up as an orphaned trailing run.
        private static IReadOnlyList<ScriptureParagraphRun> PrependSpace(IReadOnlyList<ScriptureParagraphRun> runs)
        {
            var copy = new List<ScriptureParagraphRun>(runs.Count + 1)
            {
                new ScriptureParagraphRun(" ", IsSuperscript: false)
            };
            copy.AddRange(runs);
            return copy;
        }

        private static float MeasureRuns(IReadOnlyList<ScriptureParagraphRun> runs, SKPaint bodyPaint, SKPaint superscriptPaint)
        {
            float total = 0f;
            foreach (var run in runs)
                total += (run.IsSuperscript ? superscriptPaint : bodyPaint).MeasureText(run.Text);
            return total;
        }
    }
}

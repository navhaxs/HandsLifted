using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Builders;
using SkiaSharp;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>Whether a box's text fits, and where to break it when it does not. Measures with the drawing code.</summary>
public static class ReflowFit
{
    private const float ShrunkBelow = 0.75f;
    private const int MaxPasses = 50;
    private const string ClauseEnds = ",;:—–";
    private static readonly char[] Cut = { ' ', '\t', '\n' };
    private static readonly Regex Gap = new(@"[ \t\n]+", RegexOptions.Compiled);

    private static readonly Regex LeadingBlank = new(@"^([ \t]*\n)+", RegexOptions.Compiled);
    private static readonly Regex BlankRun = new(@"\n([ \t]*\n){2,}", RegexOptions.Compiled);

    // best last, so the ranks compare
    private enum Break { Word, Clause, Line, Sentence, Blank }

    private static TextElementSnapshot Snapshot(TextElement box, string text) =>
        box.ToSnapshot() with { Text = text, LineHeight = (int)(box.FontSize * box.LineHeightEm) };

    /// <summary>What to flag a box holding <paramref name="text"/> with, or null if it is fine.</summary>
    public static string? Warning(TextElement box, string text)
    {
        var el = Snapshot(box, SlideReflow.Normalize(text));
        if (string.IsNullOrWhiteSpace(el.Text)) return null;

        using var font = CustomSlideTextLayout.CreateFont(el);
        try
        {
            var lines = CustomSlideTextLayout.Layout(el, font);
            if (TooTall(el, font, lines.Count) || lines.Any(l => l.Width > el.Width + 0.5f))
                return "Text doesn't fit";
            return font.Size < el.FontSize * ShrunkBelow
                ? $"Shrunk to {(int)Math.Round(100 * font.Size / el.FontSize)}%"
                : null;
        }
        finally
        {
            font.Typeface?.Dispose();
        }
    }

    private static bool TooTall(TextElementSnapshot el, SKFont font, int lines) =>
        lines * CustomSlideTextLayout.LineHeightAt(el, font.Size) > el.Height + 0.5f;

    /// <summary>
    /// The texts of a run of slides (\n line breaks), split again into slide-sized pieces. Only spaces, tabs and
    /// line breaks differ from what went in. Texts without any words come back as they are, as does a slide that is
    /// neither joined nor split and fits.
    /// </summary>
    public static IReadOnlyList<string> Pages(TextElement box, IReadOnlyList<string> texts)
    {
        if (texts.All(string.IsNullOrWhiteSpace)) return texts;

        // at the set size: autofit off for the measuring
        var el = Snapshot(box, "") with { AutofitMinRatio = 0 };
        var autofit = box.AutofitEnabled;
        using var font = CustomSlideTextLayout.CreateFont(el);
        try
        {
            string Prepare(string s) => autofit ? BreakWideLines(s, el.Width, font) : s;

            // whether Prepare(s) fits
            bool Fits(string s)
            {
                if (!autofit) return !TooTall(el, font, CustomSlideTextLayout.Layout(el with { Text = s }, font).Count);

                // Line by line, stopping at the first one too many: breaking the whole of a very long text for every
                // page took seconds. Every line counts, also one of nothing but spaces, as autofit counts them.
                var lines = 0;
                foreach (var _ in s.Split('\n').SelectMany(line => BreakWideLine(line, el.Width, font)))
                    if (TooTall(el, font, ++lines))
                        return false;
                return true;
            }

            if (!Fits("x")) return texts;                                  // not even one line
            // Whether a slide can keep its text as it is. The drawing code wraps on spaces only, so tabs can stay only
            // where nothing is flagged; text that is joined or split gets spaces for them.
            bool AsItIs(string s) => Fits(s) && (!s.Contains('\t') || Warning(box, s) == null);

            if (texts.Count == 1 && AsItIs(texts[0]))
                return new[] { Prepare(texts[0]) };                        // untouched unless a line is too wide

            // one text, remembering where the slides were. A break between slides reads as one blank line, so a wider
            // gap inside a slide cannot be worth more than one.
            var joined = "";
            var seams = new SortedSet<int>();
            // each slide's text as it was, by where its words start and end in joined
            var originals = new Dictionary<(int, int), string>();
            int WordsFrom(int at)
            {
                while (at < joined.Length && Cut.Contains(joined[at])) at++;
                return at;
            }

            foreach (var original in texts)
            {
                // indentation stays; blank lines at the edges go
                var part = LeadingBlank.Replace(BlankRun.Replace(original.Replace('\t', ' '), "\n\n"), "").TrimEnd(Cut);
                if (part.Length == 0) continue;

                if (joined.Length > 0)
                {
                    seams.Add(joined.Length);
                    joined += "\n";
                }

                var at = joined.Length;
                joined += part;
                originals[(WordsFrom(at), joined.Length)] = original;
            }

            // the slide text for joined[from..to]: a slide's own, edges and all, where that is what it is
            string Page(int from, int to) =>
                Prepare(originals.TryGetValue((WordsFrom(from), to), out var original) && AsItIs(original)
                    ? original
                    : joined[from..to]);

            // Where the slides break: to begin with where they do now, then where the last pass put them. A break
            // between slides ranks with a blank line and is measured as one, so the next Fit sees what this one saw.
            // Only the positions are carried over; the text is not, so a pass never loses a blank line of yours.
            var gaps = Gap.Matches(joined);
            for (var pass = 1; ; pass++)
            {
                var pages = new List<string>();
                var found = new SortedSet<int>();

                // joined[from..to], as it measures with the slide breaks inside it
                bool FitsOnOne(int from, int to)
                {
                    var part = joined[from..to];
                    // from the end, so that the earlier places stay where they are
                    foreach (var gap in gaps.Reverse().Where(g => g.Index > from && g.Index < to && seams.Contains(g.Index)))
                        if (gap.Value.Count(c => c == '\n') < 2)
                            part = part.Remove(gap.Index - from, gap.Length).Insert(gap.Index - from, "\n\n");
                    return Fits(part);
                }

                var start = 0;
                while (start < joined.Length)
                {
                    if (FitsOnOne(start, joined.Length))
                    {
                        pages.Add(Page(start, joined.Length));
                        break;
                    }

                    (int At, int Length, Break Rank)? best = null;
                    // not one before any word: indentation at the very start is not a place to break
                    foreach (var gap in gaps.Where(g => g.Index > start))
                    {
                        var fits = FitsOnOne(start, gap.Index);
                        // the first gap is taken even if too much, so that every page moves on
                        if (!fits && best != null) break;
                        var rank = seams.Contains(gap.Index) ? Break.Blank : RankOf(joined, gap);
                        if (best == null || rank >= best.Value.Rank) best = (gap.Index, gap.Length, rank);
                        if (!fits) break;
                    }

                    if (best == null)
                    {
                        pages.Add(Page(start, joined.Length));
                        break;
                    }

                    pages.Add(Page(start, start + joined[start..best.Value.At].TrimEnd(Cut).Length));
                    found.Add(best.Value.At);
                    start = best.Value.At + best.Value.Length;
                }

                // A changed set of breaks can make room: two slides joined leave more of it, as their break no longer
                // counts. This ends: every page of a pass fits, so no break of the next one is earlier. The limit is only
                // so that a case that argument misses cannot hang the window.
                if (found.SetEquals(seams) || pass == MaxPasses) return pages;
                seams = found;
            }
        }
        finally
        {
            font.Typeface?.Dispose();
        }
    }

    /// <summary>Re-splits the text of one slide, adding copies of it below. Returns how many slides changed or were
    /// added. One undo step.</summary>
    public static int SplitToFit(MediaGroupItem group, int index)
    {
        if (SlideReflow.MainBox(group.Items[index]) == null) return 0;

        using (GroupSlideEdits.BeginTransaction(group, "Split to Fit"))
            return Write(group, index, 1);
    }

    /// <summary>
    /// Re-splits every run of slides that differ only in their main text. Returns how many slides changed, were added
    /// or were removed. One undo step, none if 0.
    /// </summary>
    public static int FitAll(MediaGroupItem group)
    {
        var runs = new List<(int Start, int Count)>();
        (SlideSnapshot Look, int Main, bool Hidden)? previous = null;
        for (var i = 0; i < group.Items.Count; i++)
        {
            var look = LookOf(group.Items[i]);
            // the tuples compare by value, the looks by what the slides hold
            if (look != null && Equals(look, previous))
                runs[^1] = (runs[^1].Start, runs[^1].Count + 1);
            else if (look != null)
                runs.Add((i, 1));
            previous = look;
        }

        var changed = 0;
        using (GroupSlideEdits.BeginTransaction(group, "Fit"))
            // from the end, so the earlier runs keep their places
            for (var r = runs.Count - 1; r >= 0; r--)
                changed += Write(group, runs[r].Start, runs[r].Count);
        return changed;
    }

    // what two slides must share to be one run; null for a wall
    private static (SlideSnapshot Look, int Main, bool Hidden)? LookOf(MediaGroupItem.GroupItem item)
    {
        var box = SlideReflow.MainBox(item);
        if (box == null || string.IsNullOrWhiteSpace(box.Text)) return null;

        var slide = ((MediaGroupItem.SlideItem)item).SlideData;
        var main = slide.SlideElements.IndexOf(box);
        var copy = new CustomSlide();
        SlideSnapshot.Of(slide).WriteTo(copy);
        ((TextElement)copy.SlideElements[main]).Text = "";
        foreach (var element in copy.SlideElements)
        {
            element.FromTheme = false;
            if (element is not TextElement text) continue;

            // 1.20 and 1.2 are one number but not the same text, which the snapshots compare. Set through another
            // value: to the property they are equal.
            var (height, ratio) = (text.LineHeightEm, text.AutofitMinFontSizeRatio);
            (text.LineHeightEm, text.AutofitMinFontSizeRatio) = (0, 0);
            (text.LineHeightEm, text.AutofitMinFontSizeRatio) = (Plain(height), Plain(ratio));
        }

        return (SlideSnapshot.Of(copy), main, item.IsHidden);
    }

    // without trailing zeros
    private static decimal Plain(decimal d) => d / 1.0000000000000000000000000000m;

    // Puts the run's text, re-split, back into it: slides are rewritten, then copies added or spares removed.
    private static int Write(MediaGroupItem group, int start, int count)
    {
        var box = SlideReflow.MainBox(group.Items[start])!;
        var texts = Enumerable.Range(start, count)
            .Select(i => SlideReflow.Normalize(SlideReflow.MainBox(group.Items[i])!.Text)).ToList();
        var pages = Pages(box, texts);

        var changed = 0;
        for (var i = 0; i < Math.Min(count, pages.Count); i++)
            if (SlideReflow.SetText(group, start + i, pages[i]))
                changed++;

        for (var i = count; i < pages.Count; i++, changed++)
            GroupSlideEdits.Insert(group, start + i,
                SlideReflow.CopyWithText((MediaGroupItem.SlideItem)group.Items[start + i - 1], pages[i]),
                "Fit", regenerate: false);

        for (var i = count - 1; i >= pages.Count; i--, changed++)
            GroupSlideEdits.RemoveAt(group, start + i, "Fit", regenerate: false);

        return changed;
    }

    private static Break RankOf(string text, Match gap)
    {
        var newlines = gap.Value.Count(c => c == '\n');
        if (newlines > 1) return Break.Blank;

        var before = text[..gap.Index].TrimEnd('"', '\'', ')', ']', '”', '’');
        var last = before.Length > 0 ? before[^1] : ' ';
        if (".!?…".Contains(last)) return Break.Sentence;
        if (newlines == 1) return Break.Line;
        return ClauseEnds.Contains(last) ? Break.Clause : Break.Word;
    }

    // Autofit shrinks before it wraps, so a long typed line would stay small: wrap it here.
    private static string BreakWideLines(string text, int width, SKFont font) =>
        string.Join("\n", text.Split('\n').SelectMany(line => BreakWideLine(line, width, font)));

    // At the last clause that fits, else the last word. The spaces at a break go, as autofit would measure them. A
    // word wider than the box stays on a line of its own.
    private static IEnumerable<string> BreakWideLine(string line, int width, SKFont font)
    {
        while (font.MeasureText(line) > width)
        {
            line = line.TrimEnd(' ');           // or an over-wide last word would be "broken" before nothing
            int space = -1, clause = -1, cut = -1;
            for (var i = 1; i <= line.Length; i++)
            {
                if (i < line.Length && line[i] != ' ') continue;

                if (space >= 0 && font.MeasureText(line[..i].TrimEnd(' ')) > width)
                {
                    cut = clause >= 0 ? clause : space;
                    break;
                }

                if (i < line.Length && line[i - 1] != ' ')
                {
                    space = i;
                    if (ClauseEnds.Contains(line[i - 1])) clause = i;
                }
            }

            if (cut < 0)
            {
                yield return line;
                yield break;
            }

            yield return line[..cut].TrimEnd(' ');
            line = line[cut..].TrimStart(' ');
        }

        yield return line;
    }
}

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
    private const string ClauseEnds = ",;:—–";
    private static readonly char[] Cut = { ' ', '\t', '\n' };
    private static readonly Regex Gap = new(@"[ \t\n]+", RegexOptions.Compiled);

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
    /// The texts of a run of slides (\n line breaks), split again into slide-sized pieces in one pass. Only spaces and
    /// line breaks differ from what went in. Texts without any words come back as they are.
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

            bool Fits(string s)
            {
                var lines = CustomSlideTextLayout.Layout(el with { Text = s }, font).Count;
                // autofit also counts a line of nothing but spaces, which the layout leaves out
                if (autofit) lines = Math.Max(lines, s.Count(c => c == '\n') + 1);
                return !TooTall(el, font, lines);
            }

            if (!Fits("x")) return texts;                                  // not even one line
            if (texts.Count == 1 && Fits(Prepare(texts[0])))
                return new[] { Prepare(texts[0]) };                        // untouched unless a line is too wide

            // one text, remembering where the slides were
            var joined = "";
            var seams = new HashSet<int>();
            foreach (var part in texts.Select(t => t.Trim(Cut)).Where(t => t.Length > 0))
            {
                if (joined.Length > 0)
                {
                    seams.Add(joined.Length);
                    joined += "\n";
                }

                joined += part;
            }

            var pages = new List<string>();
            var start = 0;
            while (start < joined.Length)
            {
                var rest = Prepare(joined[start..]);
                if (Fits(rest))
                {
                    pages.Add(rest);
                    break;
                }

                (int At, int Length, Break Rank)? best = null;
                foreach (Match gap in Gap.Matches(joined, start))
                {
                    var fits = Fits(Prepare(joined[start..gap.Index]));
                    // the first gap is taken even if too much, so that every pass moves on
                    if (!fits && best != null) break;
                    var rank = seams.Contains(gap.Index) ? Break.Blank : RankOf(joined, gap);
                    if (best == null || rank >= best.Value.Rank) best = (gap.Index, gap.Length, rank);
                    if (!fits) break;
                }

                if (best == null)
                {
                    pages.Add(rest);
                    break;
                }

                pages.Add(Prepare(joined[start..best.Value.At].TrimEnd(Cut)));
                start = best.Value.At + best.Value.Length;
            }

            return pages;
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
            return Write(group, index, 1, Pages);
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
                changed += Write(group, runs[r].Start, runs[r].Count, SettledPages);
        return changed;
    }

    // Pages, applied to its own result until nothing moves, so that a second Fit finds nothing to do. One pass is not
    // enough: a slide break does not remember the blank line or sentence end that made it, and a short slide after
    // such a break can then join the one above. This ends: every slide of a pass fits, so the next pass breaks no
    // earlier than it did.
    private static IReadOnlyList<string> SettledPages(TextElement box, IReadOnlyList<string> texts)
    {
        var pages = Pages(box, texts);
        while (true)
        {
            var again = Pages(box, pages);
            if (again.SequenceEqual(pages)) return pages;
            pages = again;
        }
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
        foreach (var element in copy.SlideElements) element.FromTheme = false;
        return (SlideSnapshot.Of(copy), main, item.IsHidden);
    }

    // Puts the run's text, split by `split`, back into it: slides are rewritten, then copies added or spares removed.
    private static int Write(MediaGroupItem group, int start, int count,
        Func<TextElement, IReadOnlyList<string>, IReadOnlyList<string>> split)
    {
        var box = SlideReflow.MainBox(group.Items[start])!;
        var texts = Enumerable.Range(start, count)
            .Select(i => SlideReflow.Normalize(SlideReflow.MainBox(group.Items[i])!.Text)).ToList();
        var pages = split(box, texts);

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

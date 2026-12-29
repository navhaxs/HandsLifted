using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>What the lower third says.</summary>
public abstract record LowerThirdContent;

/// <summary>The lines of a song slide.</summary>
public sealed record LowerThirdLyrics(string Text) : LowerThirdContent;

/// <summary>A song title slide: title with the copyright line under it.</summary>
public sealed record LowerThirdSongTitle(string Title, string Copyright) : LowerThirdContent;

/// <summary>
/// <see cref="LowerThirdContent"/> measured and positioned for a 1920x1080 frame. Immutable, so it can be built where
/// the slide changes and drawn on the NDI render thread. Its typefaces are shared by every frame drawn from it and are
/// left to the GC: a frame may still be drawing when the layout is replaced.
/// </summary>
/// <remarks>
/// Text is placed glyph by glyph without shaping: scripts that need it (Arabic, Indic) are not joined correctly.
/// </remarks>
public sealed class LowerThirdLayout
{
    internal const int FrameWidth = 1920;
    internal const int FrameHeight = 1080;
    internal const int StripTop = 771; // 5/7 of the frame: the strip is the lower of rows 5* and 2*

    private const int TextTop = StripTop + 38;
    private const string Family = "Arial";

    internal sealed record Run(string Text, SKTypeface Typeface, float Size, float X, float Baseline);

    /// <summary>Positions relative to the text block, before <see cref="Scale"/> and <see cref="Origin"/>.</summary>
    internal IReadOnlyList<Run> Runs { get; }

    internal float Scale { get; }
    internal SKPoint Origin { get; }

    private LowerThirdLayout(IReadOnlyList<Run> runs, float width, float height)
    {
        Runs = runs;
        // Shrunk to fit the space under the strip's top edge, never enlarged, and centred in it.
        const int availableHeight = FrameHeight - TextTop;
        Scale = Math.Min(1f, Math.Min(FrameWidth / Math.Max(1f, width), availableHeight / Math.Max(1f, height)));
        Origin = new SKPoint((FrameWidth - width * Scale) / 2f, TextTop + (availableHeight - height * Scale) / 2f);
    }

    public static LowerThirdLayout Create(LowerThirdContent content)
    {
        var block = new Block();
        switch (content)
        {
            case LowerThirdLyrics lyrics:
                block.Add(lyrics.Text, 49, 700, wrapWidth: null);
                return block.Build(marginX: 0, marginTop: 30, marginBottom: 40);

            case LowerThirdSongTitle song:
                block.Add(song.Title, 60, 700, wrapWidth: null);
                block.Add(song.Copyright, 34, 400, wrapWidth: FrameWidth);
                return block.Build(marginX: 30, marginTop: 30, marginBottom: 30);

            default:
                throw new ArgumentOutOfRangeException(nameof(content), content, "Unknown lower third content");
        }
    }

    /// <summary>Lines of text stacked downwards, each centred.</summary>
    private sealed class Block
    {
        private readonly List<(List<Segment> Segments, float Size, float Width, float Baseline)> _lines = new();
        private readonly Dictionary<(int Weight, string Face), SKTypeface> _fallbacks = new();
        private float _height;

        private sealed record Segment(string Text, SKTypeface Typeface, float Width);

        public void Add(string? text, float size, int weight, float? wrapWidth)
        {
            var primary = RenderServices.Fonts.Get(Family, weight, italic: false);
            var top = _height;
            var height = 0f;

            foreach (var paragraph in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                foreach (var line in Wrap(paragraph, primary, size, weight, wrapWidth))
                {
                    var segments = Segments(line.TrimEnd(), primary, size, weight);
                    var (ascent, lineHeight) = Metrics(segments, primary, size);
                    _lines.Add((segments, size, segments.Sum(s => s.Width), top + height - ascent));
                    height += lineHeight;
                }
            }

            _height = top + MathF.Ceiling(height);
        }

        // A line is as tall as the tallest face used on it (a fallback face is often taller than the preferred one).
        private static (float Ascent, float Height) Metrics(List<Segment> segments, SKTypeface primary, float size)
        {
            float ascent = 0, descent = 0, leading = 0;
            var faces = segments.Count == 0 ? new[] { primary } : segments.Select(s => s.Typeface).Distinct();
            foreach (var face in faces)
            {
                using var font = new SKFont(face, size);
                font.GetFontMetrics(out var metrics);
                ascent = Math.Min(ascent, metrics.Ascent); // negative: above the baseline
                descent = Math.Max(descent, metrics.Descent);
                leading = Math.Max(leading, metrics.Leading);
            }

            return (ascent, descent - ascent + leading);
        }

        public LowerThirdLayout Build(float marginX, float marginTop, float marginBottom)
        {
            var textWidth = MathF.Ceiling(_lines.Count == 0 ? 0 : _lines.Max(l => l.Width));
            var runs = new List<Run>();
            foreach (var (segments, size, width, baseline) in _lines)
            {
                var x = marginX + (textWidth - width) / 2f;
                foreach (var segment in segments)
                {
                    runs.Add(new Run(segment.Text, segment.Typeface, size, x, marginTop + baseline));
                    x += segment.Width;
                }
            }

            return new LowerThirdLayout(runs, textWidth + marginX * 2, marginTop + _height + marginBottom);
        }

        // Greedy wrap at spaces, and between any two CJK characters (those scripts have no spaces).
        private IEnumerable<string> Wrap(string paragraph, SKTypeface primary, float size, int weight, float? wrapWidth)
        {
            if (wrapWidth is not { } limit)
            {
                yield return paragraph;
                yield break;
            }

            var line = new StringBuilder();
            foreach (var word in BreakUnits(paragraph))
            {
                if (line.Length > 0 &&
                    Segments((line + word).TrimEnd(), primary, size, weight).Sum(s => s.Width) > limit)
                {
                    yield return line.ToString();
                    line.Clear();
                }

                line.Append(word);
            }

            yield return line.ToString();
        }

        private static IEnumerable<string> BreakUnits(string text)
        {
            var unit = new StringBuilder();
            foreach (var rune in text.EnumerateRunes())
            {
                var cjk = rune.Value is >= 0x2E80 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF;
                if (cjk && unit.Length > 0)
                {
                    yield return unit.ToString();
                    unit.Clear();
                }

                unit.Append(rune.ToString());
                if (cjk || rune.Value == ' ')
                {
                    yield return unit.ToString();
                    unit.Clear();
                }
            }

            if (unit.Length > 0)
                yield return unit.ToString();
        }

        // Splits a line where the face has to change because the preferred one has no glyph for a character.
        private List<Segment> Segments(string line, SKTypeface primary, float size, int weight)
        {
            var segments = new List<Segment>();
            var text = new StringBuilder();
            var face = primary;

            void Flush()
            {
                if (text.Length == 0) return;
                using var font = new SKFont(face, size) { Subpixel = true };
                var value = text.ToString();
                segments.Add(new Segment(value, face, font.MeasureText(value)));
                text.Clear();
            }

            foreach (var rune in line.EnumerateRunes())
            {
                // Marks, joiners and variation selectors stay with the character they modify.
                var modifier = Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;
                var wanted = modifier && text.Length > 0 ? face : FaceFor(rune, primary, weight);
                if (!ReferenceEquals(wanted, face))
                {
                    Flush();
                    face = wanted;
                }

                text.Append(rune.ToString());
            }

            Flush();
            return segments;
        }

        private SKTypeface FaceFor(Rune rune, SKTypeface primary, int weight)
        {
            if (Rune.IsWhiteSpace(rune) || primary.GetGlyph(rune.Value) != 0)
                return primary;

            foreach (var ((faceWeight, _), known) in _fallbacks)
                if (faceWeight == weight && known.GetGlyph(rune.Value) != 0)
                    return known;

            var match = RenderServices.Fonts.MatchCharacter(rune.Value, weight, italic: false);
            if (match == null)
                return primary;

            _fallbacks[(weight, match.FamilyName)] = match;
            return match;
        }
    }
}

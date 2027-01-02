using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>
/// The Reflow view's edits: the words of a slide block's main boxes and where its slides break. No UI. The group
/// must have an undo stack; each method that changes slides is one step on it.
/// </summary>
public static class SlideReflow
{
    private static readonly char[] Cut = { ' ', '\t', '\n' };

    public static TextElement? MainBox(CustomSlide slide) =>
        SlideThemeApplier.FindBody(slide, ThemeLayoutKind.Slide);

    public static TextElement? MainBox(MediaGroupItem.GroupItem item) =>
        item is MediaGroupItem.SlideItem s ? MainBox(s.SlideData) : null;

    public static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    public static bool SetText(MediaGroupItem group, int index, string text)
    {
        var slide = SlideAt(group, index).SlideData;
        var box = MainBox(slide);
        if (box == null || Normalize(box.Text) == Normalize(text)) return false;
        return Record(group, slide, s => MainBox(s)!.Text = Normalize(text), "Edit Text");
    }

    public static void Split(MediaGroupItem group, int index, int caret)
    {
        var item = SlideAt(group, index);
        var text = Normalize(MainBox(item.SlideData)!.Text);
        caret = Math.Clamp(caret, 0, text.Length);

        var copy = CopyWithText(item, text[caret..].TrimStart(Cut));
        using (GroupSlideEdits.BeginTransaction(group, "Split Slide"))
        {
            SetText(group, index, text[..caret].TrimEnd(Cut));
            GroupSlideEdits.Insert(group, index + 1, copy, "Split Slide", regenerate: false);
        }
    }

    public static int Merge(MediaGroupItem group, int upper)
    {
        var above = Normalize(MainBox(group.Items[upper])!.Text);
        var below = Normalize(MainBox(group.Items[upper + 1])!.Text);
        var glue = above.Length > 0 && below.Length > 0 ? "\n" : "";

        using (GroupSlideEdits.BeginTransaction(group, "Merge Slides"))
        {
            SetText(group, upper, above + glue + below);
            GroupSlideEdits.RemoveAt(group, upper + 1, "Merge Slides", regenerate: false);
        }

        return above.Length + glue.Length;
    }

    /// <summary>
    /// What to ask before joining <c>upper + 1</c> into <paramref name="upper"/>, or null if nothing is lost and no
    /// words change between shown and hidden. The joined slide keeps the upper one's hidden flag.
    /// </summary>
    public static string? MergeWarning(MediaGroupItem group, int upper)
    {
        var above = SlideAt(group, upper);
        var below = SlideAt(group, upper + 1);
        var warnings = new List<string>();

        var lost = WouldLose(above.SlideData, below.SlideData);
        if (lost.Count > 0) warnings.Add($"Merging these slides removes {string.Join(", ", lost)}.");

        if (above.IsHidden != below.IsHidden && !string.IsNullOrWhiteSpace(MainBox(below.SlideData)!.Text))
            warnings.Add(above.IsHidden
                ? "The joined slide stays hidden, so the words from the lower slide will no longer be shown " +
                  "when presenting."
                : "The lower slide is hidden but the joined slide is not, so its words will be shown " +
                  "when presenting.");

        return warnings.Count > 0 ? string.Join(" ", warnings) : null;
    }

    public static IReadOnlyList<string> WouldLose(CustomSlide survivor, CustomSlide removed)
    {
        var lost = new List<string>();

        var pictures = survivor.SlideElements.OfType<ImageElement>().Select(i => i.FilePath).ToList();
        foreach (var image in removed.SlideElements.OfType<ImageElement>())
            if (!pictures.Remove(image.FilePath))
                lost.Add($"the picture \"{Path.GetFileName(image.FilePath)}\"");

        var kept = MainBox(survivor);
        var others = survivor.SlideElements.OfType<TextElement>().Where(t => !ReferenceEquals(t, kept)).ToList();
        var texts = others.Select(t => Normalize(t.Text)).ToList();
        var fills = others.Where(IsFilled).Select(Fill).ToList();
        var main = MainBox(removed);
        foreach (var box in removed.SlideElements.OfType<TextElement>())
        {
            if (ReferenceEquals(box, main)) continue;

            var text = Normalize(box.Text);
            if (string.IsNullOrWhiteSpace(text))
            {
                // no words, but a fill is still something to see (a decorative band)
                if (IsFilled(box) && !fills.Remove(Fill(box))) lost.Add("an empty filled box");
            }
            else if (!texts.Remove(text)) lost.Add($"the text box \"{text.Split('\n')[0]}\"");
        }

        var background = removed.BackgroundGraphicFilePath;
        if (!string.IsNullOrEmpty(background) && background != survivor.BackgroundGraphicFilePath)
            lost.Add($"the background picture \"{Path.GetFileName(background)}\"");

        return lost;
    }

    private static bool IsFilled(TextElement box) => box.BackgroundArgb.A > 0;

    private static (ArgbColor, int, int, int, int) Fill(TextElement box) =>
        (box.BackgroundArgb, box.X, box.Y, box.Width, box.Height);

    public static void AddBlankBelow(MediaGroupItem group, int index) =>
        GroupSlideEdits.Insert(group, index + 1, CopyWithText(SlideAt(group, index), ""), "Add Slide",
            regenerate: false);

    public static void AddTextBox(MediaGroupItem group, int index) =>
        Record(group, SlideAt(group, index).SlideData, s => s.SlideElements.Insert(0, BodyBox()), "Add Text");

    public static void AddSlide(MediaGroupItem group)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(BodyBox());
        GroupSlideEdits.Insert(group, group.Items.Count, new MediaGroupItem.SlideItem { SlideData = slide },
            "Add Slide", regenerate: false);
    }

    private static TextElement BodyBox() => new()
    {
        Role = TextRole.Body, Text = "", X = 50, Y = 80, Width = 1820, Height = 920,
        BackgroundArgb = ArgbColor.Transparent
    };

    private static MediaGroupItem.SlideItem SlideAt(MediaGroupItem group, int index) =>
        (MediaGroupItem.SlideItem)group.Items[index];

    internal static MediaGroupItem.SlideItem CopyWithText(MediaGroupItem.SlideItem source, string text)
    {
        var copy = (MediaGroupItem.SlideItem)source.Clone();
        MainBox(copy.SlideData)!.Text = text;
        return copy;
    }

    private static bool Record(MediaGroupItem group, CustomSlide slide, Action<CustomSlide> edit, string description)
    {
        var stack = GroupSlideEdits.UndoStackOf(group)
                    ?? throw new InvalidOperationException("Reflow needs a group with an undo stack");
        var action = SlideEditsAction.Run(new[] { slide }, edit, description, out _);
        if (action != null) stack.Record(action);
        return action != null;
    }
}

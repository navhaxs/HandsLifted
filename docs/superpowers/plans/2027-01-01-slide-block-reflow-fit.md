# Overflow Flags, Split to Fit and Fit Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Reflow view flags slides whose text is too much ("Text doesn't fit" / "Shrunk to N%"), can split one to fit, and can re-flow the whole block with "Fit".

**Architecture:** `ReflowFit` (Core, no UI) measures with `CustomSlideTextLayout`, the code that draws; splits text into slide-sized pieces; and writes them back as one undo step using `SlideReflow` and `GroupSlideEdits`. `ReflowRow` carries the flag, `ReflowView` the two buttons.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, ReactiveUI, SkiaSharp, MSTest

**Spec:** `docs/superpowers/specs/2027-01-01-slide-block-reflow-design.md`, "Too much text, and Fit" (stage 3 of 3). Stages 1 and 2 are done.

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shellouts.
- No changes to `HandsLiftedApp.Data` or any file format. The only change to `HandsLiftedApp.Rendering` is making one method public; golden images must not change (never run `UPDATE_GOLDENS=1`).
- `Items` is edited in place, never replaced.
- Fit never changes, adds or drops a word or a capital letter: only where lines and slides break.
- Measure with a line height of `(int)(FontSize * LineHeightEm)`. `TextElement.LineHeight` is filled in asynchronously and is stale or 0 on a new copy.
- Every new button is `Focusable="False"`. Every action writes unwritten typing first.
- `SLIDE_BLOCK_FOLLOW_UPS.md` lists known bugs. Do not fix them in this work.
- Never set or override `NUGET_PACKAGES`. Never write to `H:` or `D:`.
- Tests: `tools\test.ps1 -Project <Tests|UiTests|RenderingTests> -Filter <name>`, in the foreground with a timeout. No unfiltered `dotnet test`, no hand-written wait loops.
- Launch the app only through `tools\devtools.ps1` with its empty profile, with NDI off.
- Commit messages end with `Co-Authored-By: Claude Sonnet 5.6 <noreply@anthropic.com>`. Do not push.

## Choices this plan makes where the spec is silent

- **An existing slide break counts like a blank line** when Fit chooses where to break. So Fit keeps your breaks where it can, and running it twice changes nothing.
- **A slide with no words is a wall.** A deliberate blank slide is not removed as a spare.
- A box too short for even one line is left alone. A single word wider than its box cannot be fixed by breaking; it stays flagged.
- If Fit changes nothing but something is still flagged, it says "Some text still doesn't fit" and not "Everything already fits".
- Text without spaces (Chinese) has no break points and is not split.
- A full stop after an abbreviation ("St. Paul") counts as a sentence end.
- `FromTheme` is ignored when deciding whether two slides look the same.

---

### Task 1: Measuring and splitting text

**Files:**
- Modify: `HandsLiftedApp.Rendering/Builders/CustomSlideTextLayout.cs` (`LineHeightAt`: `private` -> `public`)
- Create: `HandsLiftedApp.Core/Models/Library/ReflowFit.cs`
- Test: `HandsLiftedApp.Tests/Models/ReflowFitTextTests.cs` (new)

**Produces:**

```csharp
public static string? ReflowFit.Warning(TextElement box, string text);          // null: fine
public static IReadOnlyList<string> ReflowFit.Pages(TextElement box, IReadOnlyList<string> texts);
    // the texts of a run of slides, re-split; texts are \n-normalised
```

- [ ] **Step 1: Write the tests.** The boxes are chosen so the results do not depend on the machine's font: 100 pt lines in a 400 high box hold exactly four; a box 10 wide puts every word on its own line.

```csharp
using System.Linq;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering.Builders;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class ReflowFitTextTests
{
    private static TextElement Box(int width = 100000, bool autofit = false) => new()
    {
        Width = width, Height = 400, FontSize = 100, LineHeightEm = 1,
        AutofitEnabled = autofit, AutofitMinFontSizeRatio = 0.5M
    };

    private static void Pages(TextElement box, string text, params string[] expected) =>
        CollectionAssert.AreEqual(expected, ReflowFit.Pages(box, new[] { text }).ToArray());

    [TestMethod]
    public Task Warning_SaysWhatIsWrong() => DispatcherTestThread.Run(() =>
    {
        Assert.IsNull(ReflowFit.Warning(Box(), "a\nb\nc\nd"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(), "a\nb\nc\nd\ne"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(width: 10), "word"), "wider than the box");
        Assert.IsNull(ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne"), "80% is fine");
        Assert.AreEqual("Shrunk to 64%", ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne\nf"));
        Assert.AreEqual("Text doesn't fit", ReflowFit.Warning(Box(autofit: true), "a\nb\nc\nd\ne\nf\ng\nh\ni"));
        Assert.IsNull(ReflowFit.Warning(Box(), ""));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task BreakPoints_AreTakenInOrderOfPreference() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(), "a\n\nb.\nc\nd", "a", "b.\nc\nd");                 // blank line
        Pages(Box(), "a\nb.\nc\nd\ne", "a\nb.", "c\nd\ne");             // sentence end over a later line end
        Pages(Box(), "a\nb\nc\nd\ne", "a\nb\nc\nd", "e");               // line end, as full as it goes
        Pages(Box(width: 10), "one two, three four five", "one two,", "three four five");   // clause
        Pages(Box(width: 10), "one two three four five six", "one two three four", "five six");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task TextThatFits_IsLeftExactlyAsItIs() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(), "  a  b \n", "  a  b \n");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ExistingBreaks_AreKeptWhereTheyCanBe() => DispatcherTestThread.Run(() =>
    {
        CollectionAssert.AreEqual(new[] { "a\nb", "c\nd\ne" },
            ReflowFit.Pages(Box(), new[] { "a\nb", "c\nd\ne" }).ToArray());
        CollectionAssert.AreEqual(new[] { "a\nb\nc" }, ReflowFit.Pages(Box(), new[] { "a\nb", "c" }).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Autofit_LongLinesAreBroken_AtClausesFirst() => DispatcherTestThread.Run(() =>
    {
        Pages(Box(width: 10, autofit: true), "one two three", "one\ntwo\nthree");

        var box = Box(autofit: true);
        using var font = CustomSlideTextLayout.CreateFont(box.ToSnapshot() with { AutofitMinRatio = 0 });
        box.Width = (int)font.MeasureText("one two, three") + 1;
        Pages(box, "one two, three four", "one two,\nthree four");
        font.Typeface?.Dispose();
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ABoxShorterThanOneLine_IsLeftAlone() => DispatcherTestThread.Run(() =>
    {
        var box = Box();
        box.Height = 50;
        Pages(box, "one two three", "one two three");
        return Task.CompletedTask;
    });
}
```

- [ ] **Step 2:** `tools\test.ps1 -Project Tests -Filter ReflowFitTextTests`. Expected: build failure.

- [ ] **Step 3: Implement**

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Rendering;
using HandsLiftedApp.Rendering.Builders;
using SkiaSharp;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>Whether a box's text fits, and where to break it when it does not. Measures with the drawing code.</summary>
public static class ReflowFit
{
    private const float ShrunkBelow = 0.75f;
    private static readonly char[] Cut = { ' ', '\t', '\n' };
    private static readonly Regex Gap = new(@"[ \t\n]+", RegexOptions.Compiled);

    // best last, so the ranks compare
    private enum Break { Word, Clause, Line, Sentence, Blank }

    private static TextElementSnapshot Snapshot(TextElement box, string text) =>
        box.ToSnapshot() with { Text = text, LineHeight = (int)(box.FontSize * box.LineHeightEm) };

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

    public static IReadOnlyList<string> Pages(TextElement box, IReadOnlyList<string> texts)
    {
        // at the set size: autofit off for the measuring
        var el = Snapshot(box, "") with { AutofitMinRatio = 0 };
        var autofit = box.AutofitEnabled;
        using var font = CustomSlideTextLayout.CreateFont(el);
        try
        {
            string Prepare(string s) => autofit ? BreakWideLines(s, el.Width, font) : s;
            bool Fits(string s) =>
                !TooTall(el, font, CustomSlideTextLayout.Layout(el with { Text = s }, font).Count);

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

    private static Break RankOf(string text, Match gap)
    {
        var newlines = gap.Value.Count(c => c == '\n');
        if (newlines > 1) return Break.Blank;

        var before = text[..gap.Index].TrimEnd('"', '\'', ')', ']', '”', '’');
        var last = before.Length > 0 ? before[^1] : ' ';
        if (".!?…".Contains(last)) return Break.Sentence;
        if (newlines == 1) return Break.Line;
        return ",;:—–".Contains(last) ? Break.Clause : Break.Word;
    }

    // Autofit shrinks before it wraps, so a long typed line would stay small: wrap it here, at the last clause that
    // fits, else the last word. Only a space ever becomes a line break.
    private static string BreakWideLines(string text, int width, SKFont font)
    {
        var chars = text.ToCharArray();
        var lineStart = 0;
        int lastSpace = -1, lastClause = -1;
        for (var i = 0; i <= chars.Length; i++)
        {
            var end = i == chars.Length || chars[i] == '\n';
            if (!end && chars[i] != ' ') continue;

            if (lastSpace >= 0 && font.MeasureText(new string(chars, lineStart, i - lineStart).TrimEnd()) > width)
            {
                var at = lastClause >= 0 ? lastClause : lastSpace;
                chars[at] = '\n';
                lineStart = at + 1;
                lastSpace = lastClause = -1;
                i = at;          // measure again from the new line
                continue;
            }

            if (end)
            {
                lineStart = i + 1;
                lastSpace = lastClause = -1;
            }
            else if (i > lineStart && chars[i - 1] != ' ')
            {
                lastSpace = i;
                if (",;:—–".Contains(chars[i - 1])) lastClause = i;
            }
        }

        return new string(chars);
    }
}
```

- [ ] **Step 4:** Run the tests, then `tools\test.ps1 -Project RenderingTests`. All pass. Where a test's expectation and the spec's rule disagree, fix whichever is wrong and say so.

- [ ] **Step 5:** Commit: `feat: measure slide text and find where to break it`

---

### Task 2: Split to fit and Fit on a block

**Files:**
- Modify: `HandsLiftedApp.Core/Models/Library/ReflowFit.cs`, `SlideReflow.cs` (`CopyWithText`: `private` -> `internal`)
- Test: `HandsLiftedApp.Tests/Models/ReflowFitTests.cs` (new)

**Produces:** `int ReflowFit.SplitToFit(MediaGroupItem group, int index)` and `int ReflowFit.FitAll(MediaGroupItem group)`: how many slides changed, were added or were removed; one undo step, none if 0.

- [ ] **Step 1: Write the tests**

```csharp
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static HandsLiftedApp.Tests.TestSupport.ReflowBlocks;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class ReflowFitTests
{
    // four lines of 100 pt fit
    private static Group Lines(params string[] texts)
    {
        var g = Block(texts);
        foreach (var i in Enumerable.Range(0, texts.Length))
        {
            var box = Box(g, i);
            box.Width = 100000;
            box.FontSize = 100;
            box.LineHeightEm = 1;
        }

        return g;
    }

    [TestMethod]
    public Task SplitToFit_AddsCopiesBelow_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1\n2\n3\n4\n5\n6\n7\n8\n9", "next");
        var first = Slide(g, 0);

        Assert.AreEqual(3, ReflowFit.SplitToFit(g, 0));

        CollectionAssert.AreEqual(new[] { "1\n2\n3\n4", "5\n6\n7\n8", "9", "next" }, Texts(g));
        Assert.AreSame(first, Slide(g, 0));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1\n2\n3\n4\n5\n6\n7\n8\n9", "next" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_MergesSpares_AndIsIdempotent() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1", "2", "3\n4\n5\n6\n7");

        Assert.IsTrue(ReflowFit.FitAll(g) > 0);
        CollectionAssert.AreEqual(new[] { "1\n2", "3\n4\n5\n6", "7" }, Texts(g));
        var after = Texts(g);

        Assert.AreEqual(0, ReflowFit.FitAll(g));
        CollectionAssert.AreEqual(after, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1", "2", "3\n4\n5\n6\n7" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "the second Fit recorded nothing");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_RemovesSlidesThatAreNoLongerNeeded() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("1", "2", "3");
        Assert.AreEqual(3, ReflowFit.FitAll(g)); // one rewritten, two removed
        CollectionAssert.AreEqual(new[] { "1\n2\n3" }, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "1", "2", "3" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_StopsAtWalls() => DispatcherTestThread.Run(() =>
    {
        var g = Lines("heading", "1", "2", "", "3", "4", "5", "6");
        Box(g, 0).FontSize = 120;                                      // another style
        g.Items[4].IsHidden = g.Items[5].IsHidden = true;              // hidden flag
        g.Items.Insert(7, new MediaGroupItem.MediaItem { SourceMediaFilePath = "a.png" }); // before "6"

        ReflowFit.FitAll(g);

        var shape = g.Items.Select(i => SlideReflow.MainBox(i)?.Text ?? "(media)").ToArray();
        CollectionAssert.AreEqual(new[] { "heading", "1\n2", "", "3\n4", "5", "(media)", "6" }, shape);
        Assert.IsTrue(g.Items[3].IsHidden);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FitAll_KeepsEveryWord() => DispatcherTestThread.Run(() =>
    {
        const string text = "The Lord is my shepherd; I shall not want.\nHe makes me lie down in green pastures.";
        var g = Block(text, "He leads me beside still waters.");
        var words = string.Join(" ", Texts(g)).Split(new[] { ' ', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);

        ReflowFit.FitAll(g);

        CollectionAssert.AreEqual(words,
            string.Join(" ", Texts(g)).Split(new[] { ' ', '\n' }, System.StringSplitOptions.RemoveEmptyEntries));
        return Task.CompletedTask;
    });
}
```

- [ ] **Step 2:** Run `-Filter ReflowFitTests`. Expected: build failure.

- [ ] **Step 3: Implement** (add to `ReflowFit`)

```csharp
public static int SplitToFit(MediaGroupItem group, int index)
{
    using (GroupSlideEdits.BeginTransaction(group, "Split to Fit"))
        return Write(group, index, 1);
}

public static int FitAll(MediaGroupItem group)
{
    var runs = new List<(int Start, int Count)>();
    (SlideSnapshot Look, bool Hidden)? previous = null;
    for (var i = 0; i < group.Items.Count; i++)
    {
        var look = LookOf(group.Items[i]);
        if (look != null && previous != null && look.Value.Hidden == previous.Value.Hidden
            && look.Value.Look.Equals(previous.Value.Look))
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
private static (SlideSnapshot Look, bool Hidden)? LookOf(MediaGroupItem.GroupItem item)
{
    var box = SlideReflow.MainBox(item);
    if (box == null || string.IsNullOrWhiteSpace(box.Text)) return null;

    var copy = new CustomSlide();
    SlideSnapshot.Of(((MediaGroupItem.SlideItem)item).SlideData).WriteTo(copy);
    SlideReflow.MainBox(copy)!.Text = "";
    foreach (var element in copy.SlideElements) element.FromTheme = false;
    return (SlideSnapshot.Of(copy), item.IsHidden);
}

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
```

- [ ] **Step 4:** `tools\test.ps1 -Project Tests -Filter Reflow`. All pass.

- [ ] **Step 5:** Commit: `feat: split to fit and fit for slide blocks`

---

### Task 3: Flags and buttons in the Reflow view

**Files:**
- Modify: `HandsLiftedApp.Core/ViewModels/Editor/ReflowViewModel.cs`, `Views/Editors/Reflow/ReflowView.axaml(.cs)`
- Test: `HandsLiftedApp.Tests/ViewModels/ReflowViewModelTests.cs`, `HandsLiftedApp.UiTests/SlideBlockReflowUiTests.cs`

**Consumes:** `ReflowFit.Warning` / `SplitToFit` / `FitAll`.

**Produces:** `string? ReflowRow.Warning` (follows the draft), `bool ReflowRow.HasWarning`, `string ReflowViewModel.Status`.

- [ ] **Step 1: Tests.** View model: typing nine lines into a four-line box sets `Warning` before any commit; deleting them clears it; a locked row has none. UI, following the helpers already in the file (block boxes 600x200, so give enough lines to overflow):

| Test | Asserts |
|---|---|
| `OverflowingRow_IsFlagged_AndSplitToFitClearsIt` | flag text and "Split to fit" visible while typing, before leaving the box; clicking makes more rows, none flagged; one Undo restores the typed text (typing and split are two steps) |
| `Fit_ReportsWhatItDid` | "Fit" changes the block, status "Changed N slides"; a second click says "Everything already fits"; Undo clears the status |
| `Fit_WritesUnwrittenTypingFirst` | type, click Fit without leaving the box: the typed words are in the result |
| `Fit_SaysWhenSomethingStillDoesNotFit` | a single very long word: status "Some text still doesn't fit" |

End the first with `window.Screenshot("slide-block-reflow-overflow")`.

- [ ] **Step 2:** Run them; expected to fail.

- [ ] **Step 3: View model.** `ReflowRow.UpdatePreview` ends a text row with `Warning = ReflowFit.Warning(SlideReflow.MainBox(slide.SlideData)!, _draft)`, and sets `null` for a locked row. Measure the slide's own box (its line height is recomputed inside). `ReflowViewModel.Status` is a notifying string, cleared on `Stepped` and whenever a commit writes something.

- [ ] **Step 4: View.** Above the rows (and hidden when `IsEmpty`):

```xml
<StackPanel Orientation="Horizontal" Spacing="8" IsVisible="{Binding !IsEmpty}">
    <Button Name="FitButton" Content="Fit" Focusable="False" Click="Fit_OnClick"
            ToolTip.Tip="Fill each slide as far as its box allows, adding or removing slides" />
    <TextBlock Name="FitStatus" Text="{Binding Status}" VerticalAlignment="Center" Opacity="0.7" />
</StackPanel>
```

Under the text box, in the same grid column (wrap both in a `StackPanel`):

```xml
<StackPanel Orientation="Horizontal" Spacing="8" IsVisible="{Binding HasWarning}">
    <TextBlock Text="{Binding Warning}" Foreground="#d08a2e" VerticalAlignment="Center" />
    <Button Content="Split to fit" Focusable="False" Click="SplitToFit_OnClick" />
</StackPanel>
```

```csharp
private void Fit_OnClick(object? sender, RoutedEventArgs e)
{
    if (_vm == null) return;
    _vm.CommitAll();
    var at = CurrentIndex;
    Report(ReflowFit.FitAll(_vm.Group));
    if (at >= 0) FocusRow(Math.Min(at, _vm.Rows.Count - 1));
}

private void SplitToFit_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) =>
{
    Report(ReflowFit.SplitToFit(_vm!.Group, i));
    FocusRow(i);
});

private void Report(int changed)
{
    _vm!.Refresh();
    _vm.Status = changed switch
    {
        0 when _vm.Rows.Any(r => r.HasWarning) => "Some text still doesn't fit",
        0 => "Everything already fits",
        1 => "Changed 1 slide",
        _ => $"Changed {changed} slides",
    };
}
```

- [ ] **Step 5:** `tools\test.ps1 -Project UiTests -Filter SlideBlock`, then `-Filter SlideBlockReflow -NoBuild -Repeat 10`. **Read** the screenshot.

- [ ] **Step 6:** Commit: `feat: overflow flags, split to fit and fit in the reflow view`

---

### Task 4: Docs and full check

- [ ] **Step 1:** `CLAUDE.md`, extend the Reflow view bullet: `ReflowFit` measures with `CustomSlideTextLayout` (change how text is drawn and flags and Fit follow); it computes the line height itself. Spec: add under "Too much text, and Fit" that an existing slide break ranks with a blank line, and that a slide with no words is a wall.
- [ ] **Step 2:** Full `tools\test.ps1` in the background; wait for its notification. Report failures with their output.
- [ ] **Step 3:** In the running app (`tools\devtools.ps1`, empty profile, NDI off): paste a long passage into one slide, check the flag, Split to fit, undo, Fit, Fit again, and repeat with autofit on. Compare a flagged and an unflagged thumbnail with their flags, by screenshot. Stop the app. Say which input was synthetic.
- [ ] **Step 4:** Commit: `docs: overflow flags and fit for slide blocks`

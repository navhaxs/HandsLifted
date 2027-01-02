# Reflow View for Slide Blocks Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A "Slides / Reflow" switch in the slide block editor. Reflow shows one text box per slide with a live thumbnail; you type, split, merge and reorder slides there, all on the window's one undo history.

**Architecture:** Three layers. `SlideReflow` (pure edit operations on a `MediaGroupItem` with an undo stack), `ReflowViewModel` / `ReflowRow` (drafts, commit, previews; no controls), `ReflowView` (AXAML, keys, focus). The block window owns the mode switch and commits drafts before anything else acts.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, ReactiveUI, MSTest

**Spec:** `docs/superpowers/specs/2027-01-01-slide-block-reflow-design.md` (stage 2 of 3). Stage 1 (one undo history) is done. Stage 3 (overflow flags, Split to fit, Fit) gets its own plan: do not build any of it here.

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shellouts.
- No changes to `HandsLiftedApp.Data`, `HandsLiftedApp.Rendering` or any file format.
- `Items` is edited in place, never replaced.
- A slide changed from outside its editor is changed through `SlideEditsAction.Run` (which uses `ExternalSlideEdit`).
- Every button in the Reflow view and the mode switch is `Focusable="False"`, so clicking it does not move focus out of a box.
- `SLIDE_BLOCK_FOLLOW_UPS.md` lists known bugs. Do not fix them in this work.
- Never set or override `NUGET_PACKAGES`. Never write to `H:` or `D:`.
- Tests: `tools\test.ps1 -Project <Tests|UiTests> -Filter <name>`, in the foreground with a timeout. No unfiltered `dotnet test`, no hand-written wait loops.
- Launch the app only through `tools\devtools.ps1` with its empty profile, with NDI off.
- Commit messages end with `Co-Authored-By: Claude Sonnet 5.6 <noreply@anthropic.com>`. Do not push.

## Choices this plan makes where the spec is silent

- "Add slide" on an empty block adds a slide with a Body box, so you can type into it.
- Merging with an empty box adds no line break.
- At a split, spaces and tabs at the cut are trimmed as well as line breaks.
- "Add blank slide below" is offered on text rows only (the spec lists hide, delete and move for the others).

---

### Task 1: A named action for edits to slide content

`ApplyThemeAction` is exactly "record before and after of some slides". Reflow needs the same, under other names.

**Files:**
- Rename: `HandsLiftedApp.Core/Undo/ApplyThemeAction.cs` -> `SlideEditsAction.cs`
- Modify: `HandsLiftedApp.Core/Models/Library/SlideThemeApply.cs`, `HandsLiftedApp.Tests/Undo/SharedSlideHistoryTests.cs`, `CLAUDE.md` (two mentions)

**Produces:** `SlideEditsAction.Run(IEnumerable<CustomSlide> slides, Action<CustomSlide> edit, string description, out int changed)` returning `SlideEditsAction?`.

- [ ] **Step 1:** `git mv` the file. Rename the class, keep `ExternalSlideEdit` in it. Replace the hard-coded description:

```csharp
private SlideEditsAction(List<Change> changes, string description)
{
    _changes = changes;
    Description = description;
}

public string Description { get; }

public static SlideEditsAction? Run(IEnumerable<CustomSlide> slides, Action<CustomSlide> edit, string description,
    out int changed)
{
    // body unchanged, ending:
    changed = changes.Count;
    return changed == 0 ? null : new SlideEditsAction(changes, description);
}
```

Class summary: "One edit of the content of some slides from outside their editors (Apply theme, Reflow)."

- [ ] **Step 2:** `SlideThemeApply` passes `"Apply Theme"`; the test passes `"Apply Theme"`; update the two `CLAUDE.md` mentions to `SlideEditsAction`.

- [ ] **Step 3:** `tools\test.ps1 -Project Tests -Filter "SharedSlideHistory|ApplyTheme"` — all pass.

- [ ] **Step 4:** Commit: `refactor: name the slide content undo action for what it does`

---

### Task 2: The edit operations

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/SlideReflow.cs`
- Test: `HandsLiftedApp.Tests/Models/SlideReflowTests.cs` (new)

**Consumes:** `SlideEditsAction.Run`, `SlideThemeApplier.FindBody`, `GroupSlideEdits`.

**Produces** (all in `SlideReflow`, each structural one a single undo step):

| Member | Meaning |
|---|---|
| `TextElement? MainBox(MediaGroupItem.GroupItem)` / `MainBox(CustomSlide)` | the box reflow edits |
| `string Normalize(string?)` | `\n` line endings |
| `bool SetText(MediaGroupItem group, int index, string text)` | one "Edit Text" step; false if unchanged |
| `void Split(MediaGroupItem group, int index, int caret)` | text after `caret` moves to a copy below |
| `int Merge(MediaGroupItem group, int upper)` | joins `upper + 1` into `upper`; returns where the lower text starts |
| `IReadOnlyList<string> WouldLose(CustomSlide survivor, CustomSlide removed)` | what a merge would drop |
| `void AddBlankBelow(MediaGroupItem group, int index)` | copy with empty main text |
| `void AddTextBox(MediaGroupItem group, int index)` | Body box on a textless custom slide |
| `void AddSlide(MediaGroupItem group)` | new slide with a Body box, at the end |

Delete, hide/show and move need no wrapper: callers use `GroupSlideEdits.RemoveAt` / `SetHidden` / `Move` with `regenerate: false`.

- [ ] **Step 1: Write the tests**

```csharp
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models;

[TestClass]
public class SlideReflowTests
{
    private sealed class Group : MediaGroupItem, IUndoScope
    {
        public UndoStack UndoStack { get; } = new();
    }

    private static Group Block(params string[] texts)
    {
        var group = new Group();
        foreach (var text in texts)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement
                { Role = TextRole.Body, Text = text, X = 10, Y = 10, Width = 800, Height = 400, FontSize = 90 });
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        return group;
    }

    private static CustomSlide Slide(Group g, int i) => ((MediaGroupItem.SlideItem)g.Items[i]).SlideData;
    private static TextElement Box(Group g, int i) => SlideReflow.MainBox(g.Items[i])!;
    private static string[] Texts(Group g) => g.Items.Select((_, i) => Box(g, i).Text).ToArray();

    [TestMethod]
    public Task Split_MakesACopyBelow_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one\ntwo", "last");
        g.Items[0].IsHidden = true;
        Slide(g, 0).SlideElements.Add(new ImageElement { FilePath = "logo.png", Width = 50, Height = 50 });

        SlideReflow.Split(g, 0, 4);

        CollectionAssert.AreEqual(new[] { "one", "two", "last" }, Texts(g));
        Assert.IsTrue(g.Items[1].IsHidden, "the copy keeps the hidden flag");
        Assert.AreEqual(2, Slide(g, 1).SlideElements.Count);
        Assert.AreEqual((TextRole.Body, 90), (Box(g, 1).Role, Box(g, 1).FontSize));
        Assert.AreNotSame(Box(g, 0), Box(g, 1));

        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "one\ntwo", "last" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "one step");
        g.UndoStack.Redo();
        CollectionAssert.AreEqual(new[] { "one", "two", "last" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Split_AtEitherEnd_LeavesOneSideEmpty() => DispatcherTestThread.Run(() =>
    {
        var g = Block("abc");
        SlideReflow.Split(g, 0, 0);
        CollectionAssert.AreEqual(new[] { "", "abc" }, Texts(g));
        SlideReflow.Split(g, 1, 99);
        CollectionAssert.AreEqual(new[] { "", "abc", "" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Merge_JoinsIntoTheUpperSlide_AsOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Block("one", "two", "three");
        var survivor = Slide(g, 0);

        var at = SlideReflow.Merge(g, 0);

        Assert.AreEqual(4, at);
        CollectionAssert.AreEqual(new[] { "one\ntwo", "three" }, Texts(g));
        Assert.AreSame(survivor, Slide(g, 0));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "one", "two", "three" }, Texts(g));
        Assert.IsFalse(g.UndoStack.CanUndo, "one step");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Merge_WithAnEmptyBox_AddsNoLineBreak() => DispatcherTestThread.Run(() =>
    {
        var g = Block("", "two");
        Assert.AreEqual(0, SlideReflow.Merge(g, 0));
        CollectionAssert.AreEqual(new[] { "two" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task WouldLose_NamesOnlyWhatTheSurvivorLacks() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a", "b");
        Assert.AreEqual(0, SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).Count);

        Slide(g, 0).SlideElements.Add(new ImageElement { FilePath = "same.png" });
        Slide(g, 1).SlideElements.Add(new ImageElement { FilePath = "same.png" });
        Slide(g, 1).SlideElements.Add(new ImageElement { FilePath = "cross.png" });
        Slide(g, 1).SlideElements.Add(new TextElement { Text = "CCLI 123\nmore" });
        Slide(g, 1).SlideElements.Add(new TextElement { Text = "" });
        Slide(g, 1).BackgroundGraphicFilePath = "sky.jpg";

        CollectionAssert.AreEquivalent(
            new[] { "the picture \"cross.png\"", "the text box \"CCLI 123\"", "the background picture \"sky.jpg\"" },
            SlideReflow.WouldLose(Slide(g, 0), Slide(g, 1)).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SetText_IsOneStep_AndIgnoresLineEndingStyle() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a\nb");
        Assert.IsFalse(SlideReflow.SetText(g, 0, "a\r\nb"));
        Assert.IsFalse(g.UndoStack.CanUndo);
        Assert.IsTrue(SlideReflow.SetText(g, 0, "changed"));
        g.UndoStack.Undo();
        Assert.AreEqual("a\nb", Box(g, 0).Text);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddTextBox_AndAddSlide_GiveATypableSlide() => DispatcherTestThread.Run(() =>
    {
        var g = new Group();
        g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        Assert.IsNull(SlideReflow.MainBox(g.Items[0]));

        SlideReflow.AddTextBox(g, 0);
        var box = Box(g, 0);
        Assert.AreEqual((50, 80, 1820, 920), (box.X, box.Y, box.Width, box.Height));
        g.UndoStack.Undo();
        Assert.IsNull(SlideReflow.MainBox(g.Items[0]));

        SlideReflow.AddSlide(g);
        Assert.AreEqual(2, g.Items.Count);
        Assert.IsNotNull(SlideReflow.MainBox(g.Items[1]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task AddBlankBelow_CopiesTheSlide_WithoutItsText() => DispatcherTestThread.Run(() =>
    {
        var g = Block("keep");
        SlideReflow.AddBlankBelow(g, 0);
        CollectionAssert.AreEqual(new[] { "keep", "" }, Texts(g));
        g.UndoStack.Undo();
        CollectionAssert.AreEqual(new[] { "keep" }, Texts(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task MainBox_IsNullForMedia() => DispatcherTestThread.Run(() =>
    {
        Assert.IsNull(SlideReflow.MainBox(new MediaGroupItem.MediaItem()));
        return Task.CompletedTask;
    });
}
```

- [ ] **Step 2:** Run `tools\test.ps1 -Project Tests -Filter SlideReflowTests`. Expected: fails to build (`SlideReflow` missing).

- [ ] **Step 3: Implement**

```csharp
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

    public static IReadOnlyList<string> WouldLose(CustomSlide survivor, CustomSlide removed)
    {
        var lost = new List<string>();

        var pictures = survivor.SlideElements.OfType<ImageElement>().Select(i => i.FilePath).ToList();
        foreach (var image in removed.SlideElements.OfType<ImageElement>())
            if (!pictures.Remove(image.FilePath))
                lost.Add($"the picture \"{Path.GetFileName(image.FilePath)}\"");

        var kept = MainBox(survivor);
        var texts = survivor.SlideElements.OfType<TextElement>().Where(t => !ReferenceEquals(t, kept))
            .Select(t => Normalize(t.Text)).ToList();
        var main = MainBox(removed);
        foreach (var box in removed.SlideElements.OfType<TextElement>())
        {
            var text = Normalize(box.Text);
            if (ReferenceEquals(box, main) || text.Length == 0 || texts.Remove(text)) continue;
            lost.Add($"the text box \"{text.Split('\n')[0]}\"");
        }

        var background = removed.BackgroundGraphicFilePath;
        if (!string.IsNullOrEmpty(background) && background != survivor.BackgroundGraphicFilePath)
            lost.Add($"the background picture \"{Path.GetFileName(background)}\"");

        return lost;
    }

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

    private static MediaGroupItem.SlideItem CopyWithText(MediaGroupItem.SlideItem source, string text)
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
```

- [ ] **Step 4:** Run the tests again. Expected: all pass.

- [ ] **Step 5:** Commit: `feat: split, merge and text edits for slide block reflow`

---

### Task 3: Rows and drafts

**Files:**
- Create: `HandsLiftedApp.Core/ViewModels/Editor/ReflowViewModel.cs` (with `ReflowRow`)
- Test: `HandsLiftedApp.Tests/ViewModels/ReflowViewModelTests.cs` (new)

**Consumes:** `SlideReflow`, `SlideSnapshot`, `UndoStack.Stepped`.

**Produces:**

```csharp
public sealed class ReflowViewModel : ReactiveObject, IDisposable
{
    public ReflowViewModel(MediaGroupItem group);          // group must be an IUndoScope
    public MediaGroupItem Group { get; }
    public ObservableCollection<ReflowRow> Rows { get; }   // one per item, in order
    public bool IsEmpty { get; }
    public void Refresh();                                 // keeps unwritten drafts
    public void Commit(ReflowRow row);
    public void CommitAll();
    public int IndexOf(ReflowRow row);
}

public sealed class ReflowRow : ReactiveObject
{
    public MediaGroupItem.GroupItem Item { get; }
    public int Number { get; }
    public bool HasText { get; }          // false: a locked row
    public bool IsHidden { get; }
    public string Draft { get; set; }     // two-way with the text box
    public bool IsDirty { get; }
    public CustomSlide? Preview { get; }  // null for media
    public string? MediaPath { get; }     // null for custom slides
    public string Label { get; }          // locked rows: "Media: <file name>" or "Slide without text"
    public bool CanAddText { get; }       // a custom slide with no main box
}
```

- [ ] **Step 1: Write the tests** (reuse the `Group` / `Block` helpers of `SlideReflowTests`: move them to `HandsLiftedApp.Tests/TestSupport/ReflowBlocks.cs` as `internal static class ReflowBlocks`, with `using static` in both files)

```csharp
[TestMethod]
public Task Typing_PreviewsWithoutWriting_ThenCommitWritesOneStep() => DispatcherTestThread.Run(() =>
{
    var g = Block("old");
    using var vm = new ReflowViewModel(g);
    var row = vm.Rows[0];

    row.Draft = "new";

    Assert.IsTrue(row.IsDirty);
    Assert.AreEqual("old", Box(g, 0).Text, "the slide is not written while typing");
    Assert.AreEqual("new", SlideReflow.MainBox(row.Preview!)!.Text);
    Assert.IsFalse(g.UndoStack.CanUndo);

    vm.Commit(row);
    Assert.IsFalse(row.IsDirty);
    Assert.AreEqual("new", Box(g, 0).Text);

    g.UndoStack.Undo();
    Assert.AreEqual("old", row.Draft, "undo refreshes the row");
    return Task.CompletedTask;
});

[TestMethod]
public Task Rows_FollowTheItems_AndKeepUnwrittenTyping() => DispatcherTestThread.Run(() =>
{
    var g = Block("a", "b");
    using var vm = new ReflowViewModel(g);
    var second = vm.Rows[1];
    second.Draft = "typing";

    SlideReflow.AddBlankBelow(g, 0);

    Assert.AreEqual(3, vm.Rows.Count);
    Assert.AreSame(second, vm.Rows[2], "the row object survives");
    Assert.AreEqual((3, "typing"), (second.Number, second.Draft));
    return Task.CompletedTask;
});

[TestMethod]
public Task LockedRows_SayWhatTheyAre() => DispatcherTestThread.Run(() =>
{
    var g = Block("a");
    g.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = @"C:\media\waves.mp4" });
    g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
    using var vm = new ReflowViewModel(g);

    Assert.AreEqual((false, "Media: waves.mp4", false), (vm.Rows[1].HasText, vm.Rows[1].Label, vm.Rows[1].CanAddText));
    Assert.AreEqual((false, "Slide without text", true), (vm.Rows[2].HasText, vm.Rows[2].Label, vm.Rows[2].CanAddText));
    return Task.CompletedTask;
});

[TestMethod]
public Task CommitOfARemovedRow_DoesNothing() => DispatcherTestThread.Run(() =>
{
    var g = Block("a", "b");
    using var vm = new ReflowViewModel(g);
    var gone = vm.Rows[1];
    gone.Draft = "typing";

    g.Items.RemoveAt(1);
    vm.Commit(gone);

    Assert.IsFalse(g.UndoStack.CanUndo);
    return Task.CompletedTask;
});
```

- [ ] **Step 2:** Run `tools\test.ps1 -Project Tests -Filter ReflowViewModelTests`. Expected: build failure.

- [ ] **Step 3: Implement.** The three parts that matter:

```csharp
// ReflowViewModel
public ReflowViewModel(MediaGroupItem group)
{
    Group = group;
    _stack = GroupSlideEdits.UndoStackOf(group)
             ?? throw new ArgumentException("needs a group with an undo stack", nameof(group));
    ((INotifyCollectionChanged)group.Items).CollectionChanged += OnItemsChanged;
    _stack.Stepped += Refresh;
    Refresh();
}

// also raised for a property change of an item (TrulyObservableCollection), so this must stay incremental:
// rebuilding the rows would take the focus from the box being typed in
public void Refresh()
{
    var known = Rows.ToDictionary(r => r.Item);
    var wanted = Group.Items.Select(i => known.TryGetValue(i, out var r) ? r : new ReflowRow(i)).ToList();

    for (var i = Rows.Count - 1; i >= 0; i--)
        if (!wanted.Contains(Rows[i])) Rows.RemoveAt(i);

    for (var i = 0; i < wanted.Count; i++)
    {
        var at = Rows.IndexOf(wanted[i]);
        if (at < 0) Rows.Insert(i, wanted[i]);
        else if (at != i) Rows.Move(at, i);
        wanted[i].Sync(i + 1);
    }

    this.RaisePropertyChanged(nameof(IsEmpty));
}

public void Commit(ReflowRow row)
{
    var index = Group.Items.IndexOf(row.Item);
    if (index < 0 || !row.IsDirty) return;
    SlideReflow.SetText(Group, index, row.Draft);
    row.Sync(index + 1);
}

// ReflowRow
private string _saved = "";   // the slide's text as last read
private string _draft = "";

public bool IsDirty => HasText && SlideReflow.Normalize(_draft) != _saved;

public string Draft
{
    get => _draft;
    set
    {
        this.RaiseAndSetIfChanged(ref _draft, value ?? "");
        UpdatePreview();
    }
}

internal void Sync(int number)
{
    var dirty = IsDirty;              // before _saved moves on
    var box = SlideReflow.MainBox(Item);
    Number = number;
    IsHidden = Item.IsHidden;
    HasText = box != null;
    _saved = SlideReflow.Normalize(box?.Text);
    if (!dirty) Draft = _saved;
    UpdatePreview();
}

// a text row previews a copy holding the draft; a locked custom slide previews itself
private void UpdatePreview()
{
    if (Item is not MediaGroupItem.SlideItem slide) return;
    if (!HasText)
    {
        Preview = slide.SlideData;
        return;
    }

    var preview = Preview == null || ReferenceEquals(Preview, slide.SlideData) ? new CustomSlide() : Preview;
    SlideSnapshot.Of(slide.SlideData).WriteTo(preview);
    SlideReflow.MainBox(preview)!.Text = _draft;
    Preview = preview;
}
```

`Number`, `IsHidden`, `HasText`, `Preview`, `MediaPath`, `Label` and `CanAddText` raise change notifications. `CommitAll` is `foreach (var row in Rows.ToList()) Commit(row);`. `Dispose` removes both subscriptions.

- [ ] **Step 4:** Run the tests again. Expected: pass.

- [ ] **Step 5:** Commit: `feat: reflow rows and drafts`

---

### Task 4: The view and the mode switch

**Files:**
- Create: `HandsLiftedApp.Core/Views/Editors/Reflow/ReflowView.axaml(.cs)`
- Create: `HandsLiftedApp.Core/Views/Confirmation/MergeConfirmationWindow.axaml(.cs)` (copy the shape of `DeleteConfirmationWindow`; buttons "Merge" and "Cancel", `bool Confirmed`, takes the message)
- Modify: `HandsLiftedApp.Core/Views/Editors/SlideBlockEditorWindow.axaml(.cs)`
- Test: `HandsLiftedApp.UiTests/SlideBlockReflowUiTests.cs` (new)

**Consumes:** `ReflowViewModel`, `SlideReflow`, `GroupSlideEdits`.

**Produces:**

```csharp
public partial class ReflowView : UserControl
{
    public void Attach(ReflowViewModel vm);
    public void CommitAll();
    public int CurrentIndex { get; }               // last focused or clicked row, -1 if none
    public void FocusRow(int index, int caret = 0);  // posted; a locked row focuses the row itself
    public event Action<int>? OpenSlide;           // double-click on a thumbnail
    internal Func<string, Task<bool>> ConfirmMerge { get; set; }  // replaced by tests
}
// on the window
internal bool IsReflow { get; }
internal void SetReflow(bool reflow);
```

- [ ] **Step 1: Write the UI tests.** Copy `TwoSlideBlock` and `WaitFor` from `SlideBlockEditorUiTests` (texts "Line 1", "Line 2"), and its playlist-instance setup from `SlideBlockLibraryUiTests.AddedBlock_EditedInEditor_UpdatesBothPlaylistsInstances` for the hide test. Helpers:

```csharp
private static ReflowView Reflow(SlideBlockEditorWindow w) => w.FindControl<ReflowView>("Reflow")!;
private static TextBox[] Boxes(SlideBlockEditorWindow w) =>
    Reflow(w).GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).ToArray();
private static void Switch(SlideBlockEditorWindow w, string button)
{
    w.Click(w.FindControl<RadioButton>(button)!);
    UiTestHelpers.Settle();
}
private static void Type(SlideBlockEditorWindow w, TextBox box, int caret, string text)
{
    box.Focus();
    box.CaretIndex = caret;
    w.KeyTextInput(text);
    UiTestHelpers.Settle();
}
```

Tests, one `[TestMethod]` each:

| Test | Steps | Asserts |
|---|---|---|
| `Reflow_ShowsOneBoxPerSlide_AndKeepsTheSlide` | `SelectItemIn(window, 1)`, switch to Reflow, switch back | two boxes with the texts; editor hidden in Reflow; focus on box 2; strip still on 1; zoom fitted (`ZoomX < 1`) |
| `Typing_IsWrittenWhenTheBoxIsLeft` | type at the end of box 1, focus box 2 | slide unchanged before leaving, changed after; one undo step |
| `CtrlEnter_Splits_AndPutsTheCursorInTheNewBox` | box 1, caret 4, `KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control)` | three slides "Line", "1", "Line 2"; focus box 2 at caret 0 |
| `Backspace_AtTheStart_Merges` | box 2, caret 0, Backspace | one slide "Line 1\nLine 2"; caret 7 |
| `Delete_AtTheEnd_Merges` | box 1, caret 6, Delete | one slide; caret 6 |
| `Merge_AsksWhenSomethingWouldBeLost` | give slide 2 an image; set `ConfirmMerge` to record the message and return false, then true | nothing changes on false; merged on true; message names the picture |
| `CtrlZ_UndoesTyping_ThenTheWindowHistory` | Ctrl+Enter split, type in new box, Ctrl+Z, focus another box and back, Ctrl+Z twice | first Ctrl+Z changes only the box text (slides untouched); once nothing is unwritten Ctrl+Z undoes a window step |
| `Undo_InReflow_FocusesTheChangedRow` | edit slide 2, leave box, focus box 1, click `UndoButton` | focus on box 2 with the old text; still in Reflow |
| `HideInReflow_SkipsTheSlideInAPlaylist` | click the row's Hide button, then Undo | playlist instance's slide `IsHidden` true, then false |
| `RowActions_MoveDeleteAndAddBlank` | click each on row 1 | order and count; each undoes in one step; unwritten typing is written first as its own step |
| `LockedRow_AddText` | block with a textless custom slide | no box, label shown; click "Add text": a box appears and is focused |
| `EmptyBlock_AddSlide` | block with no slides | "Add slide" shown; clicking gives one box |
| `Closing_WritesUnwrittenTyping` | type, `window.Close()` | block file on disk holds the text (poll with `WaitFor`, catching `IOException`) |

End the first test with `window.Screenshot("slide-block-reflow")`.

- [ ] **Step 2:** Run `tools\test.ps1 -Project UiTests -Filter SlideBlockReflow`. Expected: build failure.

- [ ] **Step 3: The view.** `ReflowView.axaml`:

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:vm="clr-namespace:HandsLiftedApp.Core.ViewModels.Editor"
             xmlns:customSlide="clr-namespace:HandsLiftedApp.Core.Render.CustomSlide"
             xmlns:asyncImageLoader="clr-namespace:AsyncImageLoader;assembly=AsyncImageLoader.Avalonia"
             x:Class="HandsLiftedApp.Core.Views.Editors.Reflow.ReflowView"
             x:DataType="vm:ReflowViewModel">
    <UserControl.Styles>
        <Style Selector="Border.row.hidden Grid.content">
            <Setter Property="Opacity" Value="0.45" />
        </Style>
    </UserControl.Styles>
    <ScrollViewer HorizontalScrollBarVisibility="Disabled">
        <StackPanel Margin="8" Spacing="6">
            <Button Name="AddSlideButton" Content="Add slide" Focusable="False" HorizontalAlignment="Center"
                    IsVisible="{Binding IsEmpty}" Click="AddSlide_OnClick" />
            <!-- not virtualised: focus has to survive, and a block is short -->
            <ItemsControl Name="RowList" ItemsSource="{Binding Rows}">
                <ItemsControl.ItemTemplate>
                    <DataTemplate x:DataType="vm:ReflowRow">
                        <Border Classes="row" Classes.hidden="{Binding IsHidden}" Focusable="True" Padding="4"
                                BorderBrush="#33808080" BorderThickness="0,0,0,1">
                            <Grid ColumnDefinitions="40,*,250,Auto">
                                <StackPanel Grid.Column="0">
                                    <TextBlock Text="{Binding Number}" />
                                    <TextBlock Text="Hidden" FontSize="11" IsVisible="{Binding IsHidden}" />
                                </StackPanel>
                                <Grid Grid.Column="1" Classes="content">
                                    <TextBox Text="{Binding Draft, Mode=TwoWay}" IsVisible="{Binding HasText}"
                                             AcceptsReturn="True" NewLine="&#10;" TextWrapping="Wrap"
                                             MinHeight="135" LostFocus="Box_OnLostFocus" />
                                    <StackPanel IsVisible="{Binding !HasText}" VerticalAlignment="Center" Spacing="4">
                                        <TextBlock Text="{Binding Label}" Opacity="0.7" />
                                        <Button Content="Add text" Focusable="False" IsVisible="{Binding CanAddText}"
                                                Click="AddText_OnClick" />
                                    </StackPanel>
                                </Grid>
                                <Grid Grid.Column="2" Classes="content" Width="240" Height="135" Margin="8,0"
                                      Background="Black" DoubleTapped="Thumbnail_OnDoubleTapped">
                                    <customSlide:CustomSlideThumbnail RenderWidth="480" DataContext="{Binding Preview}" />
                                    <Image asyncImageLoader:ImageLoader.Source="{Binding MediaPath}" />
                                </Grid>
                                <StackPanel Grid.Column="3" Spacing="2">
                                    <Button Name="HideButton" Focusable="False" Click="ToggleHidden_OnClick"
                                            Content="{Binding HideLabel}" />
                                    <Button Content="Delete" Focusable="False" Click="Delete_OnClick" />
                                    <Button Content="Add below" Focusable="False" IsVisible="{Binding HasText}"
                                            Click="AddBelow_OnClick" />
                                    <Button Content="Move up" Focusable="False" Click="MoveUp_OnClick" />
                                    <Button Content="Move down" Focusable="False" Click="MoveDown_OnClick" />
                                </StackPanel>
                            </Grid>
                        </Border>
                    </DataTemplate>
                </ItemsControl.ItemTemplate>
            </ItemsControl>
        </StackPanel>
    </ScrollViewer>
</UserControl>
```

Add `HideLabel` ("Show" when hidden, else "Hide") to `ReflowRow`, raised with `IsHidden`.

Code-behind:

```csharp
private ReflowViewModel? _vm;

public void Attach(ReflowViewModel vm) { _vm = vm; DataContext = vm; }

// in the constructor: tunnel, so the keys arrive before the text box takes them
AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
AddHandler(GotFocusEvent, (_, e) => Remember(e.Source), RoutingStrategies.Bubble, handledEventsToo: true);
AddHandler(PointerPressedEvent, (_, e) => Remember(e.Source), RoutingStrategies.Tunnel);

private void OnKeys(object? sender, KeyEventArgs e)
{
    if (_vm == null || e.Source is not TextBox { DataContext: ReflowRow row } box) return;
    var index = _vm.IndexOf(row);
    var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
    var plain = e.KeyModifiers == KeyModifiers.None;
    var caretOnly = box.SelectionStart == box.SelectionEnd;

    if (ctrl && e.Key == Key.Enter)
    {
        var caret = box.CaretIndex;
        _vm.Commit(row);
        SlideReflow.Split(_vm.Group, index, caret);
        _vm.Refresh();
        FocusRow(index + 1);
        e.Handled = true;
    }
    else if (plain && e.Key == Key.Back && caretOnly && box.CaretIndex == 0 && HasTextAt(index - 1))
    {
        e.Handled = true;
        _ = MergeAsync(index - 1, atJoin: true);
    }
    else if (plain && e.Key == Key.Delete && caretOnly && box.CaretIndex == (box.Text?.Length ?? 0)
             && HasTextAt(index + 1))
    {
        e.Handled = true;
        _ = MergeAsync(index, atJoin: false);
    }
    else if (plain && (e.Key == Key.Up || e.Key == Key.Down))
    {
        // on the first / last line: on to the neighbouring box, skipping locked rows
        var layout = box.GetVisualDescendants().OfType<TextPresenter>().First().TextLayout;
        var line = layout.GetLineIndexFromCharacterIndex(box.CaretIndex, false);
        var step = e.Key == Key.Up ? -1 : 1;
        if (step < 0 ? line != 0 : line != layout.TextLines.Count - 1) return;
        var next = index + step;
        while (next >= 0 && next < _vm.Rows.Count && !_vm.Rows[next].HasText) next += step;
        if (next < 0 || next >= _vm.Rows.Count) return;
        FocusRow(next, step < 0 ? _vm.Rows[next].Draft.Length : 0);
        e.Handled = true;
    }
    else if (ctrl && (e.Key == Key.Z || e.Key == Key.Y) && !row.IsDirty)
    {
        // nothing unwritten: the window's history. With unwritten typing the box keeps its own undo.
        var redo = e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var stack = GroupSlideEdits.UndoStackOf(_vm.Group)!;
        if (redo) stack.Redo();
        else stack.Undo();
        e.Handled = true;
    }
}

private bool HasTextAt(int index) => index >= 0 && index < _vm!.Rows.Count && _vm.Rows[index].HasText;

private async Task MergeAsync(int upper, bool atJoin)
{
    if (_vm == null) return;
    var items = _vm.Group.Items;
    _vm.CommitAll();
    var a = (MediaGroupItem.SlideItem)items[upper];
    var b = (MediaGroupItem.SlideItem)items[upper + 1];
    var lost = SlideReflow.WouldLose(a.SlideData, b.SlideData);
    if (lost.Count > 0 &&
        !await ConfirmMerge($"Merging these slides removes {string.Join(", ", lost)}.")) return;
    // the block may have changed while the prompt was up
    if (items.IndexOf(a) != upper || items.IndexOf(b) != upper + 1) return;

    var above = SlideReflow.Normalize(SlideReflow.MainBox(a)!.Text).Length;
    var join = SlideReflow.Merge(_vm.Group, upper);
    _vm.Refresh();
    FocusRow(upper, atJoin ? join : above);
}
```

Each button handler: take the row from the sender's `DataContext`, `_vm.CommitAll()` first (its own step), re-read the index, act, `_vm.Refresh()`, `FocusRow(...)`. Hide: `GroupSlideEdits.SetHidden(group, new[] { i }, !row.IsHidden)`. Delete: `RemoveAt(group, i, "Delete Slide", regenerate: false)`, focus `Math.Min(i, Rows.Count - 1)`. Move: `Move(group, i, i ± 1, "Move Slide", regenerate: false)` when in range. `Box_OnLostFocus` calls `_vm.Commit(row)`. `Thumbnail_OnDoubleTapped` raises `OpenSlide(index)`. `ConfirmMerge` default shows `MergeConfirmationWindow` with `ShowDialog` on the owning window and returns `Confirmed`. `FocusRow` posts at `DispatcherPriority.Loaded`, takes `RowList.ContainerFromIndex(index)`, focuses its visible `TextBox` (setting `CaretIndex`) or else the row `Border`, calls `BringIntoView()` and sets `CurrentIndex`.

- [ ] **Step 4: The window.**

In the AXAML, left of the banner text:

```xml
<StackPanel DockPanel.Dock="Left" Orientation="Horizontal" Spacing="4" Margin="0,0,12,0">
    <RadioButton Name="SlidesMode" Content="Slides" GroupName="BlockMode" IsChecked="True" Focusable="False" />
    <RadioButton Name="ReflowMode" Content="Reflow" GroupName="BlockMode" Focusable="False" />
</StackPanel>
```

and wrap the editor: `<Panel><mediaGroupItemEditor:MediaGroupItemEditor Name="Editor" .../><reflow:ReflowView Name="Reflow" IsVisible="False" /></Panel>`.

In the code-behind:

- Keep a `ReflowViewModel _reflowVm` field, created with `vm.Editing` in `OnDataContextChanged`, **after** the `Stepped` subscription there, and `Reflow.Attach` it; dispose it on `Closed` before `vm.Dispose()` (disposing the view model swaps `Editing.Items`). The rows refresh on `Stepped` themselves, so subscribe the window's `ShowChangedSlide` with a posted focus (already posted) so it sees refreshed rows.
- `CommitTyping()` also calls `Reflow.CommitAll()`. Call `CommitTyping()` from Save (new), Undo, Redo, and in an `OnClosing` override. `ApplyTheme` calls `Reflow.CommitAll()` with its `EndEditing` loop and `_reflowVm.Refresh()` after applying.
- `SetReflow(true)`: `CommitTyping()`, `EndEditing()` on each `CustomSlideEditor`, remember `strip.SelectedIndex`, swap visibility, `_reflowVm.Refresh()`, `Reflow.FocusRow(index)`.
- `SetReflow(false)`: `Reflow.CommitAll()`, swap visibility, `Editor.SelectItem(Reflow.CurrentIndex)`.
- `Reflow.OpenSlide += i => { SlidesMode.IsChecked = true; Editor.SelectItem(i); };` and the radio buttons' `IsCheckedChanged` calls `SetReflow`.
- `Stepping`: `_shownBeforeStep` is `Reflow.CurrentIndex` in Reflow mode.
- `ShowChangedSlide`: in Reflow mode, `Reflow.FocusRow(index)` (also when the strip already has that index, and also `Editor.SelectItem(index)` so switching back shows it). Slides mode unchanged.

- [ ] **Step 5:** Run `tools\test.ps1 -Project UiTests -Filter SlideBlock`, then `-Filter CustomSlide`. All pass. **Read** `screenshots/slide-block-reflow.png`.

- [ ] **Step 6:** `tools\test.ps1 -Project UiTests -Filter SlideBlockReflow -NoBuild -Repeat 10`. All runs pass (focus and posted work are timing-sensitive).

- [ ] **Step 7:** Commit: `feat: reflow view in the slide block editor`

---

### Task 5: Docs and full check

**Files:** `CLAUDE.md`, "Slide blocks" section.

- [ ] **Step 1:** Add:

```markdown
- **Reflow view** ("Slides / Reflow" in the block window): `SlideReflow` (pure edits), `ReflowViewModel` (drafts; the slide is written only when its box is left or something else acts), `ReflowView`. Anything new in the window that reads or changes slides must call `CommitTyping()` first. Rows refresh on `Items` changes and on undo/redo only: after changing slide *content* from elsewhere, call `Refresh()`. The main box is `SlideThemeApplier.FindBody(slide, ThemeLayoutKind.Slide)`.
```

- [ ] **Step 2:** Full `tools\test.ps1` in the background; wait for its notification. Report failures with their output.

- [ ] **Step 3:** In the running app (`tools\devtools.ps1 start`, empty profile, NDI off): make a slide block, switch to Reflow, type, Ctrl+Enter, Backspace merge, Up/Down, hide, undo several times, close and reopen. Take a screenshot and read it. Check the log for errors. Stop the app. Say which input was synthetic.

- [ ] **Step 4:** Commit: `docs: reflow view in the slide block editor`

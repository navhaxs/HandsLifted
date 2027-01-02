# One Undo History for the Slide Block Editor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** In a slide block editor window, slide editor edits and window-level steps (add, delete, move, Apply theme) share one undo history, and undo or redo selects the slide it changed.

**Architecture:** `CustomSlideEditHistories` can be told that a window has a shared `UndoStack`; recorders made for that window record on it. A recorder on a shared stack never clears it, and steps merge only within one recorder. The block window captures its slide list before each undo or redo and selects what changed afterwards, so no action type needs to know about selection.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, ReactiveUI, MSTest

**Spec:** `docs/superpowers/specs/2027-01-01-slide-block-reflow-design.md`, section "One undo history" (stage 1 of 3). Stages 2 (Reflow view) and 3 (Fit) get their own plans.

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shellouts.
- No changes to `HandsLiftedApp.Data`, `HandsLiftedApp.Rendering` or any file format.
- Other editor windows keep one history per slide. Existing tests for them must pass unchanged.
- Never set or override `NUGET_PACKAGES`. Never write to `H:` or `D:`.
- Tests: `tools\test.ps1 -Project <Tests|UiTests> -Filter <name>`, in the foreground with a timeout. No unfiltered `dotnet test`, no hand-written wait loops.
- Launch the app only through `tools\devtools.ps1` with its empty profile, with NDI off.
- Commit messages end with `Co-Authored-By: Claude Sonnet 5.6 <noreply@anthropic.com>`. Do not push.

---

### Task 1: Recorders that share a stack

**Files:**
- Modify: `HandsLiftedApp.Core/Undo/CustomSlideEditRecorder.cs`
- Modify: `HandsLiftedApp.Core/Undo/CustomSlideEditHistories.cs`
- Test: `HandsLiftedApp.Tests/Undo/SharedSlideHistoryTests.cs` (new)

**Produces:**
- `new CustomSlideEditRecorder(UndoStack stack, CustomSlide slide, bool sharedStack = false)`
- `CustomSlideEditHistories.UseSharedStack(TopLevel window, UndoStack stack)`

- [ ] **Step 1: Write the tests**

```csharp
using System;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class SharedSlideHistoryTests
{
    private static CustomSlide Slide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = text, X = 10, Y = 10, Width = 400, Height = 200 });
        return slide;
    }

    private static TextElement Box(CustomSlide slide) => (TextElement)slide.SlideElements[0];

    [TestMethod]
    public Task EditsOfTwoSlides_UndoInOrder() => DispatcherTestThread.Run(() =>
    {
        var stack = new UndoStack();
        CustomSlide a = Slide("a"), b = Slide("b");
        using var ra = new CustomSlideEditRecorder(stack, a, sharedStack: true);
        using var rb = new CustomSlideEditRecorder(stack, b, sharedStack: true);

        Box(a).Text = "a2";
        Box(b).Text = "b2";

        stack.Undo();
        Assert.AreEqual(("a2", "b"), (Box(a).Text, Box(b).Text));
        stack.Undo();
        Assert.AreEqual(("a", "b"), (Box(a).Text, Box(b).Text));
        stack.Redo();
        stack.Redo();
        Assert.AreEqual(("a2", "b2"), (Box(a).Text, Box(b).Text));
        return Task.CompletedTask;
    });

    // both are "Edit Text" of element 0, well inside the merge window
    [TestMethod]
    public Task QuickEditsOfTwoSlides_DoNotMerge() => DispatcherTestThread.Run(() =>
    {
        var clock = new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var stack = new UndoStack(() => clock, TimeSpan.FromSeconds(1.5));
        CustomSlide a = Slide("a"), b = Slide("b");
        using var ra = new CustomSlideEditRecorder(stack, a, sharedStack: true);
        using var rb = new CustomSlideEditRecorder(stack, b, sharedStack: true);

        Box(a).Text = "a2";
        Box(b).Text = "b2";
        stack.Undo();

        Assert.AreEqual("a2", Box(a).Text, "the second slide's step swallowed the first's");
        Assert.AreEqual("b", Box(b).Text);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ExternalEdit_KeepsTheSharedHistory_AndRefreshesTheBaseline() => DispatcherTestThread.Run(() =>
    {
        var stack = new UndoStack();
        var slide = Slide("one");
        using var recorder = new CustomSlideEditRecorder(stack, slide, sharedStack: true);
        Box(slide).Text = "typed";

        var action = ApplyThemeAction.Run(new[] { slide }, s => Box(s).X = 300, out _);
        stack.Record(action!);
        Box(slide).Text = "after";

        stack.Undo();
        Assert.AreEqual(("typed", 300), (Box(slide).Text, Box(slide).X));
        stack.Undo();
        Assert.AreEqual(("typed", 10), (Box(slide).Text, Box(slide).X));
        stack.Undo();
        Assert.AreEqual("one", Box(slide).Text);
        return Task.CompletedTask;
    });
}
```

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SharedSlideHistory`. Expected: build error, no `sharedStack` parameter.

- [ ] **Step 3: Implement the recorder.** Add a field and parameter:

```csharp
private readonly bool _sharedStack;

public CustomSlideEditRecorder(UndoStack stack, CustomSlide slide, bool sharedStack = false)
{
    _stack = stack;
    _slide = slide;
    _sharedStack = sharedStack;
    // rest unchanged
```

In `OnChanged`, replace the external-edit branch:

```csharp
if (ExternalSlideEdit.IsEditing(_slide))
{
    // Not this editor's edit. A history of this slide alone holds whole-slide states that would take it
    // back, so drop them. A shared history also holds the step that made this change, in order.
    _last = SlideSnapshot.Of(_slide);
    if (!_sharedStack) _stack.Clear();
    return;
}
```

In `SlideStateAction.TryMerge`, make the first line:

```csharp
// _write is bound to one recorder: steps of different slides never merge
if (next is not SlideStateAction n || !n._write.Equals(_write) || n._elements != _elements) return false;
```

- [ ] **Step 4: Implement the histories.** `CustomSlideEditHistory` takes the stack:

```csharp
internal CustomSlideEditHistory(CustomSlide slide, UndoStack? shared)
{
    Stack = shared ?? new UndoStack();
    _recorder = new CustomSlideEditRecorder(Stack, slide, sharedStack: shared != null);
}
```

In `CustomSlideEditHistories`:

```csharp
private static readonly ConditionalWeakTable<TopLevel, UndoStack> SharedStacks = new();

/// <summary>Every slide edited in <paramref name="window"/> records on the window's own history.</summary>
public static void UseSharedStack(TopLevel window, UndoStack stack) => SharedStacks.AddOrUpdate(window, stack);
```

and in `Get`, replace the construction with:

```csharp
SharedStacks.TryGetValue(window, out var shared);
history = new CustomSlideEditHistory(slide, shared);
```

- [ ] **Step 5: Run** `tools\test.ps1 -Project Tests -Filter "SharedSlideHistory|CustomSlideEdit|ApplyTheme|ThemeEdit|InlineText"`. Expected: pass.
- [ ] **Step 6: Commit** `feat: slide edit recorders can share an undo stack`

### Task 2: The block window uses one history

**Files:**
- Modify: `HandsLiftedApp.Core/Views/Editors/SlideBlockEditorWindow.axaml.cs`
- Modify: `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/CustomSlideEditor.axaml.cs`
- Test: `HandsLiftedApp.UiTests/SlideBlockEditorUiTests.cs`

**Consumes:** `CustomSlideEditHistories.UseSharedStack`.

- [ ] **Step 1: Write the tests** in `SlideBlockEditorUiTests`, using its existing helpers:

```csharp
[TestMethod]
public Task SlideEditorAndWindowSteps_ShareOneHistory() => HeadlessSession.Run(() =>
    WithThemes((dir, _) =>
    {
        var block = TwoSlideBlock(dir);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)window.DataContext!;

        FirstBox(block, 0).X = 300;                       // the open slide editor's edit
        GroupSlideEdits.RemoveAt(vm.Editing, 1, "Delete Slide", regenerate: false);
        UiTestHelpers.Settle();

        var undo = window.FindByText<Button>("Undo")!;
        window.Click(undo);
        Assert.AreEqual(2, block.Items.Count, "the delete was not undone first");
        Assert.AreEqual(300, FirstBox(block, 0).X);
        window.Click(undo);
        Assert.AreEqual(20, FirstBox(block, 0).X, "the window's button did not undo the slide edit");
        Assert.IsFalse(vm.UndoStack.CanUndo);
        window.Close();
    }));

[TestMethod]
public Task WindowUndo_WhileTypingOnTheSlide_UndoesTheTyping() => HeadlessSession.Run(() =>
    WithThemes((dir, _) =>
    {
        var block = TwoSlideBlock(dir);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        var designer = window.GetVisualDescendants().OfType<CustomSlideDesigner>().First();
        FirstBox(block, 0).X = 300;
        designer.BeginEdit(FirstBox(block, 0), selectAll: true);
        UiTestHelpers.Settle();
        window.KeyTextInput("typed");
        UiTestHelpers.Settle();

        window.Click(window.FindByText<Button>("Undo")!);

        Assert.IsFalse(designer.IsEditing);
        Assert.AreEqual("Line 1", FirstBox(block, 0).Text);
        Assert.AreEqual(300, FirstBox(block, 0).X, "undo skipped the typing and took the step before it");
        window.Close();
    }));
```

Add `using HandsLiftedApp.Core.Undo;` if missing.

- [ ] **Step 2: Run** `tools\test.ps1 -Project UiTests -Filter SlideBlockEditor`. Expected: the two new tests fail.

- [ ] **Step 3: Implement.** In `CustomSlideEditor`, change `private void CommitInlineEdit()` to `internal void CommitInlineEdit()`.

In `SlideBlockEditorWindow.OnDataContextChanged`, inside the `if`:

```csharp
// one history: the slide editor records on the same stack as the window's own steps
CustomSlideEditHistories.UseSharedStack(this, vm.UndoStack);
```

Replace the two button handlers:

```csharp
private void UndoButton_OnClick(object? sender, RoutedEventArgs e)
{
    CommitTyping();
    (DataContext as SlideBlockEditorViewModel)?.UndoStack.Undo();
}

private void RedoButton_OnClick(object? sender, RoutedEventArgs e)
{
    CommitTyping();
    (DataContext as SlideBlockEditorViewModel)?.UndoStack.Redo();
}

// the buttons take no focus, so an open text box on the slide has not been written yet
private void CommitTyping()
{
    foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.CommitInlineEdit();
}
```

Add `using HandsLiftedApp.Core.Undo;`. In `ApplyTheme`, change the comment above the final focus call to
`// so that Ctrl+Z still reaches this window's history (the ListBox itself takes no focus; its selected item does)`.

- [ ] **Step 4: Run** `tools\test.ps1 -Project UiTests -Filter "SlideBlock|CustomSlide"`. Expected: pass, including the existing Apply theme tests.
- [ ] **Step 5: Commit** `feat: one undo history in the slide block editor`

### Task 3: Undo selects the slide it changed

**Files:**
- Create: `HandsLiftedApp.Core/Undo/SlideStepSelection.cs`
- Modify: `HandsLiftedApp.Core/Undo/UndoStack.cs`
- Modify: `HandsLiftedApp.Core/Views/Editors/SlideBlockEditorWindow.axaml.cs`
- Test: `HandsLiftedApp.Tests/Undo/SlideStepSelectionTests.cs` (new), `HandsLiftedApp.UiTests/SlideBlockEditorUiTests.cs`

**Produces:**
- `UndoStack.Stepping` and `UndoStack.Stepped` (`event Action?`), raised around each undo and redo
- `SlideStepSelection.Capture(items)` and `SlideStepSelection.Changed(before, after) : int?`

- [ ] **Step 1: Write the unit tests**

```csharp
using System.Collections.Generic;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class SlideStepSelectionTests
{
    private static MediaGroupItem.SlideItem Slide()
    {
        var item = new MediaGroupItem.SlideItem();
        item.SlideData.SlideElements.Add(new TextElement { Text = "x" });
        return item;
    }

    private static int? After(List<MediaGroupItem.GroupItem> items, System.Action edit)
    {
        var before = SlideStepSelection.Capture(items);
        edit();
        return SlideStepSelection.Changed(before, SlideStepSelection.Capture(items));
    }

    [TestMethod]
    public Task FindsWhatAStepChanged() => DispatcherTestThread.Run(() =>
    {
        MediaGroupItem.SlideItem a = Slide(), b = Slide(), c = Slide();
        var items = new List<MediaGroupItem.GroupItem> { a, b, c };

        Assert.IsNull(After(items, () => { }));
        Assert.AreEqual(1, After(items, () => ((TextElement)b.SlideData.SlideElements[0]).Text = "y"));
        Assert.AreEqual(2, After(items, () => c.IsHidden = true));
        Assert.AreEqual(1, After(items, () => items.Insert(1, Slide())), "added");
        Assert.AreEqual(1, After(items, () => items.RemoveAt(1)), "removed");
        Assert.AreEqual(1, After(items, () => items.RemoveAt(2)), "removed the last");
        items.Add(c);                                     // a, b, c
        Assert.AreEqual(2, After(items, () => { items.RemoveAt(0); items.Add(a); }), "moved to the end");
        return Task.CompletedTask;
    });
}
```

- [ ] **Step 2: Implement `SlideStepSelection`**

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>Which slide an undo or redo changed, found by comparing the slide list before and after it.</summary>
    internal static class SlideStepSelection
    {
        internal sealed record Row(MediaGroupItem.GroupItem Item, (bool Hidden, object? Content) State);

        public static IReadOnlyList<Row> Capture(IEnumerable<MediaGroupItem.GroupItem> items) =>
            items.Select(item => new Row(item, (item.IsHidden, item switch
            {
                MediaGroupItem.SlideItem s => SlideSnapshot.Of(s.SlideData),
                MediaGroupItem.MediaItem m => (object?)m.SourceMediaFilePath,
                _ => null,
            }))).ToList();

        /// <returns>The index in <paramref name="after"/> to show, or null to leave the selection alone.</returns>
        public static int? Changed(IReadOnlyList<Row> before, IReadOnlyList<Row> after)
        {
            var old = before.Select((row, index) => (row, index))
                .ToDictionary(x => x.row.Item, x => (x.row.State, x.index));

            for (var i = 0; i < after.Count; i++)
                if (!old.TryGetValue(after[i].Item, out var was) || !was.State.Equals(after[i].State))
                    return i;

            if (before.Count > after.Count)
            {
                if (after.Count == 0) return null;
                var kept = after.Select(r => r.Item).ToHashSet();
                for (var i = 0; i < before.Count; i++)
                    if (!kept.Contains(before[i].Item))
                        return Math.Min(i, after.Count - 1);
            }

            // only the order changed: the slide that travelled furthest
            int? moved = null;
            var far = 0;
            for (var i = 0; i < after.Count; i++)
            {
                var distance = Math.Abs(old[after[i].Item].index - i);
                if (distance <= far) continue;
                far = distance;
                moved = i;
            }

            return moved;
        }
    }
}
```

- [ ] **Step 3: Add the events to `UndoStack`**

```csharp
/// <summary>Raised around every undo and redo that runs, so a view can follow what it changed.</summary>
public event Action? Stepping;
public event Action? Stepped;
```

In both `Undo` and `Redo`: `Stepping?.Invoke();` immediately before `var action = ...`, and `Stepped?.Invoke();` immediately after `AfterApply();`.

- [ ] **Step 4: Run** `tools\test.ps1 -Project Tests -Filter "SlideStepSelection|UndoStack"`. Expected: pass.

- [ ] **Step 5: Write the UI test**

```csharp
[TestMethod]
public Task Undo_ShowsTheSlideItChanged() => HeadlessSession.Run(() =>
    WithThemes((dir, _) =>
    {
        var block = TwoSlideBlock(dir);
        var window = SlideBlockEditorWindow.Open(block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)window.DataContext!;
        MediaGroupItemEditor.SelectItemIn(window, 1);
        UiTestHelpers.Settle();
        FirstBox(block, 1).X = 300;
        MediaGroupItemEditor.SelectItemIn(window, 0);
        UiTestHelpers.Settle();

        window.Click(window.FindByText<Button>("Undo")!);
        UiTestHelpers.Settle();

        Assert.AreEqual(1, Strip(window).SelectedIndex);
        Assert.AreEqual(20, FirstBox(block, 1).X);
        // a second Ctrl+Z / Ctrl+Y must still reach the window from the newly shown slide
        window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
        UiTestHelpers.Settle();
        Assert.AreEqual(300, FirstBox(block, 1).X);
        window.Close();
    }));
```

- [ ] **Step 6: Wire the window.** Add a field and, in `OnDataContextChanged` after `UseSharedStack`:

```csharp
private IReadOnlyList<SlideStepSelection.Row>? _beforeStep;

vm.UndoStack.Stepping += () => _beforeStep = SlideStepSelection.Capture(vm.Block.Items);
vm.UndoStack.Stepped += () => ShowChangedSlide(vm);
```

```csharp
private void ShowChangedSlide(SlideBlockEditorViewModel vm)
{
    if (_beforeStep == null) return;
    var index = SlideStepSelection.Changed(_beforeStep, SlideStepSelection.Capture(vm.Block.Items));
    _beforeStep = null;

    var strip = Editor.FindControl<ListBox>("Thumbstrip");
    if (index == null || strip == null || strip.SelectedIndex == index) return;

    Editor.SelectItem(index.Value);
    // the focused control may have gone with the old slide: keep Ctrl+Z coming here
    Avalonia.Threading.Dispatcher.UIThread.Post(() => strip.ContainerFromIndex(index.Value)?.Focus(),
        Avalonia.Threading.DispatcherPriority.Loaded);
}
```

The stack belongs to the view model, which belongs to this window, so the subscriptions need no removal.

- [ ] **Step 7: Run** `tools\test.ps1 -Project UiTests -Filter "SlideBlock|CustomSlide"`. Expected: pass.
- [ ] **Step 8: Commit** `feat: undo in the block editor shows the slide it changed`

### Task 4: Docs and a check in the running app

**Files:**
- Modify: `CLAUDE.md`

- [ ] **Step 1: Update `CLAUDE.md`.**
  - In "Undo / redo", change the scopes sentence to: one `UndoStack` per scope: the playlist, and one per editor window (song editor, slide block editor, theme designer; other slide editor windows keep one per custom slide).
  - In "Slide blocks", after the "Changing a slide from outside its editor" bullet, add: **One history.** The block window calls `CustomSlideEditHistories.UseSharedStack`, so slide editor edits and window steps are on one stack. Any step that changes a slide from outside the editor must write inside `ExternalSlideEdit.Begin` (the recorder then only refreshes its baseline), or the recorder records it a second time or against a stale state. `UndoStack.Stepping` / `Stepped` drive "undo selects the changed slide" (`SlideStepSelection`).
  - In that same section, correct "(inside the scope it drops its history instead)" to say this is for per-slide histories only.
- [ ] **Step 2: Run** `tools\test.ps1` (all projects). Expected: pass.
- [ ] **Step 3: Check in the app** with `tools\devtools.ps1 start`: make a slide block with two slides; move a box on slide 2, select slide 1, delete it, press Undo twice; confirm each undo shows the right slide, and the slide toolbar's undo button tooltip names the same step as the window's. `tools\devtools.ps1 stop`.
- [ ] **Step 4: Commit** `docs: one undo history in the slide block editor`

# Slide multi-select (marks) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Shift/ctrl-click "marks" several slides in a media group's thumbnail strip without changing the active slide; the marking drives the context menu (Delete, Duplicate) and drag-to-move, each as one undo step.

**Architecture:** A small app-wide `SlideMarks` object holds the owning group's UUID and a set of `Slide` references, kept separate from the ListBox selection (which *is* the active slide). `SlideThumbnailBehavior` handles modifiers and drag; menu commands and drop resolve "marked slides, or just this one". Batch undo actions (`Remove/Insert/MoveGroupSlidesAction`) edit `Items` once and regenerate once.

**Tech Stack:** C# / Avalonia 12.1.1 / ReactiveUI / MSTest (`HandsLiftedApp.Tests`, headless `HandsLiftedApp.UiTests`).

**Spec:** `docs/superpowers/specs/2026-11-27-slide-multi-select-design.md`

## Global Constraints

- Work only in the worktree `C:\Users\Jeremy\RiderProjects\HandsLifted\.claude\worktrees\slide-multi-select` (branch `worktree-slide-multi-select`). Never edit the main checkout.
- Marking, and any menu/drag on marks, must never change `SelectedSlideIndex`, the playlist selection or the projector, except where a moved/deleted slide *is* the active one (existing rules).
- Marks are NOT undoable and are never restored by undo/redo, only pruned. Every executed multi action clears the marks afterwards.
- One user action = one undo step (transaction for cross-group). Edit `Items` in place; never swap the collection.
- Marks hold `Slide` references, never indices. `Items` index == `Slides` index is the existing inherited assumption: keep the `index < group.Items.Count` guard.
- Only `MediaGroupItem and IItemInstance` groups take part; songs/scripture/logo behave exactly as today. No keyboard shortcuts. No cross-group marks.
- Avalonia 12: never `(Window)VisualRoot`; do not resolve a Window from inside the context-menu popup via `TopLevel.GetTopLevel`.
- Log text uses "-" never an em dash. No `find`/`grep` shell-outs (use Glob/Grep). Tests: `tools\test.ps1 -Project Tests -Filter <Name>` / `-Project UiTests`. UI thread only; tests touching `ReactiveObject`s run in `DispatcherTestThread.Run(...)`; call `UndoStack.Clear()` after test setup.
- Every commit message ends with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Review Focus

1. A marked slide removed by another path (undo of a delete, re-import, group rebuilt): no stale references; `Resolve` for a slide not in the group returns just that slide. (Task 1)
2. Shift-click whose anchor was removed or lives in another group: falls back to the active slide, else the clicked slide. (Task 1)
3. Right-click on an unmarked slide while marks exist: marks cleared, menu acts on that slide only; right-click never navigates. (Tasks 3, 4)
4. Left click on a marked slide with no drag: navigates and clears marks; shift/ctrl click never navigates; `_isDragging` state resets after a drag so the next click works. (Task 3)
5. Drop in a gap adjacent to/inside the marked run, or move of everything to where it already is: no-op, no undo step, marks kept. Deleting *all* slides of a group, and deleting the active/projected slide, then undo. (Tasks 2, 5)

---

## File Structure

- Create `HandsLiftedApp.Core/Models/UI/SlideMarks.cs`: marks state + `MarkModifier` enum.
- Create `HandsLiftedApp.Core/Undo/GroupSlideBatchActions.cs`: the three batch actions + pure `ComputeOrder`.
- Modify `HandsLiftedApp.Core/Undo/GroupSlideActions.cs`: `GroupSlideEdits` range overloads.
- Create `HandsLiftedApp.Core/Services/SlideMoveService.cs`: the drop handler logic extracted from `MainViewModel` so it is testable.
- Modify `HandsLiftedApp.Controls/Behaviours/SlideThumbnailBehavior.cs`, `HandsLiftedApp.Controls/ListBoxItem.axaml`, `HandsLiftedApp.Controls/SlideDragDropCustomDataFormat.cs`, `HandsLiftedApp.Core/Models/UI/MoveSlideCommand.cs`, `HandsLiftedApp.Core/Views/ItemSlidesView.axaml.cs`, `HandsLiftedApp.Core/ViewModels/MainViewModel.cs`.
- Tests: `HandsLiftedApp.Tests/Models/UI/SlideMarksTests.cs`, `HandsLiftedApp.Tests/Undo/GroupSlideBatchActionsTests.cs`, `HandsLiftedApp.Tests/Services/SlideMoveServiceTests.cs`, `HandsLiftedApp.Tests/ViewModels/SlideMenuCommandsTests.cs`, `HandsLiftedApp.UiTests/SlideMarksUiTests.cs` (+ helper in `Support/UiTestHelpers.cs`).

Test helper used by Tasks 1, 4, 5 (copy into each test class): a group whose `Slides` exist without files:
```csharp
static MediaGroupItemInstance SlideGroup(PlaylistInstance p, int n)   // n CustomSlide-backed items
{ var g = new MediaGroupItemInstance(p) { Title = "G" };
  for (var i = 0; i < n; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
  p.Items.Add(g); g.GenerateSlides(); p.UndoStack.Clear(); return g; }
```
(`CustomSlide` is in `HandsLiftedApp.Data.Data.Models.Slides`.) `SlideItem` slides have stable identity, so `g.Slides[i]` survives regeneration.

---

### Task 1: `SlideMarks` state

**Files:** Create `HandsLiftedApp.Core/Models/UI/SlideMarks.cs`; Test `HandsLiftedApp.Tests/Models/UI/SlideMarksTests.cs`

**Interfaces:**
- Produces (namespace `HandsLiftedApp.Core.Models.UI`):
```csharp
public enum MarkModifier { None, Ctrl, Shift }
public sealed class SlideMarks : ReactiveObject
{
    public static SlideMarks Instance { get; }
    public SlideMarks();                                   // public so tests get a fresh one
    public Guid? OwnerGroupId { get; }
    public int Count { get; }                              // raises PropertyChanged
    public bool IsMultiple { get; }                        // Count > 1
    public string DeleteHeader { get; }                    // Count > 1 ? $"Delete {Count} slides" : "Delete item"
    public string DuplicateHeader { get; }                 // Count > 1 ? $"Duplicate {Count} slides" : "Duplicate"
    public int Version { get; }                            // bumped on every change; behavior listens to PropertyChanged
    public bool IsMarked(Slide slide);
    public void Click(Slide slide, MediaGroupItem group, MarkModifier modifier);
    public IReadOnlyList<Slide> Resolve(Slide slide, MediaGroupItem group);          // marked slides in Slides order if slide is marked in group, else [slide]
    public IReadOnlyList<int> ResolveIndices(Slide slide, MediaGroupItem group);     // ascending indices into group.Items; drops indices >= Items.Count and slides not in Slides
    public void Clear();
}
```
- Consumes: `IItemInstance.Slides`/`SelectedSlideIndex` (cast `group as IItemInstance`), `MediaGroupItem.UUID`/`Items`, `GroupSlideEdits.PlaylistOf`.

- [ ] **Step 1: Write failing tests** in `SlideMarksTests` (inside `DispatcherTestThread.Run`), using `SlideGroup(p, 6)` and `new SlideMarks()`:
  - `Plain_Click_ClearsMarks_AndSetsAnchor`: ctrl-mark 1 and 3, then `Click(s[5], g, None)` -> `Count == 0`, `IsMarked(s[1]) == false`.
  - `Ctrl_Toggles`: ctrl 1, ctrl 3 -> Count 2; ctrl 1 again -> Count 1, only 3 marked.
  - `Shift_MarksInclusiveRange_FromPlainClickAnchor`: plain s[1], shift s[3] -> marked {1,2,3}; shift s[0] -> marked {0,1} (replaces, anchor stays 1).
  - `Shift_WithNoAnchor_UsesActiveSlide`: `g.SelectedSlideIndex = 2` (fresh marks), shift s[4] -> {2,3,4}; with `SelectedSlideIndex = -1` -> {4} only.
  - `Click_InAnotherGroup_ClearsFirstGroup`: ctrl in g1, ctrl in g2 -> `OwnerGroupId == g2.UUID`, g1 slides not marked.
  - `Resolve_UnmarkedSlide_ReturnsJustThatSlide_MarkedReturnsWholeMarkingInOrder`; `Resolve_SlideNotInGroup_ReturnsJustThatSlide`.
  - `ResolveIndices_AreAscendingItemsIndices`: mark 3 then 1 -> `[1,3]`.
  - `Prune_WhenMarkedSlideRemoved`: mark {1,2}, `GroupSlideEdits.RemoveAt(g, 1)` -> `Count == 1`; remove the last marked -> `OwnerGroupId == null`.
  - `Marks_SurviveReorder`: mark {1}, `GroupSlideEdits.Move(g, 1, 4)` -> `IsMarked(s[1])` still true.
  - `Clear_Resets_And_RaisesPropertyChanged`; `Headers_ReflectCount` (`"Delete item"` at 0/1, `"Delete 3 slides"`, `"Duplicate 3 slides"`).
  - `Anchor_Removed_FallsBackToActiveSlide`: capture `s = g.Slides.ToList()`, plain-click `s[2]` (anchor), `GroupSlideEdits.RemoveAt(g, 2)`, set `g.SelectedSlideIndex = 0`, shift-click `s[4]` -> marked are the slides from index 0 through `s[4]`'s new index 3 (`s[0], s[1], s[3], s[4]`).

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SlideMarksTests`. Expected: build FAIL (`SlideMarks` undefined).

- [ ] **Step 3: Implement `SlideMarks`.** Keep marks in an ordered `List<Slide>`; on owner set/clear subscribe/unsubscribe the owner's `Slides` `CollectionChanged` and prune removed slides (and clear when empty or when the owner is no longer in a playlist per `GroupSlideEdits.PlaylistOf`). `Click` per spec ("Marks state"): plain clears and sets anchor; ctrl toggles; shift replaces with the inclusive `Slides`-order range from anchor (fallback: active slide at `SelectedSlideIndex`, else the clicked slide); owner mismatch clears first. Anchor not in `Slides` anymore counts as no anchor. `Version` bump + `RaisePropertyChanged` for `Count`, `IsMultiple`, `DeleteHeader`, `DuplicateHeader`, `Version` on every change.

- [ ] **Step 4: Run** the same filter. Expected: PASS.

- [ ] **Step 5: Commit** `feat: SlideMarks state for slide multi-select` (add the two files).

---

### Task 2: Batch undo actions

**Files:** Create `HandsLiftedApp.Core/Undo/GroupSlideBatchActions.cs`; Modify `HandsLiftedApp.Core/Undo/GroupSlideActions.cs` (`GroupSlideEdits`); Test `HandsLiftedApp.Tests/Undo/GroupSlideBatchActionsTests.cs`

**Interfaces:**
- Produces on `GroupSlideEdits`:
```csharp
public static void RemoveRange(MediaGroupItem group, IReadOnlyList<int> indices, string description = "Delete Slides", bool regenerate = true);
public static void InsertRange(MediaGroupItem group, int index, IReadOnlyList<MediaGroupItem.GroupItem> items, string description = "Add Slides", bool regenerate = true);
public static bool MoveRange(MediaGroupItem group, IReadOnlyList<int> fromIndices, int gap, string description = "Move Slides", bool regenerate = true);  // false (and no step pushed) if the result is the identity order
```
- Produces `internal static int[] GroupSlideBatch.ComputeOrder(int count, IReadOnlyList<int> sortedFrom, int gap)`: `order[newIndex] = oldIndex`. `gap` is an insertion point in ORIGINAL index space (0..count): the moved slides land as one contiguous block, in their original relative order, where that gap is. Target position in the remaining list = `gap - (count of sortedFrom < gap)`.
- Classes `RemoveGroupSlidesAction`, `InsertGroupSlidesAction`, `MoveGroupSlidesAction` derive `GroupSlideAction` (so they are `IPositionalAction`, group found by UUID, regenerate once per Do/Undo).

- [ ] **Step 1: Write failing tests** (`Group(p,"G","A","B","C","D")`-style helper and `Paths(g)` as in `GroupSlideActionsTests`; `p.UndoStack.Clear()` after setup):
  - `ComputeOrder`: `(4,[0],3) -> [1,2,0,3]`; `(4,[3],1) -> [0,3,1,2]`; `(4,[1,2],4) -> [0,3,1,2]`; `(4,[0,2],1) -> [0,2,1,3]`; `(4,[1],1)` and `(4,[1],2) -> [0,1,2,3]` (identity); `(4,[0,1,2,3],0)` identity.
  - `RemoveRange_UndoRestoresEachAtItsPosition_RedoRemovesAgain`: remove `[0,2]` from A,B,C,D -> `"B,D"`; Undo -> `"A,B,C,D"`; Redo -> `"B,D"`; one `Undo` call is enough (single step, `UndoStack` has exactly one entry).
  - `RemoveRange_AllSlides_LeavesEmptyGroup_UndoRestores`.
  - `RemoveRange_IncludingSelectedSlide_UndoReselectsIt`: `SelectedSlideIndex = 2` on `SlideGroup`, remove `[1,2]`, undo -> `SelectedSlideIndex == 2`; remove `[0]` while 2 selected -> selection follows the same `Slide` reference after removal.
  - `InsertRange_InsertsContiguousBlock_UndoRemovesBlock_RedoRestores` (clamps `index` past the end).
  - `MoveRange_ForwardBackAndBlock`: results `"B,C,A,D"`, `"A,D,B,C"`, `"A,D,B,C"` for the three first ComputeOrder cases; Undo returns `"A,B,C,D"`; Redo re-applies.
  - `MoveRange_Identity_PushesNoUndoStep`: `p.UndoStack.CanUndo == false` after `MoveRange(g,[1],1)`.
  - `BatchActions_SurviveGroupRebuiltBetweenUndoAndRedo`: follow the pattern of the existing rebuilt-group test in `GroupSlideActionsTests` for `RemoveRange`.
  - `BatchActions_RegenerateOncePerDo`: assert `g.Slides` ends consistent with `Items` for a `SlideGroup` (no fake-path slides) after Do/Undo/Redo.

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter GroupSlideBatchActionsTests`. Expected: build FAIL.

- [ ] **Step 3: Implement** the three actions in the new file (mirror the single-slide actions in `GroupSlideActions.cs`: `DoCore`/`UndoCore`/`AfterUndo`, `ItemAt` range guard, in-place `Items.Insert/RemoveAt/Move`). Remove: store removed items per index; remove descending; undo inserts ascending; `AfterUndo` restores `SelectedSlideIndex` to the original index if the previously selected index was among the removed (same rule as `RemoveGroupSlideAction`). Move: compute `order` from indices only (no object references, so it survives a rebuilt group); apply with in-place `Items.Move` calls; undo applies the inverse order. Add the three `GroupSlideEdits` wrappers via the existing `Run(...)`; `MoveRange` returns early on identity. Sort/dedupe `indices` defensively.

- [ ] **Step 4: Run** the filter, then the whole `GroupSlideActionsTests`. Expected: PASS.

- [ ] **Step 5: Commit** `feat: batch undo actions for slides in a group`.

---

### Task 3: Modifier clicks, marked visual, drag source

**Files:** Modify `HandsLiftedApp.Controls/Behaviours/SlideThumbnailBehavior.cs`, `HandsLiftedApp.Controls/ListBoxItem.axaml`, `HandsLiftedApp.Controls/SlideDragDropCustomDataFormat.cs`; Create `HandsLiftedApp.UiTests/SlideMarksUiTests.cs`; Modify `HandsLiftedApp.UiTests/Support/UiTestHelpers.cs`

**Interfaces:**
- Consumes: Task 1 `SlideMarks.Instance` (`Click`, `Resolve`, `ResolveIndices`, `IsMarked`, `Clear`, `PropertyChanged`).
- Produces: `SlideDragDropCustomDataFormat.SourceSlideIndices` (`IReadOnlyList<int>`, ascending, always populated; `SourceSlideIndex` stays = first index). `UiTestHelpers.ClickWith(this Window window, Control target, RawInputModifiers modifiers)` and `RightClick(this Window, Control)`.

- [ ] **Step 1: Write failing UI tests** in `SlideMarksUiTests` (`HeadlessSession.Run`, `UiTestHelpers.OpenMainWindow()`; build a `MediaGroupItemInstance` of 5 `SlideItem`/`CustomSlide` items, add to `vm.Playlist.Items`, `g.GenerateSlides()`, `UiTestHelpers.Settle()`; reset `SlideMarks.Instance.Clear()` first; click each slide's `PART_Border` found via the `ListBoxItem`s):
  - `ShiftClick_MarksRange_WithoutChangingActiveSlide`: plain-click slide 1 (active index 1), `ClickWith(slide 3, Shift)` -> `SlideMarks.Instance.Count == 3`, `g.SelectedSlideIndex == 1`.
  - `CtrlClick_Toggles_NoNavigation`: `SelectedSlideIndex` unchanged, marked `ListBoxItem`s carry class `marked` (`Classes.Contains("marked")`).
  - `PlainClick_NavigatesAndClearsMarks`: after marking, plain click slide 4 -> `SelectedSlideIndex == 4`, `Count == 0`, no `marked` classes.
  - `RightClick_OnUnmarkedSlide_ClearsMarks_AndDoesNotNavigate`: `SelectedSlideIndex` unchanged.
  - `Advancing_ByMessage_LeavesMarksAlone`: send `NavigateToSlideReferenceAction` for slide 0 -> marks unchanged.
  - Save `window.Screenshot("slide-marks")` in the first test; READ it.

- [ ] **Step 2: Run** `tools\test.ps1 -Project UiTests -Filter SlideMarksUiTests`. Expected: FAIL (`ClickWith` missing / marks not set).

- [ ] **Step 3: Implement.**
  - `UiTestHelpers`: `ClickWith` = `Click` with `window.MouseDown(p, MouseButton.Left, modifiers)`; `RightClick` with `MouseButton.Right`.
  - `SlideThumbnailBehavior`: record the pressed button and `KeyModifiers` on press; keep `e.Handled = true`. On left release and no drag started: map `KeyModifiers.Shift` -> `Shift`, `Control`/`Meta` -> `Ctrl`, else `None`; call `SlideMarks.Instance.Click(slide, group, modifier)` (only when `group` is `MediaGroupItem and IItemInstance`), and send `NavigateToSlideReferenceAction` **only for `None`**. Right press: if the slide is unmarked call `SlideMarks.Instance.Clear()`; right release does nothing (never navigates). Drag start only for a left press: if the slide is marked use `ResolveIndices`; if unmarked and marks exist, `Clear()` first; fill `SourceSlideIndices`. Non-media-group items keep today's single-index behaviour exactly. Fix the existing detach bug (`source.PointerReleased +=` in `OnDetaching` must be `-=`). Keep the marked class in sync: on `SlideMarks.Instance.PropertyChanged`, `DataContextChanged` and attach, set `Classes.Set("marked", IsMarked(slide))` on the nearest `ListBoxItem` (resolve lazily; unsubscribe in `OnDetaching`).
  - `ListBoxItem.axaml`: add a hidden badge `Border Name="PART_MarkedBadge"` (small check icon, top-right of `PART_Thumbnail`'s grid, `IsVisible=False`) and styles `ListBoxItem.marked /template/ Border#PART_Border` (semi-transparent accent fill + 4px border in a blue that is neither `#c43e1c` nor `#724bab`) and `ListBoxItem.marked /template/ Border#PART_MarkedBadge` (`IsVisible=True`). Active + marked shows both (selected style wins on border colour; tint stays).
  - `SlideDragDropCustomDataFormat`: add `SourceSlideIndices`.

- [ ] **Step 4: Run** the UiTests filter, then `tools\test.ps1 -Project UiTests`. Expected: PASS; read `slide-marks.png` and confirm the marked tint/badge is visible and distinct from the active border.

- [ ] **Step 5: Commit** `feat: shift/ctrl-click marks slides without navigating`.

---

### Task 4: Context menu acts on marks

**Files:** Modify `HandsLiftedApp.Core/ViewModels/MainViewModel.cs` (`DeleteSlideCommand`, `DuplicateSlideCommand`, a `Playlist` change hook), `HandsLiftedApp.Controls/ListBoxItem.axaml` (menu items); Test `HandsLiftedApp.Tests/ViewModels/SlideMenuCommandsTests.cs`, `HandsLiftedApp.UiTests/SlideMarksUiTests.cs`

**Interfaces:**
- Consumes: Task 1 `Resolve`/`ResolveIndices`/`Clear`/headers; Task 2 `GroupSlideEdits.RemoveRange`/`InsertRange`.
- Produces: commands keep the `ReadOnlyCollection<object>{slide, group}` parameter shape.

- [ ] **Step 1: Write failing tests.**
  - `SlideMenuCommandsTests` (`DispatcherTestThread.Run`, `new MainViewModel()` as `GroupSlideActionsTests` does, `SlideGroup(p, 5)`, `SlideMarks.Instance.Clear()` first):
    - `Delete_OnMarkedSlide_RemovesAllMarked_OneUndoStep`: ctrl-mark 1 and 3, execute `DeleteSlideCommand` with `(s[3], g)` -> `g.Items.Count == 3`; one `p.UndoStack.Undo()` -> 5 items; marks cleared after execute.
    - `Delete_OnUnmarkedSlide_DeletesOnlyThatOne`: marks {1,3}, parameter `(s[4], g)` -> 4 items.
    - `Delete_IncludingActiveSlide_UndoRestoresActive`: `SelectedSlideIndex = 3`, mark {3,4}, delete, undo -> `SelectedSlideIndex == 3`.
    - `Duplicate_MarkedRange_InsertsBlockAfterLastMarked_InOrder`: mark {0,2} of 5 `Media` items A..E style (use `Media` items with paths for identity) -> `"A,B,C,A,C,D,E"`; one undo -> original.
    - `Delete_MarkedSlides_ThenUndo_PrunesMarks_NoStaleReferences`.
    - `PlaylistReplaced_ClearsMarks`: mark, assign `vm.Playlist = new PlaylistInstance()` -> `Count == 0`.
  - UiTests: `ContextMenu_OnMarkedSlide_ShowsCountHeader_AndDeletes`: mark 3 slides, `lbi.ContextMenu!.Open(lbi)`, find the `MenuItem` whose `Header` is `"Delete 3 slides"`, invoke it (raise `MenuItem.ClickEvent` or `ClickInPopup`), assert `g.Items.Count` dropped by 3; `ChangeMedia`/`Edit` items are not visible when 3 are marked (check `IsVisible` of the item whose header is `"Change Media..."`). Screenshot the open menu and READ it.

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SlideMenuCommandsTests` and the UiTests filter. Expected: FAIL.

- [ ] **Step 3: Implement.** `DeleteSlideCommand`: `var indices = SlideMarks.Instance.ResolveIndices(slide, group)`; `GroupSlideEdits.RemoveRange(group, indices, indices.Count > 1 ? "Delete Slides" : "Delete Slide")`; then `SlideMarks.Instance.Clear()`. `DuplicateSlideCommand`: clone `group.Items[i].Clone()` for each resolved index, `InsertRange(group, indices.Max() + 1, clones, "Duplicate Slides"/"Duplicate Slide")`, clear marks. Both keep the `try/catch` + `Log.Error` shape. In `MainViewModel` add `this.WhenAnyValue(x => x.Playlist).Subscribe(_ => SlideMarks.Instance.Clear())`. In `ListBoxItem.axaml`: `Header` of the two items binds to `{Binding Source={x:Static ui:SlideMarks.Instance}, Path=DeleteHeader}` / `DuplicateHeader`; "Change Media..." and "Edit..." get `IsVisible` as a `MultiBinding` with `BoolConverters.And` of the existing converter binding and `{Binding Source={x:Static ui:SlideMarks.Instance}, Path=IsMultiple, Converter={x:Static BoolConverters.Not}}`. (The menu has two "Delete item" entries; only the slide one, bound to `isDuplicatableSlideConverter`, gets `DeleteHeader`; the Logo one keeps its text.)

- [ ] **Step 4: Run** both filters, then `tools\test.ps1`. Expected: PASS; read the menu screenshot.

- [ ] **Step 5: Commit** `feat: slide context menu delete/duplicate act on marked slides`.

---

### Task 5: Multi-slide drag and drop

**Files:** Create `HandsLiftedApp.Core/Services/SlideMoveService.cs`; Modify `HandsLiftedApp.Core/Models/UI/MoveSlideCommand.cs`, `HandsLiftedApp.Core/Views/ItemSlidesView.axaml.cs` (`SetupDnd` Drop), `HandsLiftedApp.Core/ViewModels/MainViewModel.cs` (the `Listen<MoveSlideCommand>` handler); Test `HandsLiftedApp.Tests/Services/SlideMoveServiceTests.cs`

**Interfaces:**
- Consumes: Task 2 `MoveRange`/`InsertRange`/`RemoveRange`; Task 3 `SourceSlideIndices`; Task 1 `SlideMarks.Instance.Clear()`.
- Produces: `MoveSlideCommand.SourceSlideIndices` (`IReadOnlyList<int>`; `SourceSlideIndex` kept as first); `public static class SlideMoveService { public static bool Execute(PlaylistInstance playlist, MoveSlideCommand command); }` returning false for a no-op or invalid command.

- [ ] **Step 1: Write failing tests** (`DispatcherTestThread.Run`; `Media` items with paths for identity; two groups via `Group(p,...)`; `UndoStack.Clear()` after setup):
  - Same group (`Items` A,B,C,D): `Execute` with `{SourceSlideIndices=[0], DestSlideIndex=3}` -> `"B,C,A,D"` (gap semantics: single == multi-of-one); `[3]` to gap 1 -> `"A,D,B,C"`; `[1,2]` to 4 -> `"A,D,B,C"`; `[0,2]` to 1 -> `"A,C,B,D"`.
  - `Execute_DropInsideOrAdjacentToMarkedRun_ReturnsFalse_NoUndoStep_MarksKept`: `[1,2]` to gap 1, 2 and 3 -> false, `CanUndo == false`, a pre-marked `SlideMarks.Instance` keeps its count.
  - Cross group (g1 A,B,C,D -> g2 X,Y): `[1,2]` into g2 gap 1 -> g1 `"A,D"`, g2 `"X,B,C,Y"`; ONE `Undo` restores both; Redo repeats.
  - Active slide rules: g1 active index 1 among moved `[1,2]` -> `playlist.SelectedItem == g2` and `g2.SelectedSlideIndex == gap + rank-of-active-in-block` (= 1 for gap 1); active slide NOT moved -> both groups keep their active `Slide` reference.
  - Invalid: source or dest not a `MediaGroupItem and IItemInstance`, or an index out of range -> false, nothing changes.
  - Marks cleared after a successful move.

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SlideMoveServiceTests`. Expected: build FAIL.

- [ ] **Step 3: Implement.** `SlideMoveService.Execute` replaces the body of the existing handler: same group -> `GroupSlideEdits.MoveRange(group, indices, dest, "Move Slide(s)")` (no `Math.Min` clamp: the gap is already in 0..Count; return `MoveRange`'s bool, so an identity drop returns false); different groups -> `BeginTransaction(dest group, ...)` { `InsertRange(dest, gap, items.ToList())`, `RemoveRange(source, indices)` }, then recompute `SelectedSlideIndex` by `Slide` reference exactly as today's handler does, with `isMovingActiveSlide = indices.Contains(source.SelectedSlideIndex) && playlist.SelectedItem == source` and the destination selection `gap + rank`. `MainViewModel`'s listener becomes `SlideMoveService.Execute(Playlist, cmd)`. In `ItemSlidesView.SetupDnd.Drop` pass `SourceSlideIndices` (from the payload) into `MoveSlideCommand`. Clear marks on success.

- [ ] **Step 4: Run** the filter, then `tools\test.ps1`. Expected: PASS.

- [ ] **Step 5: Commit** `feat: drag several marked slides within or between media groups`.

---

### Task 6: Live-app verification and notes

**Files:** Create `docs/superpowers/plans/2026-11-30-slide-multi-select-manual-checklist.md`; Modify `CLAUDE.md` (worktree copy)

- [ ] **Step 1: Click through the real app** (headless cannot cover drag-and-drop or the real popup): `tools\devtools.ps1 start` (empty throw-away profile), build a playlist with two media groups of several custom slides, then verify and screenshot (`tools\devtools.ps1 shot`, READ each): shift-click range marks and the active border stays; ctrl-click toggles; right-click a marked slide shows "Delete N slides" and works; right-click an unmarked slide clears marks; real mouse drag of the marked run within the group (`/click?mode=mouse` or a manual drag) and into the other group; Ctrl+Z / Ctrl+Y after each; the projector/LivePane slide never changes while marking; `tools\devtools.ps1 get "/logs?level=Warning"` shows no binding errors for the new bindings. Then `tools\devtools.ps1 stop`. Record each result (pass/fail) in the checklist file, with the steps written so they can be re-run.

- [ ] **Step 2: Add a short "Slide marks" section to `CLAUDE.md`**: marks are separate from the ListBox selection (active slide); `SlideMarks.Instance`; the gap semantics of `MoveRange`; right-click never navigates; marks are not undoable and are cleared after every action; where the checklist lives.

- [ ] **Step 3: Run the full suite** `tools\test.ps1`. Expected: all pass.

- [ ] **Step 4: Commit** `docs: slide multi-select checklist and CLAUDE.md notes`.

---

## Self-review notes

- Spec coverage: marks state/anchor/prune/clear (T1); batch undo + identity no-op + one rebuild per action (T2); modifier clicks, right-click rules, visual, drag source (T3); menu Delete/Duplicate, hidden Change Media/Edit, headers (T4); same-group + cross-group drop, active-slide rules, gap semantics for single and multi (T5); live click-through + docs (T6). Non-goals (keyboard, cross-group marks) have no task by design.
- Known behaviour change called out in the spec and covered by T5 tests: single-slide forward drag now follows gap semantics (previously could land one slot late). No existing test covers `MoveSlideCommand`.
- `Items`/`Slides` index equivalence is inherited; `ResolveIndices` and the batch actions keep the existing out-of-range guard.

# Drag Slide to New Group Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Dragging media-group slides onto a playlist outline gap or an add-item button makes them a new group there.

**Architecture:** `MoveSlideCommand` gains an insert index. `SlideMoveService` inserts an empty `MediaGroupItemInstance`, then runs the existing between-groups move, in one playlist undo transaction. The two drop targets only send the command.

**Tech Stack:** C#, Avalonia 12, MSTest, headless UI tests.

**Spec:** `docs/superpowers/specs/2027-01-01-drag-slide-to-new-group-design.md`

## Global Constraints
- Work on `master` in the main checkout. Do NOT commit, branch or stage.
- One drop = one undo step. A source group left empty is removed. Slide blocks excluded.
- Title: single `MediaItem` with a path -> `Path.GetFileName(path)`; otherwise `New media group`.
- Test with `tools\test.ps1`. No `find`/`grep` shellouts.

## Review Focus
- Drag of the live slide: stays live in the new group, no blank in between.
- Insert index above the source / selected item: source still resolved by UUID, selection unchanged.
- Undo then redo: order and slides identical.
- Song / scripture / slide block slide dragged over a target: no indicator, nothing happens.
- Empty playlist area / index past the end: clamped, no exception.

---

### Task 1: Extract slides into a new group

**Files:**
- Modify: `HandsLiftedApp.Core/Models/UI/MoveSlideCommand.cs`
- Modify: `HandsLiftedApp.Core/Services/SlideMoveService.cs`
- Modify: `HandsLiftedApp.Core/Controls/Navigation/PlaylistOutlineView.axaml.cs` (`SetupDnd`)
- Modify: `HandsLiftedApp.Core/Controls/AddItemButton.axaml.cs` (`SetupDnd`)
- Test: `HandsLiftedApp.Tests/Services/SlideMoveServiceTests.cs`
- Test: `HandsLiftedApp.UiTests/` (new `SlideExtractDropTests.cs`)

**Interfaces (produces):**
- `int? MoveSlideCommand.DestItemInsertIndex` - when set, make a new group at this playlist index; `DestItemUUID` and `DestSlideIndex` are ignored.
- `public static bool SlideMoveService.CanExtract(PlaylistInstance playlist, Guid sourceItemUUID)` - true for a media group that is not a `SlideBlockItemInstance`.

- [ ] **Step 1: Failing service tests** (existing helpers `Group`, `SlideGroup`, `Paths`; titles of items via `p.Items[i].Title`):
  - `Extract_MakesNewGroupAtIndex_OneUndoStep`: group A,B,C; index 1 at playlist index 1 -> items[0] paths `A,C`, items[1] paths `B`, title `B`; one `Undo()` -> one item, `A,B,C`; `Redo()` -> same as after extract.
  - `Extract_AboveSource`: insert index 0 -> items[0] `B`, items[1] `A,C`.
  - `Extract_Several_KeepsOrder_DefaultTitle`: indices 0,2 -> `A,C`, title `New media group`; marks cleared.
  - `Extract_OnlySlide_KeepsEmptySource`.
  - `Extract_LiveSlide_StaysLive`: `SlideGroup`, source selected with `SelectedSlideIndex = 1`; after extract `p.SelectedItem` is the new group and its selected slide is that slide.
  - `Extract_IndexPastEnd_Appends`.
  - `Extract_InvalidSource_ReturnsFalse_NothingAdded`: unknown UUID; out-of-range index; slide block source (copy the setup in `SlideBlockMoveGuardTests`).
- [ ] **Step 2:** `tools\test.ps1 -Filter SlideMoveService` -> fails to compile (`DestItemInsertIndex` missing).
- [ ] **Step 3: Implement** in `SlideMoveService.Execute`: branch on `DestItemInsertIndex` before the destination lookup; validate source and indices first; open `playlist.UndoStack.BeginTransaction("Move to New Group")`; `InsertPlaylistItemAction(playlist, group, clampedIndex)`; reuse `MoveBetweenGroups` with gap 0; clear marks.
- [ ] **Step 4:** tests pass.
- [ ] **Step 5: Failing UI tests** raising `DragEventArgs` carrying `SlideDragDropCustomDataFormat.Format` (pattern in `HandsLiftedApp.Tests/Views/CustomSlideDesignerKeyboardTests.cs`):
  - drop on an `AddItemButton` with `ItemInsertIndex = 1` adds a second item holding the slide;
  - drop on the outline view below the last entry appends the new group;
  - drag over with a song source gives `DragEffects == None` on both.
- [ ] **Step 6: Implement drop targets.** Both `DragOver`s accept the slide format only when `CanExtract` is true (otherwise `DragDropEffects.None`, no indicator). Both `Drop`s send `MoveSlideCommand` with `SourceItemUUID`, `SourceSlideIndex`, `SourceSlideIndices` and `DestItemInsertIndex` (`ItemInsertIndex ?? Items.Count` for the button; `lastHoveredIndex`, or `Items.Count` when -1, for the outline).
- [ ] **Step 7:** `tools\test.ps1` -> all pass.

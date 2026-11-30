# Slide multi-select (marks) in the slides thumbnail view - design

Status: approved 2026-11-30; implemented on branch worktree-slide-multi-select. Date: 2026-11-27.

## Intent and why

In the main slides view, a media group item shows its slides as thumbnails. Today you can act on one
slide at a time (click = go live, right-click menu = one slide, drag = one slide). The user wants to
**mark several slides** (shift-click a range, ctrl-click to toggle) **without changing the active
(live) slide**, then apply context-menu actions to the whole marking and drag the whole marking to
another position or another media group item.

It must be safe **while live** (operator keeps running the service; marking must never touch the
projector) and every action on a marking must be **undoable/redoable as one step**.

## Goals

- Shift-click selects a range, ctrl-click toggles one slide; neither navigates or changes the active slide.
- Context menu on a marked slide acts on all marked slides: Delete, Duplicate. (Change Media / Edit
  are single-slide: hidden when more than one slide is marked.)
- Dragging a marked slide drags all marked slides, in their current order, within the group or into another
  media group item. Drop indicator is the existing insertion adorner.
- One undo step per user action; redo restores it exactly. Undo/redo does not change the active slide
  except as the existing single-slide actions already do.
- Visually distinct "marked" state that cannot be confused with the active slide (orange border).

## Non-goals / anti-goals

- No keyboard shortcuts in v1 (Delete, Ctrl+A, Esc). `ListBoxWithoutKey` deliberately swallows keys and a
  stray Delete while live is the failure mode to avoid. Revisit separately.
- Not cross-group: marks live in one group item at a time. Marking in another group clears the first.
- Song, scripture, logo and other non-media-group items are untouched (songs already have no slide menu).
- Marks are NOT part of undo history (same as the selected slide, see CLAUDE.md "Deliberately NOT undoable").
- Anti-goal: any code path where marking or a menu/drag on marks changes `SelectedSlideIndex`, the playlist
  selection, or what the projector shows, except where a moved/deleted slide *is* the active one (existing rules).

## Constraints from the current code

- The ListBox's own selection **is** the active slide: `SelectedIndex` is bound one-way to
  `SelectedSlideIndex`, and `SlideThumbnailBehavior` swallows `PointerPressed` and sends
  `NavigateToSlideReferenceAction` on release. Native `SelectionMode=Multiple` would fight this, so marks
  are separate state (Approach A below).
- `SlideThumbnailBehavior.Source_PointerReleased` does not check which button was released. Verify whether a
  right-click release currently navigates live. Decision below: right-click never navigates.
- `MediaGroupItemInstance.GenerateSlides` keeps `Slide` instances by identity (media cache keyed by `GroupItem`,
  `SlideItem` slides are stable) and syncs `Slides` in place. So marks held by `Slide` reference survive
  reorders. `Items` and `Slides` are not strictly 1:1 (a `MediaItem` with no path yields no `Slide`);
  existing delete/duplicate/move already treat the `Slides` index as the `Items` index and guard against
  out-of-range. Multi-slide code inherits this assumption and must keep the same guard.
- Undo: `GroupSlideEdits` + `GroupSlideAction` (index-addressed, group found by UUID, `Apply` keeps the
  selected slide by reference, every `Do`/`Undo` regenerates the group). A transaction groups steps into one.
  `IPositionalAction` steps are discarded when the group is re-imported (unchanged).
- Per-slide menu commands live on `MainViewModel` (`DeleteSlideCommand`, `DuplicateSlideCommand`,
  `ChangeMediaCommand`, `EditCustomSlideCommand`) and receive `(slide, group)` from a `MultiBinding` in
  `ListBoxItem.axaml`. Drop is `ItemSlidesView.SetupDnd` -> `MoveSlideCommand` -> `MainViewModel` handler.
  Payload `SlideDragDropCustomDataFormat` has one `SourceSlideIndex`.
- `HandsLiftedApp.Controls` cannot reference `Core` (Core references Controls). The marks class lives in Core and the
  behavior reaches it through a small bridge in Controls (`ISlideMarkHost` / `SlideMarkHost.Current`, set at app start);
  the menu XAML binds through `$parent[Window].DataContext.SlideMarks`.
- Popup rule from CLAUDE.md: the slide ContextMenu is hosted in a popup; do not resolve the Window via
  `TopLevel.GetTopLevel` from inside it, and click it through in the running app, not only headless.

## Approaches considered

- **A. Separate marks state (chosen).** A small app-wide `SlideMarks` holds the owning group's UUID and a set of
  `Slide` references. The thumbnail behavior handles modifiers and sets a `marked` class on the
  `ListBoxItem`. Commands/drop resolve "marked slides, or just this one" at run time. New code is one small
  class; slide models untouched.
- B. `IsMarked` on each `Slide`. Simpler binding, but `Slide` is shared by projector and stage display, and
  reactive subscriptions on slides can trigger re-renders (see CLAUDE.md). Rejected as a live-safety risk.
- C. Native `SelectionMode=Multiple`. Collides with the active-slide binding and visuals. Rejected.

Second choice, how multi edits are undone:
- Transaction of existing single actions: no new undo code, but one regenerate per slide per do/undo/redo
  (hitch on large PDF/PowerPoint groups, bad live). Rejected.
- **New batch actions (chosen):** `RemoveGroupSlidesAction`, `InsertGroupSlidesAction`, `MoveGroupSlidesAction`
  derived from `GroupSlideAction`, edit `Items` then regenerate once. Exposed as `GroupSlideEdits.RemoveAt/Insert/Move`
  overloads taking several indices/items. Cross-group move = one transaction of Insert (dest) + Remove (source).

## Design

### Marks state (`SlideMarks`, in Core)
- Holds `OwnerGroupId`, an ordered set of `Slide` references, an `Anchor` slide, and a change notification.
- `Click(slide, group, modifiers)`:
  - plain: clear marks; set anchor = slide (caller still navigates).
  - ctrl: if owner differs, clear first; toggle slide; anchor = slide.
  - shift: if owner differs, clear first; the marking becomes the range from anchor (fallback: the group's active
    slide, else the clicked slide) to the clicked slide, inclusive, in `Slides` order. It replaces the whole previous
    marking (standard list behaviour). The anchor stays put, so repeated shift-clicks re-extend from it.
- `Resolve(slide, group)` returns the marked slides (in `Slides` order) if `slide` is marked in `group`, else just `slide`.
- Pruning: subscribes to the owner's `Slides.CollectionChanged`; drops slides no longer present; clears when empty
  or when the group leaves the playlist or the playlist changes (new/load). Undo/redo therefore cannot leave
  dead references.
- Every executed multi action (delete, duplicate, move/drop) clears the marks afterwards. Predictable while live.

### Interaction (in `SlideThumbnailBehavior`)
- Left press: record press as today. Do not clear marks yet.
- Left release without drag:
  - shift or ctrl held: update marks via `Click`, **do not navigate**.
  - no modifier: `Click` (clears marks) and navigate as today.
- Left press on an **unmarked** slide then drag, with marks present: clear marks, drag that one slide.
- Left press on a **marked** slide then drag: drag all marks (do not clear on press).
- Right press: if the slide is unmarked, clear marks (menu then acts on that slide only); if marked, keep marks.
  Right-click never navigates (it is live; the menu must not take the projector). **Behaviour change to confirm
  if right-click currently navigates.**
- Only slides of `MediaGroupItem and IItemInstance` groups take part; other items behave exactly as now.
- Advancing slides by remote/arrow keys/timer is not a click and leaves marks alone.

### Visual
- `ListBoxItem.marked` class (set by the behavior from `SlideMarks`): fill tint plus border in an accent that is
  neither the active orange-red `#c43e1c` nor the hover purple `#724bab` (builder picks; add a small check/badge so it
  reads without colour). Active slide that is also marked shows both (active border + marked tint).

### Context menu
- `DeleteSlideCommand` / `DuplicateSlideCommand` call `SlideMarks.Resolve(slide, group)`. Header reads
  "Delete 3 slides" / "Duplicate 3 slides" when more than one is resolved.
- Delete: one `RemoveGroupSlidesAction` (indices descending internally). Undo restores all at their positions.
  Allowed even if the active/projected slide is included, no confirm (same as single delete today; undo restores,
  and the existing "selected slide comes back selected" rule applies).
- Duplicate: clones inserted as one contiguous block, in order, directly after the last resolved slide. One step.
- Change Media / Edit: visible only when exactly one slide resolves.

### Drag and drop
- `SlideDragDropCustomDataFormat` gains `SourceSlideIndices` (ordered); `SourceSlideIndex` stays as the
  first/only index for single drags, so single-slide drags keep working.
- `MoveSlideCommand` gains `SourceSlideIndices`; drop computes `DestSlideIndex` exactly as now (an insertion gap
  before original index `DestSlideIndex`).
- Same group: `MoveGroupSlidesAction` moves the slides to one contiguous block at that gap, relative order kept.
  Dropping inside the moved block (gap adjacent to or inside the marked run) is a no-op.
  The gap semantics must be identical for one slide and many. **Verify the existing single-slide behaviour for
  forward moves (it passes the gap to `Items.Move` as a final index, which can land one slot late) and make single
  = multi-of-one, updating its tests if the semantics change.**
- Different group (both must be `MediaGroupItem and IItemInstance`): one transaction: Insert all at the dest gap,
  Remove from source. Active-slide handling follows today's rules: if the active slide of the source is among the
  moved slides, the dest item becomes selected on the first moved slide; otherwise both groups keep their active
  slide by reference.
- Drag effects/adorner unchanged. No custom drag preview in v1 (Avalonia 12 has no portable API); the count is not
  shown while dragging.

### Undo/redo
- Batch actions are `GroupSlideAction`s: addressed by group UUID + indices, rebuilt-group safe, `IPositionalAction`
  (re-import discards them as today). Each `Do`/`Undo` regenerates once.
- One user action = one stack step (transaction for cross-group). Marks are not recorded.
- After undo/redo marks are pruned, never restored.

## Testing

- Unit: `SlideMarks` (plain/ctrl/shift incl. anchor fallbacks, owner switch, `Resolve`, prune on removal/reorder,
  clear on action). Batch actions: do/undo/redo for remove, insert, move (same group forward/back/contiguous,
  cross-group), including a group rebuilt from snapshot between undo and redo, in `DispatcherTestThread.Run`,
  extending `HandsLiftedApp.Tests/Undo/GroupSlideActionsTests.cs`.
- Headless UI (`HandsLiftedApp.UiTests`): shift-click marks a range and leaves `SelectedSlideIndex` unchanged;
  plain click navigates and clears; context menu on a marked slide shows "Delete N slides" and deletes N; read the screenshots.
- Manual / live-app (devtools): context menu from the real popup, real drag of several slides to another group,
  undo/redo, active slide staying live throughout. Headless cannot cover drag-and-drop or the popup host.

## Left to the builder

- Exact marked colours/badge, header string binding mechanism, whether `SlideMarks` is a static/`Globals` singleton or on
  `MainViewModel`, file locations, and the name of the batch-action overloads.
- Keeping `Items`/`Slides` index handling and its guards identical to the existing commands.

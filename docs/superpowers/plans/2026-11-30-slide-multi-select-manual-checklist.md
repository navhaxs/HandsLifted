# Slide multi-select (marks) - manual / live-app checklist

Re-runnable click-through for the slide marks feature (spec: `docs/superpowers/specs/2026-11-27-slide-multi-select-design.md`).
Headless UI tests (`HandsLiftedApp.UiTests/SlideMarksUiTests.cs`) cover marking and the menu; this list is for what needs
the real app: the real context-menu popup, real drag-and-drop, the live pane.

Last run: 2026-11-30, worktree `slide-multi-select` at 303ec78a + the devtools `/pointer` endpoint, Debug build,
empty profile (`tools\devtools.ps1 start`). **The workstation was locked during the run**, so no real OS mouse input
reached the app (see "How it was driven"). Results: PASS / FAIL / NOT VERIFIED.

## Setup

1. `tools\devtools.ps1 start` (empty throw-away profile; never `-RealData`).
2. Welcome window: **New Playlist**.
3. **Add Item > Group > Blank Group**. On the new group: **Edit > Edit item** opens the group editor window;
   **Insert Item > Add Slide** five times, then **GenerateSlides**. (The editor adds with `regenerate: false`: the
   main view shows 0 slides until GenerateSlides.)
4. Repeat step 3 with four slides: group A (5 slides) and group B (4 slides).
5. Zoom the thumbnails out (the `-` next to the slider at the bottom of the slides view) until both groups fit.
6. Plain left-click A2: it goes live (orange-red border, Live pane "Slide 2/5").

By hand: use a real mouse; shift/ctrl held while clicking. Through devtools: see the end of this file.

## Steps and results

| # | Step | Expected | Result |
|---|------|----------|--------|
| 1 | Shift-click A4 | A2, A3, A4 marked (blue border + tint + check badge); A2 keeps its active orange-red border as well; Live pane still "Slide 2/5" | PASS (screenshot read: exactly that) |
| 2 | Ctrl-click A5, then ctrl-click A3 | A5 added (4 marks, "Delete 4 slides"), then A3 removed (A2, A4, A5 marked); active unchanged | PASS |
| 3 | Right-click A4 (marked) | No navigation, marks kept; real popup shows "Duplicate 3 slides" / "Delete 3 slides" only (no Edit / Change Media) | PASS (popup is a separate `PopupRoot`, screenshot read) |
| 4 | Click "Delete 3 slides" | Group A 5 -> 2 slides, marks cleared, one undo step "Delete Slides" | PASS |
| 5 | Ctrl+Z, Ctrl+Y, Ctrl+Z | Undo restores 5 slides with A2 active again and no marks; redo deletes again; undo restores | PASS |
| 6 | Ctrl-click A3, A4; right-click A3; "Duplicate 2 slides" | Group A 5 -> 7 (copies after A4), A2 stays active, marks cleared, step "Duplicate Slides" | PASS (count and undo step; placement not checked: the blank test slides look identical) |
| 7 | Ctrl+Z, Ctrl+Y, Ctrl+Z | 5 / 7 / 5 slides, active A2 throughout | PASS |
| 8 | Mark A3, A4; right-click A5 (unmarked) | Marks cleared; menu shows the single-slide items "Edit...", "Duplicate", "Delete item"; no navigation | PASS |
| 9 | Ctrl-click A4, then ctrl-click B2, shift-click B4 | Marks move to group B (B2-B4); group A and its active A2 untouched, playlist selection still group A | PASS (screenshot read) |
| 10 | Plain click B1 | Marks cleared, B1 goes live | PASS |
| 11 | Shift/ctrl clicks never change the active slide or the Live pane | Live pane / `/state` unchanged during steps 1, 2, 9 | PASS |
| 12 | Right-click never navigates | Steps 3, 6, 8: active slide unchanged after every right-click | PASS |
| 13 | `tools\devtools.ps1 get "/logs?level=Warning"` | No binding errors from `$parent[Window].DataContext.SlideMarks.*`, the `marked` style or the badge | PASS (only pre-existing ones: `SlideThumbnailBadge.*`, `FindAncestor ListBoxWithoutKey DataContext.Slides`, `BackgroundAvaloniaColour`, not introduced by this branch's bindings (master not re-checked)) |
| 14 | Real drag of the marked run within group A (e.g. mark A1-A2, drag A2 to the gap before A5) | One block moves, relative order kept, one undo step "Move Slide(s)"; dropping inside/adjacent to the run does nothing | NOT VERIFIED (needs a real mouse: locked screen) |
| 15 | Real drag of marked slides from A into B | Inserted at the drop gap in B, removed from A, one undo step; Ctrl+Z restores both groups | NOT VERIFIED |
| 16 | Drag the ACTIVE slide (marked with others) from A into B | B becomes the selected item with the moved active slide live. Watch the Live pane / projector for a momentary blank: `SlideMoveService.MoveBetweenGroups` sets the source's `SelectedSlideIndex` to -1 before selecting the destination | NOT VERIFIED (observe this one by eye) |
| 17 | After any drag: release does not navigate, and the next plain click navigates normally | | NOT VERIFIED |
| 18 | Drag an UNMARKED slide while others are marked | Only that slide moves; marks cleared | NOT VERIFIED |

Observation (same on single delete): after deleting the active slide (single or multi), the Live pane
reads "Slide 2/N" (`SelectedSlideIndex` stays 1) but no thumbnail carries the active border until the next click.
Seen identically for a single-slide "Delete item" on the active slide (not re-checked on master).

## How it was driven (locked workstation)

- Real OS input could not be used: `mode=mouse` moves the cursor on the lock screen, and posting `WM_LBUTTONDOWN` to
  the window is ignored (Avalonia reads `WM_POINTER*`).
- Added `POST /pointer?node=<id>&button=left|right&mods=shift+ctrl` to the devtools service: raises PointerPressed +
  PointerReleased (routed events with modifiers) on the element hit-tested at the node's centre. It goes through
  `SlideThumbnailBehavior` and opens the real ContextMenu popup, and was also used to click the popup's menu items.
  It cannot drag.
- Thumbnail nodes: `/find?type=ListBoxItem&window=MainWindow` filtered to `dataContext=CustomSlide`, sorted by y then x.
- Marks state: `/vm?path=MainViewModel.SlideMarks&depth=1` (`Count`, `OwnerGroupId`, `DeleteHeader`);
  active slide: `/vm?path=MainViewModel.Playlist.SelectedItem.SelectedSlideIndex` and `/state`.
- Undo/redo: `/key?key=Z&mods=ctrl&window=MainWindow` (and `Y`).
- Close a context menu: `/key?key=Escape&node=<ContextMenu id>`.
- Nested submenu (Group > Blank Group): `/prop?node=<Group item>&name=IsSubMenuOpen&value=true`, then
  `/key?key=Right&node=<Group item>`, `/key?key=Enter`.
- A group's Edit flyout stays open after "Edit item" opens the editor window; click the Edit button again to close it.

To finish this list, run steps 14-18 by hand on an unlocked machine (real mouse) and fill in the results.

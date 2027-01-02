# Slide block follow-ups

Small bugs and gaps found on 2027-01-01 while building "one undo history" in the slide block editor
(branch `claude/slide-block-reflow-8c702d`). Items marked fixed are closed. Line numbers are as of commit `0b71b235`.

## 1. Data loss: playlist hover "+" on a slide block, then Undo in the block window (fixed)

Fixed at first by having "+" open the block editor (commit `81489033`); it now adds directly again through `SlideBlockEdits`, whose changes go into the open window's own history. Was the worst one here; older than the one-history work.

- **Where:** `HandsLiftedApp.Core/Views/ItemSlidesView.axaml.cs`, `SetupHoverInsert` (from line 378).
- **Cause:** it accepts any `MediaGroupItemInstance`, which includes `SlideBlockItemInstance`, and writes into the block's
  shared `Items` on the playlist's history. The block window's undo steps are addressed by index and do not know.
- **Steps:** block has slides A, B. Add C in the block window. Insert P before A with the playlist's "+". Press Undo in the
  block window: B is removed instead of C, and the block auto-saves without it.
- **Evidence:** reproduced by a temporary test calling `GroupSlideEdits.Insert` on the playlist instance. That the "+"
  shows for a slide block was read from the code, not clicked.
- **Likely fix:** skip `SlideBlockItemInstance` in `SetupHoverInsert`, or have "+" open the block editor as other block
  actions do.
- **Check at the same time:** any other way of editing `Items` from outside the block window.

## 2. Theme designer: undo during a drag (fixed)

Confirmed by test; its buttons and keys now wait for the drag to end.

- **Where:** `HandsLiftedApp.Core/Views/Designer/SlideThemeDesigner.axaml.cs`, its Undo / Redo buttons and its key handler
  (around lines 448-464).
- **What:** they are not guarded while a drag or resize is open, unlike the slide editor and the block window
  (`CustomSlideEditor.IsGestureOpen`). Undo mid-drag could lose the redo step.
- **Evidence:** read from the code, not tested.

## 3. Block editor: blank after removing the selected slide (fixed)

The group editor now selects the neighbouring slide.

- Removing the selected slide from its thumbnail menu leaves nothing selected and the editor area blank, until a slide is
  clicked or the removal is undone.
- Seen in the running app. Not checked whether it predates this branch.

## 4. Block editor: Undo / Redo buttons have no tooltip (fixed)

The tooltip names the step and its key.

Seen in the running app.

## 5. Flaky test: `AddedBlock_EditedInEditor_UpdatesBothPlaylistsInstances` (fixed)

The poll treats a locked file as not ready yet.

- **Where:** `HandsLiftedApp.UiTests/SlideBlockLibraryUiTests.cs`, line 149.
- **What:** it polls `File.ReadAllText` on the block file, which throws `IOException` if the block's debounced save is
  writing it. The exception ends the poll and fails the test.
- **Evidence:** failed once in a full run, then the class passed 10 runs in a row.
- **Likely fix:** catch `IOException` inside the poll.

## 6. Devtools: `/type?text=...` does not work (fixed)

`text=` is the text to type; with a request body it selects the node.

- **Where:** `HandsLiftedApp.DevTools`, the `/type` endpoint.
- **What:** `text=` is both the text to type and a node selector, so `post "/type?text=x"` answers
  "no visible node matched text='x'". Sending the text as the request body works.
- **Evidence:** seen while driving the running app (commit `665b9576`).

## 7. Reflow Fit: minor gaps (fixed)

Found in review of the Fit work (branch `claude/slide-block-reflow-8c702d`).

Fixed: tabbed text that could stay flagged (tabs become spaces in text Fit rewrites, or that does not fit); indentation
and edge blank lines stripped from slides Fit did not join or split; a 2000-word autofit slide taking seconds (now under
1 s); `1.2` and `1.20` counting as different slides. Still so: a slide that starts after a split loses its indentation,
and joined slides lose the blank lines at their edges.

Also fixed: the last line's descenders were cut below a line height of about 1.12 (the drawer now lets them under the
box, unless the text is too tall for it). Chinese and Japanese text with no spaces was neither wrapped nor split by Fit:
it now breaks after punctuation first and between characters only if it must. Fit writes those breaks as line breaks;
text typed without Fit still does not wrap. Neither checked in the running app.

## 8. Theme designer: two quick drags undo as one step (fixed)

Confirmed by test: the undo stack merged the second drag into the first, both being "Move Element" within 1.5 s. A drag or
resize is now always a step of its own. The fix is in the slide editor control, so it also covers the custom slide editor
and the block window; only the theme designer has a test.

# Slide marks "Clear" bar Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A floating "N slides selected  [Clear]" pill over the centre slides pane, visible only while slides are marked; Clear unmarks without navigating.

**Architecture:** `SlideMarks` (already a `ReactiveObject` singleton exposed as `MainViewModel.SlideMarks`) gains two derived properties (`HasMarks`, `SelectionLabel`); a small `SlideMarksBar` UserControl in Core binds to them and calls `SlideMarks.Instance.Clear()`; `MainView.axaml` overlays it on `PlaylistSlidesView`.

**Tech Stack:** C# / Avalonia 12.1.1 / ReactiveUI / MSTest (`HandsLiftedApp.Tests`, headless `HandsLiftedApp.UiTests`).

**Spec:** `docs/superpowers/specs/2026-11-30-slide-marks-clear-bar-design.md` (builds on `docs/superpowers/specs/2026-11-27-slide-multi-select-design.md`)

## Global Constraints

- Work only in the worktree `C:\Users\Jeremy\RiderProjects\HandsLifted\.claude\worktrees\slide-marks-clear-bar` (branch `worktree-slide-marks-clear-bar`). Never edit the main checkout.
- Clear never navigates and never changes `SelectedSlideIndex`, the playlist selection or the projector; it is not an undo step.
- No Delete/Duplicate buttons, no Esc, no click-empty-space. The Clear button must be `Focusable="False"` (must not steal keyboard focus from `MainView`).
- Bar visible only while `SlideMarks.Count > 0`; labels exactly `"1 slide selected"` and `"N slides selected"` (N >= 2); button text exactly `Clear`.
- The bar is a sibling of `PlaylistSlidesView` (which has `DataContext="{Binding Playlist}"`), bottom-centre, occupying only its own pill (it must not block clicks on thumbnails elsewhere). Style like the toast in `MainWindow.axaml` (`#E6303036` background, `#9a93cd` 1px border, 8px radius).
- Avalonia 12 rules (CLAUDE.md): no `(Window)VisualRoot`. Log text uses "-" not an em dash. Run tests with `tools\test.ps1` from the worktree root (`-Project Tests|UiTests -Filter <Name>`). Tests touching `ReactiveObject`s run in `DispatcherTestThread.Run(...)` (note: its lambda needs `return Task.CompletedTask;`). Marks tests start with `SlideMarks.Instance.Clear()`.
- Every commit message ends with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`; commit with `git add <paths>` then `git commit`; no `git stash`; no compound git shell chains.

## Review Focus

1. Marks cleared by another path (Delete/Duplicate/drop, group removed from the playlist, playlist replaced): the bar must hide with no click on it. (Task 1 notifications, Task 2 UI test)
2. Singular vs plural label at exactly 1 and 2 marks, and the label/visibility refreshing when the count changes while the bar is already visible (3 -> 2 by ctrl-click). (Tasks 1, 2)
3. Clear while a slide is live: no `NavigateToSlideReferenceAction`, `SelectedSlideIndex` unchanged. (Task 2)
4. Clear button never takes keyboard focus. (Task 2)
5. Bar hidden = no hit-testing on the thumbnails area; bar visible only occupies its pill. (Task 2)

---

## File Structure

- Modify `HandsLiftedApp.Core/Models/UI/SlideMarks.cs`: add `HasMarks`, `SelectionLabel` and their change notifications.
- Create `HandsLiftedApp.Core/Views/SlideMarksBar.axaml` + `SlideMarksBar.axaml.cs`: the pill.
- Modify `HandsLiftedApp.Core/Views/MainView.axaml` (~lines 437-446): wrap `PlaylistSlidesView` and the bar in a `Grid`.
- Tests: `HandsLiftedApp.Tests/Models/UI/SlideMarksTests.cs` (extend), `HandsLiftedApp.UiTests/SlideMarksBarUiTests.cs` (create).

---

### Task 1: `SlideMarks.HasMarks` and `SelectionLabel`

**Files:** Modify `HandsLiftedApp.Core/Models/UI/SlideMarks.cs`; Test `HandsLiftedApp.Tests/Models/UI/SlideMarksTests.cs`

**Interfaces:**
- Produces on `SlideMarks`: `public bool HasMarks { get; }` (`Count > 0`) and `public string SelectionLabel { get; }` (`Count == 1 ? "1 slide selected" : $"{Count} slides selected"`; with 0 marks the value is unused, return `"0 slides selected"`). Both go through `Count`, so they inherit the existing `EnsureAlive()` liveness check. Both raise `PropertyChanged` together with `Count` in the existing `Changed()` (before `Version`, which stays last).
- Consumes: the existing `Count`, `Changed()`.

- [ ] **Step 1: Write failing tests** in `SlideMarksTests` (reuse its `SlideGroup(p, n)` helper and `new SlideMarks()`):
  - `HasMarks_FalseAtZero_TrueAfterAClick`: fresh -> `HasMarks == false`; ctrl-click one slide -> `true`; `Clear()` -> `false`.
  - `SelectionLabel_SingularAndPlural`: one mark -> `"1 slide selected"`; two -> `"2 slides selected"`; three -> `"3 slides selected"`.
  - `HasMarksAndSelectionLabel_RaisePropertyChanged_OnEveryChange`: record `PropertyChanged` names; ctrl-click, ctrl-click, then `Clear()` each raise `HasMarks` and `SelectionLabel`; a ctrl-toggle that changes the count from 2 to 1 raises `SelectionLabel`.
  - `HasMarks_FalseWhenOwnerGroupLeavesThePlaylist`: mark slides, remove the group via `p.Items.Remove(g)` -> `HasMarks == false`, `SelectionLabel` no longer reports the old count, and `HasMarks`/`SelectionLabel` were raised.

- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SlideMarksTests`. Expected: build FAIL (`HasMarks` undefined).

- [ ] **Step 3: Implement** the two properties and add them to the `Changed()` notifications in `SlideMarks.cs`. Make sure the owner-gone path (`Clear()` via `EnsureAlive`/playlist `Items` listener) already goes through `Changed()` (it does for `Count`); the new properties must be raised there too.

- [ ] **Step 4: Run** the same filter. Expected: PASS (existing tests included).

- [ ] **Step 5: Commit** `feat: SlideMarks HasMarks and SelectionLabel for the clear bar` (add the two files).

---

### Task 2: The Clear bar control and its mount

**Files:** Create `HandsLiftedApp.Core/Views/SlideMarksBar.axaml`, `HandsLiftedApp.Core/Views/SlideMarksBar.axaml.cs`; Modify `HandsLiftedApp.Core/Views/MainView.axaml`; Test `HandsLiftedApp.UiTests/SlideMarksBarUiTests.cs`

**Interfaces:**
- Consumes: Task 1 `SlideMarks.HasMarks`/`SelectionLabel`; `MainViewModel.SlideMarks` (DataContext of the bar is the `MainViewModel`, inherited from `MainView`); `SlideMarks.Instance.Clear()`.
- Produces: `HandsLiftedApp.Core.Views.SlideMarksBar : UserControl` (no public API beyond XAML); a `Grid` in `MainView.axaml` holding `PlaylistSlidesView x:Name="SlidesView"` (unchanged name and DataContext binding) and `<views:SlideMarksBar HorizontalAlignment="Center" VerticalAlignment="Bottom" Margin="0,0,0,16" />`.

- [ ] **Step 1: Write failing UI tests** in `SlideMarksBarUiTests` (`HeadlessSession.Run`; reuse the same group setup as `SlideMarksUiTests.Open()`: copy that small helper plus `Items`/`Thumb` helpers into the new class, ending each test with `window.Close()`):
  - `Bar_Hidden_WithNoMarks`: `window.GetVisualDescendants().OfType<SlideMarksBar>().Single().IsVisible`-style check via its pill: `window.FindByText<TextBlock>("Clear")` is null or not effectively visible, and no `"slides selected"` text is visible.
  - `Bar_Shows_CountLabel_AndUpdates`: plain-click slide 0, ctrl-click slides 1 and 2 -> a visible `TextBlock` with text `"3 slides selected"` and a visible `Clear` button; ctrl-click slide 2 off -> `"2 slides selected"`; ctrl-click slide 1 off -> `"1 slide selected"`; screenshot `slide-marks-bar` (READ it: pill bottom-centre over the slides pane, does not cover the thumbnails row).
  - `Clear_Unmarks_WithoutNavigating_AndLeavesActiveSlide`: plain-click slide 1 (active index 1), shift-click slide 3, subscribe `MessageBus.Current.Listen<NavigateToSlideReferenceAction>()` counting messages; click the `Clear` button via `window.Click(button)` -> `SlideMarks.Instance.Count == 0`, `g.SelectedSlideIndex == 1`, zero `NavigateToSlideReferenceAction` after the click, no `marked` classes, the bar hidden again.
  - `ClearButton_DoesNotTakeFocus`: after clicking Clear, `TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement()` is not the Clear `Button`; also assert the button's `Focusable == false`.
  - `Bar_Hides_WhenMarksAreClearedElsewhere`: with 3 marked, remove the group from the playlist (`vm.Playlist.Items.Remove(g)`) -> bar hidden; and in a second scenario clear via `SlideMarks.Instance.Clear()` -> hidden.
  - `Bar_DoesNotBlockThumbnailClicks`: with marks present, a plain click on slide 4's `PART_Border` (not under the pill) still navigates to index 4.

- [ ] **Step 2: Run** `tools\test.ps1 -Project UiTests -Filter SlideMarksBarUiTests`. Expected: build FAIL (`SlideMarksBar` undefined).

- [ ] **Step 3: Implement.**
  - `SlideMarksBar.axaml`: a `Border` pill (styling per Global Constraints, `Padding="12,6"`, `IsVisible="{Binding SlideMarks.HasMarks}"`, `x:CompileBindings="False"`), containing a horizontal `StackPanel` (spacing 10): `TextBlock Text="{Binding SlideMarks.SelectionLabel}"` (white, 14) and `Button Content="Clear" Focusable="False" Click="OnClearClick"`. Add a `ToolTip.Tip` "Unselect all slides". The UserControl itself must not fill its host (alignment set by the host).
  - `SlideMarksBar.axaml.cs`: `OnClearClick` calls `SlideMarks.Instance.Clear()`; mark the event handled; nothing else.
  - `MainView.axaml`: inside the `Border` at ~line 437-446, replace the single child with `<Grid>` containing the unchanged `views:PlaylistSlidesView x:Name="SlidesView" DataContext="{Binding Playlist}"` and the bar (xmlns `views` is already declared in that file). Keep the commented-out lines as they are.

- [ ] **Step 4: Run** the UiTests filter, then the full `tools\test.ps1`. Expected: PASS. READ `slide-marks-bar.png` under `HandsLiftedApp.UiTests/bin/Debug/net10.0/screenshots/` and describe it in your report.

- [ ] **Step 5: Commit** `feat: floating Clear bar for marked slides` (add the new files, `MainView.axaml`, the test).

---

## Self-review notes

- Spec coverage: label/visibility/Clear (Tasks 1-2), never navigates (Task 2 test), not an undo step (Clear is plain `SlideMarks.Clear()`; no undo code), `Focusable=False` (Task 2), sibling-of-`PlaylistSlidesView` mount and toast styling (Task 2), no extra buttons/shortcuts (Global Constraints, no task).
- Open for the builder: pill size/margins, fade transition (skip unless trivial).

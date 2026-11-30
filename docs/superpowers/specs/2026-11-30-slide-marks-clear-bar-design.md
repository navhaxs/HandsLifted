# Slide marks "Clear" bar - short design

Status: approved 2026-11-30 (small change, short design). Builds on `docs/superpowers/specs/2026-11-27-slide-multi-select-design.md`.

## Intent and why
Marked slides (shift/ctrl-click) can only be cleared today by plain-clicking a slide (which makes it live), ctrl-clicking each marked slide off, or right-clicking an unmarked slide. During a live service the operator needs a way to drop the selection without touching the projector.
Add a small floating bar that is visible while anything is marked and has a Clear button.

## Goals
- Bar visible only while `SlideMarks.Count > 0`, reading "N slides selected" (singular "1 slide selected") with one **Clear** button.
- **Clear** calls `SlideMarks.Clear()`: never navigates, never changes `SelectedSlideIndex`, the playlist selection or the projector; not an undo step (marks are not undoable).
- Visible even when the marked slides are scrolled out of view (floats over the slides pane, does not scroll with it).

## Non-goals / anti-goals
- No Delete / Duplicate buttons on the bar (the right-click menu has them; a one-click Delete beside a live slide is the failure mode to avoid).
- No Esc shortcut, no click-empty-space-to-clear (separate decisions).
- The bar must not block clicks on thumbnails except on its own pill; it must never take keyboard focus (Clear is mouse-only and `Focusable=False`, so it cannot steal key handling from `MainView`).

## Constraints
- Core project owns the bar; it binds through the `MainViewModel` DataContext (`SlideMarks.Count` etc.). `MainViewModel.SlideMarks` already exposes `SlideMarks.Instance` (a `ReactiveObject` raising `Count`, `Version`, `IsMultiple`, headers).
- Mount point: in `HandsLiftedApp.Core/Views/MainView.axaml`, the `Border` that holds `views:PlaylistSlidesView x:Name="SlidesView"` (centre panel, ~line 437-446) gets a `Grid` wrapper so the bar overlays the pane. That `Border` inherits the `MainViewModel` as DataContext (the `PlaylistSlidesView` itself has `DataContext="{Binding Playlist}"`, so the bar must be a sibling, not a child, of it).
- Style like the existing toast overlay in `MainWindow.axaml` (`#E6303036` background, `#9a93cd` border, 8px radius). Bottom-centre with a margin so it clears the thumbnail-size slider row.
- Avalonia 12 / CLAUDE.md rules apply (headless tests, no `VisualRoot` casts). `SlideMarks` property changes can be raised from the UI thread only (already ensured by `SlideMarks`).

## Approaches considered
- **Floating pill over the slides pane (chosen):** one small control, visible only with marks, no layout shift. 
- Bar docked in the existing bottom strip (next to the text-mode / thumbnail-size controls): no overlap at all, but easy to miss and the strip is small and right-aligned.
- Per-item header: scrolls away with long playlists. Rejected.

## Left to the builder
- Exact pill size/margins/icon; whether to extract a small `SlideMarksBar` UserControl (preferred, in `HandsLiftedApp.Core/Views/`) or inline XAML; fade transition (optional, keep it cheap).
- Tests: headless UI test(s): hidden at 0; "3 slides selected" shown after marking 3; "1 slide selected" singular; Clear click empties the marks, hides the bar, leaves the active slide index unchanged and does not navigate; read the screenshot.

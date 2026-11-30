# Hide / unhide slides in a media group - design (short)

Date: 2026-11-30. Size: small-to-medium change.

## Intent
Operators want to keep a slide in a media group (image, video, custom, PDF / PowerPoint / Google Slides page) but skip it for this run of the playlist, without deleting it. Right-click a slide -> Hide / Unhide.

## Behaviour (user's words)
- Per-slide context menu item toggles hidden.
- Persists in the playlist XML.
- Hidden slide stays in the slides view, greyed out.
- Autoplay timer skips it.
- It cannot be clicked to become the active slide.

## Assumptions (my calls, not yet confirmed individually)
- Arrow-key and remote next/prev skip hidden slides too.
- Item whose slides are all hidden is skipped like an empty item (`getNextNavigatableItem` / `getPreviousNavigatableItem`).
- Hide/unhide is undoable (one undo step; multi-mark applies to all marked slides in one step).
- Applies to media groups only (`MediaGroupItem and IItemInstance`), not song / scripture slides.
- Hiding the currently live slide leaves it live until the user navigates away (we never yank the projector).

## Goals / non-goals / anti-goals
- Goal: hidden state survives save/load and PDF / PowerPoint / Google Slides Sync.
- Non-goal: hide for song / scripture slides, hide whole items (item-level skipping is out of scope).
- Anti-goal: a skip implemented in one navigation path but missed in another (a hidden slide going live by accident).

## Approaches considered
1. Flag only on `MediaItem`: Sync rebuilds `Items` and wipes it. Rejected.
2. **Chosen:** flag on the persisted `GroupItem` + a saved `SlideKey` so Sync can re-apply it via the existing `SlideIdentity` matching.
3. Match by page position: breaks on insert / reorder. Rejected.

## Design
**Data (`HandsLiftedApp.Data`, `MediaGroupItem.GroupItem`):** `bool IsHidden` (XML, default false, omitted when false so old files are unchanged). `MediaItem` also gets `string? SlideKey`, written when the slide is hidden (computed via `SlideIdentity`: source id if the item has one, else image hash; computed at hide time because Sync overwrites the exported files).

**Runtime slide:** `Slide.IsHidden` (`[XmlIgnore]`, reactive) mirrors the group item. `MediaGroupItemInstance.GetOrCreateSlide` / `GenerateSlides` sets it every pass (cached slides are reused, so set it each time). Same for the four duplicated generate loops in the PDF / PowerPoint / Google Slides / online-video instances.

**Sync:** after the new items are built and `newKeys` computed, for each old hidden key use `SlideIdentity.MapIndex` semantics (closest match, one-to-one) to set `IsHidden` + `SlideKey` on the matching new `MediaItem`. Unmatched hidden slides are dropped (their page no longer exists). Not undoable, consistent with Sync today.

**Navigation (one helper):** `NextVisibleSlideIndex(from, direction, loop)` on the item. Called from `PlaylistInstance.GetNextSlide/GetPreviousSlide` (incl. loop-back and the stage display's `NextSlide`), `AutoAdvanceTimerController.ApplyTimerConfig` (replaces `(i+1) % Count`), and `getNext/PreviousNavigatableItem` (item with no visible slide is skipped; when entering an item land on its first/last *visible* slide). `NavigateToReference` rejects a target that is hidden (covers clicks and remote `NavigateToSlideReferenceAction`). Autoplay with everything after the current slide hidden follows the existing end-of-item behaviour.

**UI:** `ListBoxItem.axaml` context menu: "Hide" / "Unhide" (header from the slide's `IsHidden`; with several marked, "Hide N slides"). Hidden thumbnail: reduced opacity + `IsHitTestVisible`-style guard in `SlideThumbnailBehavior` so a click does not navigate (marking via shift/ctrl click still allowed so a hidden slide can be un-hidden in bulk; right-click menu still works).

**Undo:** new `SetSlidesHiddenAction` in `HandsLiftedApp.Core/Undo/` (group slides found by position via `GroupSlideEdits`, per the undo rules). Marks are cleared after the action like other multi-actions.

## Left to the builder
Exact greying style, header text for multi-mark, whether the auto-advance countdown restarts after a skipped slide (default: yes, same as a normal advance).

## Testing
Unit: XML round-trip, navigation helper (next/prev/loop/all-hidden), autoplay target, Sync re-apply (PDF hash keys, id keys, removed page). Headless UI: context menu Hide via `FindFlyoutMenuItem`, greyed look screenshot, click on hidden slide does not change active slide.

# Pinned Item Header Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pin the whole header block (icon, title, edit buttons, `ItemInfo`/arrangement pills) of the topmost real playlist item above the playlist scroller, so operators always see and can edit the arrangement of the song they are looking at.

**Architecture:** Extract the item card's header + `ItemInfo` into one control, `ItemHeaderView`, used by both the card and a second overlay instance in `PlaylistSlidesView`. A pure resolver (`PinnedHeaderResolver`) decides, from container tops in viewport coordinates, which item is pinned and how far the next item pushes the pin up. `PlaylistSlidesView` feeds it on scroll/layout/collection changes and points the overlay at the result.

**Tech Stack:** Avalonia 12.1.1 (AXAML, code-behind), ReactiveUI, MSTest, Avalonia.Headless UI tests.

**Spec:** `docs/superpowers/specs/2026-12-20-pinned-item-header-design.md`. One deviation, decided while planning: the spec lists the push-up effect as optional polish; this plan makes it required (Task 2), because without it `NavigateToItem` (scroll-to-item) can land the target's header underneath the previous item's pin. The spec is updated to match (Task 4).

## Global Constraints

- Pin **real items only**: skip `SectionHeadingItem`, `CommentItem`, `BlankItem` (items whose `ItemSlidesView` template is not the Fallback card). When one of those is topmost, keep showing the last pinnable item above it.
- "Looking at" = the topmost item in the playlist scroller (container whose top is at or above the viewport top). No new selection concept.
- Do not move, restyle or re-template the real header: the card must look and behave as today (flash overlay, `Flash()`, context menu, `ItemBorder_OnAttachedToVisualTree` fade-in).
- Arrangement/title/button actions in the pin act on the same item instance as the card. No data-model, undo or slide-generation change.
- No `find`/`grep` shellouts; use Glob/Grep scoped to a project dir. Never edit under `.claude/worktrees/`.
- Flyout/ContextMenu content is not in the window's visual tree (CLAUDE.md popup trap): anything opened from the pin must be clicked through in the running app (`tools\devtools.ps1`) before the work is called done.
- Run tests with `tools\test.ps1` (`-Project Tests|UiTests`, `-Filter <name>`). Commit only with the user's OK, and `git add` explicit paths: the working tree already holds unrelated uncommitted edits (`JustifiedWrapPanel.cs`, `ImageSlideInstance.cs`, ...). Ask before editing: master or worktree (user chose master for the spec; confirm for code).

## Review Focus

1. Empty playlist, a playlist of only section headings, or scrolled to the very top: no pin, no exception (Task 2 + 3 tests).
2. The pinned item is removed, moved or undone while pinned: the pin retargets or hides, with no stale `DataContext` left on it (Task 3 test).
3. A title is being edited in the pin when the scroll moves the pin to another item: the edit must commit to the item it started on (Task 3 test).
4. Thumbnail-size slider change / re-flow while pinned: pin stays correct and `LayoutUpdated` does not loop (Task 3 test).
5. Context-menu "Remove Item" / "Duplicate Item" from the pin act on the pinned item and leave no ghost pin (Task 3 test).

---

### Task 1: Extract `ItemContextMenu` and `ItemHeaderView` (no behaviour change)

**Files:**
- Create: `HandsLiftedApp.Core/Views/ItemContextMenu.cs`
- Create: `HandsLiftedApp.Core/Views/ItemHeaderView.axaml`, `HandsLiftedApp.Core/Views/ItemHeaderView.axaml.cs`
- Modify: `HandsLiftedApp.Core/Views/ItemSlidesView.axaml` (resource `ItemContextMenu` lines ~114-153; Fallback template header `Grid` + `<item:ItemInfo>` lines ~293-340)
- Modify: `HandsLiftedApp.Core/Views/ItemSlidesView.axaml.cs` (move the `MoveUpItem_OnClick` / `MoveDownItem_OnClick` / `DuplicateItem_OnClick` / `DeleteItem_OnClick` handlers out)
- Test: `HandsLiftedApp.UiTests/ItemHeaderViewTests.cs`

**Interfaces:**
- Produces: `public sealed class ItemContextMenu : ContextMenu` (namespace `HandsLiftedApp.Core.Views`), builds the same five entries (Move Up, Move Down, Duplicate Item, separator, Replace Item (no handler, as today), Remove Item) in its constructor and sends the same `MoveItemCommand` messages, taking the item from the clicked `MenuItem.DataContext`.
- Produces: `public partial class ItemHeaderView : UserControl` (namespace `HandsLiftedApp.Core.Views`), `DataContext` = an `Item`. Contains exactly what the card's Fallback template has today from the header `Grid` (icon, `TextBoxToggleButton` title, `ItemEditDockRoot`, `.flash-overlay` border) followed by `<item:ItemInfo VerticalAlignment="Top"/>`. Its header `DockPanel` uses `<views:ItemContextMenu/>` inline.
- Consumes (unchanged): `ItemEditDockRoot`, `ItemInfo`, `TextBoxToggleButton`, `ItemIcon`.

- [ ] **Step 1: Write the failing test** `ItemHeaderView_ShowsTitleAndArrangement` in `ItemHeaderViewTests.cs`: build a song as in `SlideMarksUiTests` line ~100 (`SongItem` registered in `Globals.Instance.SongLibraryIndex`, `new SongItemInstance(vm.Playlist) { SongId = data.UUID }`, 3 stanzas in `Arrangement`), host `new ItemHeaderView { DataContext = song }` alone in a `Window`, poll (bounded 3 s, `UiTestHelpers.Settle()` + `Task.Delay(20)`) until a `SongArrangementControl` descendant has 3 `PART_Container` pills. Assert: a `TextBox`/`TextBlock` shows `"Song"`, one `SongArrangementControl` exists, one `Border` with class `flash-overlay` exists. Screenshot `item-header-view`.
- [ ] **Step 2: Run** `tools\test.ps1 -Project UiTests -Filter ItemHeaderView_ShowsTitleAndArrangement`. Expected: build FAIL (`ItemHeaderView` undefined).
- [ ] **Step 3: Implement `ItemContextMenu`** in C# (one class, handlers private), then **`ItemHeaderView`**: move the header XAML verbatim from the card. Resources the moved XAML pulls from `ItemSlidesView`'s dictionary must exist when hosted elsewhere: define `FlashBrush` (Light/Dark `#e8833a`) in `ItemHeaderView.axaml` itself. Keep `x:CompileBindings="False"` like the card.
- [ ] **Step 4: Rewire `ItemSlidesView.axaml`**: Fallback template uses `<views:ItemHeaderView/>` in place of the header `Grid` + `ItemInfo`; the `ItemContextMenu` resource becomes `<views:ItemContextMenu x:Key="ItemContextMenu"/>` (Comment and SectionHeading templates still use it); delete the four moved handlers from the code-behind. `Flash()` still finds `.flash-overlay` because `ItemHeaderView` is a visual descendant.
- [ ] **Step 5: Run** the new test, then the whole UiTests project and `HandsLiftedApp.Tests` (`tools\test.ps1`). Expected: all PASS. Compare a before/after screenshot of the card (e.g. `slide-marks.png`) by eye: header looks identical.
- [ ] **Step 6: Commit** (with user OK): `git add` the files above; message `refactor: extract ItemHeaderView and ItemContextMenu from ItemSlidesView`.

---

### Task 2: `PinnedHeaderResolver` (pure logic)

**Files:**
- Create: `HandsLiftedApp.Core/Views/PinnedHeaderResolver.cs`
- Test: `HandsLiftedApp.Tests/Views/PinnedHeaderResolverTests.cs` (create the folder if missing; MSTest, no dispatcher needed)

**Interfaces:**
- Produces (namespace `HandsLiftedApp.Core.Views`):
  - `public readonly record struct PinCandidate(double TopInViewport, bool IsPinnable);` one per realized container, in list order; `TopInViewport` = container top relative to the scroller's top (negative once scrolled past).
  - `public readonly record struct PinPlacement(int Index, double OffsetY);` `OffsetY <= 0` is how far the pin is pushed up.
  - `public static class PinnedHeaderResolver` with `public static PinPlacement? Resolve(IReadOnlyList<PinCandidate> items, double pinHeight, double epsilon = 0.5)` and `public static bool IsPinnable(Item item)` (false for `SectionHeadingItem`, `CommentItem`, `BlankItem`; true otherwise).
- Rule for `Resolve`: let `k` = last index with `TopInViewport <= epsilon` (none: return `null`). Walk `k` back while `!IsPinnable`; none left: `null`. `OffsetY` = `Math.Clamp(nextTop - pinHeight, -pinHeight, 0)` where `nextTop` is the `TopInViewport` of the first pinnable candidate after the result index (none: `OffsetY = 0`).

- [ ] **Step 1: Write failing tests** (one `[TestMethod]` each, `pinHeight` 90 unless stated; candidates written `(top, pinnable)`):
  - `Resolve_EmptyList_ReturnsNull`
  - `Resolve_AllBelowViewportTop_ReturnsNull`: `[(200,t),(500,t)]`
  - `Resolve_TopmostItemScrolledPast_PinsIt`: `[(-300,t),(200,t)]` -> `Index 0, OffsetY 0`
  - `Resolve_PinsLastItemAtOrAboveTop`: `[(-500,t),(-100,t),(300,t)]` -> `Index 1`
  - `Resolve_ItemWithinEpsilon_CountsAsPassed`: `[(0.3,t)]` -> `Index 0`
  - `Resolve_SectionHeadingTopmost_KeepsLastRealItem`: `[(-500,t),(-100,f),(300,t)]` -> `Index 0`
  - `Resolve_OnlySectionAbove_ReturnsNull`: `[(-100,f),(300,t)]` -> `null`
  - `Resolve_NextItemApproaching_PushesPinUp`: `[(-500,t),(30,t)]` -> `Index 0, OffsetY -60`
  - `Resolve_NextItemFarAway_NoPush`: `[(-500,t),(200,t)]` -> `OffsetY 0`
  - `Resolve_NextPinnableBehindSection_StillPushes`: `[(-500,t),(10,f),(40,t)]` -> `Index 0, OffsetY -50` (the section at 10 does not push; the next pinnable at 40 does)
  - `IsPinnable_FalseForSectionCommentBlank_TrueForSong`: `new SectionHeadingItem()`, `new CommentItem()`, `new BlankItem()` false; `new SongItem()` true.
- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter PinnedHeaderResolver`. Expected: FAIL (type undefined).
- [ ] **Step 3: Implement** the two records and the static class per the rule above.
- [ ] **Step 4: Run** the same filter. Expected: all PASS.
- [ ] **Step 5: Commit** (with user OK): `feat: PinnedHeaderResolver decides which item header to pin`.

---

### Task 3: Overlay pin in `PlaylistSlidesView`

**Files:**
- Modify: `HandsLiftedApp.Core/Views/PlaylistSlidesView.axaml` (add overlay inside `Grid Name="parentWrapper"`, after the `CustomScrollViewer`, before the loading overlay)
- Modify: `HandsLiftedApp.Core/Views/PlaylistSlidesView.axaml.cs` (`UpdatePinnedHeader()` + triggers)
- Test: `HandsLiftedApp.UiTests/PinnedHeaderUiTests.cs`

**Interfaces:**
- Consumes: `PinnedHeaderResolver.Resolve` / `PinCandidate` / `PinPlacement` (Task 2), `ItemHeaderView` (Task 1).
- Produces: named parts `PinnedHeaderHost` (`Border`, top-aligned, `IsVisible=false` by default) wrapping `PinnedHeader` (`ItemHeaderView`); `internal double PinReserve` on `PlaylistSlidesView` (last measured pin height, `0` until the pin has been shown once; used by Task 4).
- AXAML: host `Border` gets a `RenderTransform` `TranslateTransform` (Y driven by `PlacementOffsetY`), an opaque card-matching background and bottom edge (own `BackgroundBrush` Light/Dark entries in `PlaylistSlidesView.Resources`: `#f6f4fe` / `#3b3349`), `Margin="14,0,<scrollbar width>,0"` so the scrollbar is not covered, `MaxHeight` about 40% of the scroller height with `ClipToBounds` (very tall PPT/PDF status rows must not eat the viewport; exact value is the builder's call), `ZIndex` above the scroller.

- [ ] **Step 1: Write failing UI tests** in `PinnedHeaderUiTests.cs` (helper `Open()` builds a 600-high `MainWindow`, registers songs like `SlideMarksUiTests` ~line 100, adds `SongItemInstance`s with 3 stanzas each plus a `SectionHeadingItem`; polls until slides exist; finds `PlaylistSlidesView`, its `ScrollViewer` named `scrollViewer`, `PinnedHeaderHost`, `PinnedHeader`):
  - `Pin_HiddenAtTop`: offset 0 -> `PinnedHeaderHost.IsVisible == false`. (Review Focus 1: also an empty playlist and a section-only playlist: no pin, no throw.)
  - `Pin_ShowsTopmostSongAfterScrolling`: set `scrollViewer.Offset` past song 1's card -> host visible, `PinnedHeader.DataContext == song1`, a `SongArrangementControl` inside it shows 3 pills; screenshot `pinned-header` and read it.
  - `Pin_FollowsToNextSong_AndSkipsSection`: scroll so a section heading is topmost -> `DataContext` stays the song above it; scroll to song 2 -> `DataContext == song2`.
  - `Pin_RetargetsWhenPinnedItemRemoved` (Focus 2): remove the pinned song from `vm.Playlist.Items`, settle -> `DataContext` is a surviving item or the host is hidden, never the removed song.
  - `Pin_ArrangementEditShowsInBothViews`: remove a stanza via the pinned `SongArrangementControl`'s item context menu ("Remove") -> `song.Arrangement.Count` drops by 1 and the card's pills also drop.
  - `Pin_ContextMenuRemoveItem_RemovesPinnedItem` (Focus 5): invoke "Remove Item" from the pin's header context menu -> item gone from the playlist, pin not showing it.
  - `Pin_TitleEditCommitsToOriginalItem` (Focus 3): start a title edit in the pin, change the text, then move the scroll so the pin retargets, then commit -> the first song's `Title` has the edit, the second's does not. If the editor cannot be driven headless, assert on the retarget not changing any title and flag it for the Task 4 live click-through.
  - `Pin_StableAfterThumbnailSizeChange` (Focus 4): change `Globals.Instance.AppPreferences.SlideThumbnailSizeMultiplier`, settle several times -> no exception, pin `DataContext` still the topmost song, and a bounded poll shows layout settles (no endless `LayoutUpdated`).
  - `Pin_PushedUpByNextItem`: scroll so song 2's top is 30 px below the viewport top -> host's `TranslateTransform.Y` is between `-PinnedHeaderHost.Bounds.Height` and 0 and < 0.
- [ ] **Step 2: Run** `tools\test.ps1 -Project UiTests -Filter PinnedHeader`. Expected: build FAIL / tests FAIL (parts missing).
- [ ] **Step 3: Add the overlay XAML** described in Interfaces.
- [ ] **Step 4: Implement `private void UpdatePinnedHeader()`** in `PlaylistSlidesView.axaml.cs`: for each realized container `listBox.ContainerFromIndex(i)` (stop at the first null) build `new PinCandidate(c.TranslatePoint(default, scrollViewer)?.Y ?? double.MaxValue, PinnedHeaderResolver.IsPinnable(item))` where `item` is `listBox.Items[i] as Item`; call `Resolve(candidates, PinReserve)`. Result null: hide the host and clear `PinnedHeader.DataContext`. Otherwise assign `DataContext` only when it differs (a re-assign mid-edit would reset the title box), show the host, set the transform Y from `OffsetY`, and record `PinReserve = PinnedHeaderHost.Bounds.Height` when above 0. Guard against re-entrancy so setting visibility/transform cannot trigger a layout loop (compare before assigning).
- [ ] **Step 5: Wire triggers**: a separate `scrollViewer.GetObservable(ScrollViewer.OffsetProperty)` subscription (NOT the existing spy-scroll one, which returns early while `_isScrollAnimating`; the pin must keep updating during animated scrolls); `scrollViewer.LayoutUpdated` (covers re-flow, add/remove, thumbnail size); and `Items` collection changes of the playlist. Dispose/unsubscribe with the view.
- [ ] **Step 6: Run** the filter. Expected: all PASS. Read `pinned-header.png`.
- [ ] **Step 7: Run** the full `tools\test.ps1` (also loop `-NoBuild -Repeat 10` on `PinnedHeader`, the poll-based tests can be timing sensitive). Expected: PASS, no flakes.
- [ ] **Step 8: Commit** (with user OK): `feat: pin the topmost item's header above the playlist`.

---

### Task 4: Scroll inset, live click-through, docs

**Files:**
- Modify: `HandsLiftedApp.Core/Views/PlaylistSlidesView.axaml.cs` (`BringDescendantIntoView`, lines ~380-440)
- Modify: `docs/superpowers/specs/2026-12-20-pinned-item-header-design.md` (push-up now required; link plan), `CLAUDE.md` (short "Pinned item header" section)
- Create: `docs/superpowers/plans/2026-12-20-pinned-item-header-manual-checklist.md`
- Test: add to `HandsLiftedApp.UiTests/PinnedHeaderUiTests.cs`

**Interfaces:**
- Consumes: `PinReserve` (Task 3).

- [ ] **Step 1: Write failing test** `FocusSelectedItem_SlideIsNotUnderPin`: with the pin visible and a slide of a lower song selected, send `FocusSelectedItem` (`MessageBus`), settle, then assert the selected slide container's top in scroller coordinates is `>= PinnedHeaderHost.Bounds.Height - 1` (its top edge is not covered). Also `NavigateToItem_TargetHeaderNotCovered`: send `NavigateToItemMessage { Index = 3 }`, wait for the scroll animation (bounded poll), assert the pin's `DataContext` is not an item whose pin region covers item 3's header (item 3 header top in viewport >= pin bottom after push-up, or the pin is item 3 itself).
- [ ] **Step 2: Run** the filter. Expected: FAIL for the first (slide lands under the pin).
- [ ] **Step 3: Implement**: in `BringDescendantIntoView` add `PinReserve` to the top-edge test and target (`rect.Y - Ypadding - PinReserve < offset.Y` / `offset.WithY(rect.Y - Ypadding - PinReserve)`). Leave `NavigateToItem` alone unless the second test fails; if it does, fix by adjusting the pin rule, not by changing the scroll target.
- [ ] **Step 4: Run** the full suite (`tools\test.ps1`). Expected: PASS.
- [ ] **Step 5: Live click-through** with `tools\devtools.ps1 start` (empty throw-away profile): add 3 songs and a section, scroll, then `shot` and READ the image. Check by `/click` or `/pointer`: pin title edit, **Edit** button opens the song editor, drag a pill, "+" insert flyout adds a stanza, pill context menu Repeat and Remove, header right-click menu (Move Up/Down, Duplicate, Remove Item), thumbnail size slider while pinned. Record results in the manual checklist file (flyout items are not in `/tree`: use `/prop` `IsSubMenuOpen` + `/key` per CLAUDE.md). `tools\devtools.ps1 stop` afterwards.
- [ ] **Step 6: Docs**: update the spec (push-up required, plan link), add the CLAUDE.md section (what the pin is, `ItemHeaderView` shared by card and pin, `PinnedHeaderResolver`, "never edit the card header without checking the pin", pin reserve in `BringDescendantIntoView`).
- [ ] **Step 7: Commit** (with user OK): `feat: scroll-to-slide respects the pinned header; docs and manual checklist`.

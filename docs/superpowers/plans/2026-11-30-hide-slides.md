# Hide / Unhide Slides Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let the operator hide/unhide any slide of a media group from its context menu; hidden slides persist in the playlist XML, show greyed in the slides view, are skipped by next/prev/autoplay, and can't be clicked live.

**Architecture:** `IsHidden` lives on the persisted `MediaGroupItem.GroupItem` (plus a saved `SlideKey` on `MediaItem` so Sync can re-apply it through the existing `SlideIdentity` matching). The runtime `Slide` mirrors it. One `SlideVisibility` helper does every "next/previous visible slide" lookup; `PlaylistInstance` navigation, autoplay and the click path all go through it. Hide/unhide is one undoable `GroupSlideAction`.

**Tech Stack:** C# / .NET 10, Avalonia 12, ReactiveUI, MSTest (`HandsLiftedApp.Tests`, `HandsLiftedApp.UiTests`). Run tests with `tools\test.ps1` (`-Project Tests -Filter Name`).

**Spec:** `docs/superpowers/specs/2026-11-30-hide-slides-design.md`

## Global Constraints

- Work only in this worktree (`.claude/worktrees/hide-slides`, branch `worktree-hide-slides`). Never edit the main checkout.
- XML: `IsHidden` is omitted when false (old files load unchanged); `SlideKey` omitted when null.
- Applies to media groups only (`MediaGroupItem and IItemInstance`); song/scripture slides never hidden.
- Never navigate the projector as a side effect of hide/unhide (the live slide stays live).
- Hide/unhide is undoable (one step for all marked slides); Sync stays non-undoable.
- Group slides are addressed by **index** inside `GroupSlideAction` (CLAUDE.md undo rules); never hold item instances.
- Log calls: use "-" not an em dash. No `find`/`grep` shell-outs; scope Grep/Glob to a project folder, never `.claude/worktrees` roots.
- Commit messages end with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Review Focus

Failure modes the spec implies but the happy-path tasks don't pin; each has a test in the owning task:
1. Every slide in a group hidden: Next/Prev skip the item entirely, autoplay does nothing (Tasks 2, 3).
2. The live slide is hidden, then Next/Prev: moves to the neighbouring *visible* slide, not stuck or onto a hidden one (Task 2).
3. Looping group whose tail is hidden: loop-back lands on the first *visible* slide (Task 2).
4. Delete a group containing hidden slides, then undo: hidden flags come back (snapshot XML round trip) (Task 4).
5. Sync where a hidden page was removed, or where several pages are pixel-identical (same `sha:` key): no crash, one-to-one matching, nothing extra hidden (Task 5).

---

## File Structure

| File | Responsibility |
|---|---|
| `HandsLiftedApp.Data/Models/Items/MediaGroupItem.cs` | `GroupItem.IsHidden`, `MediaItem.SlideKey` (XML) |
| `HandsLiftedApp.Data/Models/Slides/Slide.cs` | runtime `Slide.IsHidden` (`[XmlIgnore]`, reactive) |
| `HandsLiftedApp.Core/CreateItem.cs`, `.../Items/MediaGroupItemInstance.cs` | copy `IsHidden` from group item onto generated slide |
| `HandsLiftedApp.Core/Models/RuntimeData/SlideVisibility.cs` (new) | pure next/prev/first/last visible lookups |
| `HandsLiftedApp.Core/Models/PlaylistInstance.cs` | next/prev/navigate use `SlideVisibility` |
| `HandsLiftedApp.Core/Utils/AutoAdvanceTimerController.cs` | autoplay target via `SlideVisibility` |
| `HandsLiftedApp.Core/Models/RuntimeData/SlideIdentity.cs` | `KeyFor`, `CarryHidden`, `ISlideKeyed` |
| `HandsLiftedApp.Core/Undo/GroupSlideHiddenAction.cs` (new), `GroupSlideActions.cs` | `SetGroupSlidesHiddenAction`, `GroupSlideEdits.SetHidden` |
| `PDF/PowerPoint/GoogleSlides *ItemInstance.cs` | implement `ISlideKeyed`; call `CarryHidden` in Sync |
| `HandsLiftedApp.Core/ViewModels/MainViewModel.cs`, `Models/UI/SlideMarks.cs` | `ToggleSlideHiddenCommand`, menu headers |
| `HandsLiftedApp.Controls/ListBoxItem.axaml`, `Behaviours/SlideThumbnailBehavior.cs` | menu items, greyed style, click guard |

---

### Task 1: Data model, XML, and slide mirror

**Files:**
- Modify: `HandsLiftedApp.Data/Models/Items/MediaGroupItem.cs` (`GroupItem`, `MediaItem`)
- Modify: `HandsLiftedApp.Data/Models/Slides/Slide.cs`
- Modify: `HandsLiftedApp.Core/CreateItem.cs:81` (`GenerateMediaContentSlide`)
- Modify: `HandsLiftedApp.Core/Models/RuntimeData/Items/MediaGroupItemInstance.cs:62` (`GetOrCreateSlide`)
- Test: `HandsLiftedApp.Tests/Models/Items/HiddenSlideTests.cs` (new)

**Interfaces:**
- Produces: `bool MediaGroupItem.GroupItem.IsHidden { get; set; }` (reactive, XML attribute `IsHidden`, `[DefaultValue(false)]`); `string? MediaGroupItem.MediaItem.SlideKey { get; set; }` (reactive, XML attribute, null omitted); `bool Slide.IsHidden { get; set; }` (`[XmlIgnore]`, `RaiseAndSetIfChanged`).
- Generated slides always carry their item's current `IsHidden` (all five generate loops go through `CreateItem.GenerateMediaContentSlide`; the `MediaGroupItemInstance` cache-hit path sets it explicitly).

- [ ] **Step 1: Write failing tests** in `HiddenSlideTests` (model on `HandsLiftedDocXmlSerializerTests` for the temp dir + `HandsLiftedDocXmlSerializer.SerializePlaylist/DeserializePlaylist`):
  - `HiddenFlagAndSlideKey_RoundTripThroughPlaylistXml`: playlist with one `MediaGroupItemInstance` of 3 `MediaItem`s, item 1 `IsHidden = true, SlideKey = "sha:AB"`; after round trip item 1 hidden with that key, items 0 and 2 not hidden, `SlideKey == null`.
  - `VisibleItem_WritesNoIsHiddenOrSlideKeyAttribute`: serialized file text contains neither `IsHidden` nor `SlideKey` when nothing is hidden.
  - `GenerateSlides_MirrorsIsHiddenOntoSlides`: `MediaGroupItemInstance`, items A,B; B hidden; `GenerateSlides()`; `Slides[1].IsHidden` true, `Slides[0].IsHidden` false.
  - `GenerateSlides_ReusedSlideInstanceFollowsLaterToggle`: after the above, set `Items[1].IsHidden = false`, `GenerateSlides()`; the *same* `Slide` instance (`Assert.AreSame` with the one captured before) now has `IsHidden == false`.
  - `PdfGroup_GenerateSlides_MirrorsIsHidden`: `PDFSlidesGroupItemInstance`, same idea (new slide objects each time).
- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter HiddenSlideTests`; Expected: FAIL (compile error: no `IsHidden`).
- [ ] **Step 3: Implement** the three properties as listed in Interfaces. `CreateItem.GenerateMediaContentSlide`: set `slide.IsHidden = item.IsHidden` on every non-null return path (including `slideItem.SlideData`). `GetOrCreateSlide`: set `slide.IsHidden = item.IsHidden` on the cache-hit return too.
- [ ] **Step 4: Run** the same filter; Expected: PASS. If the XML tests fail because the serializer writes the instance type, check how `HandsLiftedDocXmlSerializer` maps items and adjust attribute placement only, not the contract.
- [ ] **Step 5: Commit** `feat: IsHidden on group items and slides, persisted in XML`.

---

### Task 2: `SlideVisibility` helper and playlist navigation

**Files:**
- Create: `HandsLiftedApp.Core/Models/RuntimeData/SlideVisibility.cs`
- Modify: `HandsLiftedApp.Core/Models/PlaylistInstance.cs` (`GetNextSlide`:760, `GetPreviousSlide`:847, `getNextNavigatableItem`:832, `getPreviousNavigatableItem`:913, `NavigateToReference`:676)
- Test: `HandsLiftedApp.Tests/Models/SlideVisibilityTests.cs` (new, pure), `HandsLiftedApp.Tests/Models/PlaylistInstanceHiddenSlideTests.cs` (new, use `DispatcherTestThread.Run` like `SyncSlideHoldTests`)

**Interfaces:**
- Consumes: `Slide.IsHidden` (Task 1).
- Produces (public static class `SlideVisibility`, namespace `HandsLiftedApp.Core.Models.RuntimeData`):
  - `int NextVisibleIndex(IReadOnlyList<Slide> slides, int from, int step, bool wrap)` - first index after `from` in direction `step` (+1/-1) whose slide is not hidden, or -1. `from` may be -1 or `Count`. With `wrap`, scanning continues around the list and may return `from` itself last.
  - `int FirstVisibleIndex(IReadOnlyList<Slide>)`, `int LastVisibleIndex(IReadOnlyList<Slide>)`, `bool HasVisible(IReadOnlyList<Slide>)`.

- [ ] **Step 1: Failing pure tests** (`SlideVisibilityTests`, slides are `new BlankSlide { IsHidden = ... }`): next skips hidden in both directions; returns -1 at end without wrap; with wrap returns first visible; all hidden returns -1 for every method; `from = -1` and `from = Count` work; single visible slide with wrap returns its own index.
- [ ] **Step 2: Failing navigation tests** (`PlaylistInstanceHiddenSlideTests`; build `PlaylistInstance` with `MediaGroupItemInstance`s of `MediaItem`s, call `GenerateSlides()`, hide via `Items[i].IsHidden = true` + `GenerateSlides()`):
  - `Next_SkipsHiddenSlide`; `Previous_SkipsHiddenSlide`.
  - `Next_FromLiveSlideThatWasHidden_GoesToNextVisible` (Review Focus 2): select slide 1, hide slide 1, `GetNextSlide().SlideIndex == 2`; previous likewise.
  - `Next_AtEndOfItemWithHiddenTail_EntersNextItemAtItsFirstVisibleSlide`; `Previous_EntersPreviousItemAtItsLastVisibleSlide`.
  - `Next_ItemWithAllSlidesHidden_IsSkipped`; `Previous_ItemWithAllSlidesHidden_IsSkipped` (Review Focus 1).
  - `Next_LoopingGroupWithHiddenTail_LoopsToFirstVisible` (Review Focus 3; `IsLooping = true`; check how `SlidesGroupItem` vs `MediaGroupItem` is tested at the existing loop branch and keep that type check).
  - `NavigateToReference_HiddenSlide_DoesNothing`: `SelectedSlideIndex` and `SelectedItemIndex` unchanged.
  - `NavigateToReference_VisibleSlide_StillWorks` (guard against over-blocking); song/scripture items unaffected (existing `PlaylistInstanceScriptureNavigationTests` still pass).
- [ ] **Step 3: Run** `tools\test.ps1 -Project Tests -Filter "SlideVisibility|PlaylistInstanceHiddenSlide"`; Expected: FAIL.
- [ ] **Step 4: Implement `SlideVisibility`** as specified (index scan, no allocation needed).
- [ ] **Step 5: Wire `PlaylistInstance`.** `GetNextSlide`: (a) no-selected-item and look-ahead branches use `SlideVisibility.FirstVisibleIndex(item.Slides)` instead of 0 and `Slide = Slides.ElementAtOrDefault(thatIndex)`; (b) the "navigate forward within item" branch triggers when `NextVisibleIndex(slides, SelectedSlideIndex, +1, false) >= 0` and returns that index; (c) the loop branch triggers when `IsLooping`, branch (b) failed, and `FirstVisibleIndex >= 0`, returning that index (replaces the `Count == SelectedSlideIndex + 1` test). `GetPreviousSlide` mirrors this with -1/`LastVisibleIndex`. `getNext/PreviousNavigatableItem` use `SlideVisibility.HasVisible(itemInstance.Slides)` instead of `Slides.Count > 0`. `NavigateToReference`: right after `targetItemInstance` is resolved, return early if `slideReference.SlideIndex` points at a slide with `IsHidden == true`.
- [ ] **Step 6: Run** the filter, then the whole `Tests` project (`tools\test.ps1 -Project Tests`); Expected: all PASS.
- [ ] **Step 7: Commit** `feat: next/prev/click skip hidden slides`.

---

### Task 3: Autoplay skips hidden slides

**Files:**
- Modify: `HandsLiftedApp.Core/Utils/AutoAdvanceTimerController.cs:134` (`ApplyTimerConfig`)
- Test: `HandsLiftedApp.Tests/Utils/AutoAdvanceHiddenSlideTests.cs` (new)

**Interfaces:**
- Consumes: `SlideVisibility.NextVisibleIndex` (Task 2).
- Produces: `internal static int AutoAdvanceTimerController.NextSlideIndex(IItemInstance item)` returning `SlideVisibility.NextVisibleIndex(item.Slides, item.SelectedSlideIndex, +1, wrap: true)` (-1 when no slide is visible).

- [ ] **Step 1: Failing tests:** `NextSlideIndex_SkipsHiddenSlide`; `NextSlideIndex_WrapsToFirstVisibleAfterLast` (autoplay wraps regardless of `IsLooping`, as today); `NextSlideIndex_AllHidden_ReturnsMinusOne` (Review Focus 1); `NextSlideIndex_NoHidden_MatchesOldModuloBehaviour` (e.g. 3 slides, selected 2 -> 0).
- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter AutoAdvanceHiddenSlide`; Expected: FAIL (no method).
- [ ] **Step 3: Implement** `NextSlideIndex`; in `ApplyTimerConfig` replace `(SelectedSlideIndex + 1) % Count` with it. Compute the index *before* `SetAdvancing(true)`; if it is -1 return without advancing (timer stays stopped, UI shows paused).
- [ ] **Step 4: Run** the filter; Expected: PASS.
- [ ] **Step 5: Commit** `feat: autoplay skips hidden slides`.

---

### Task 4: Undoable hide/unhide action and slide keys

**Files:**
- Modify: `HandsLiftedApp.Core/Models/RuntimeData/SlideIdentity.cs` (add `ISlideKeyed`, `KeyFor`)
- Modify: `PDFSlidesGroupItemInstance.cs`, `PowerPointPresentationItemInstance.cs`, `GoogleSlidesGroupItemInstance.cs` (implement `ISlideKeyed`)
- Create: `HandsLiftedApp.Core/Undo/GroupSlideHiddenAction.cs`
- Modify: `HandsLiftedApp.Core/Undo/GroupSlideActions.cs` (`GroupSlideEdits.SetHidden`)
- Test: `HandsLiftedApp.Tests/Undo/GroupSlideHiddenTests.cs` (new; reuse the `Group(...)`/`Paths(...)` helper style of `GroupSlideActionsTests`)

**Interfaces:**
- Consumes: `GroupItem.IsHidden`, `MediaItem.SlideKey` (Task 1); `GroupSlideAction` base (`DoCore/UndoCore`, `ItemAt`).
- Produces:
  - `public interface ISlideKeyed { IReadOnlyList<string?>? SlideKeys { get; } }` (Core, `HandsLiftedApp.Core.Models.RuntimeData`); the three sync instances return their private `_slideKeys`.
  - `internal static string? SlideIdentity.KeyFor(MediaGroupItem group, int index)` - if `group is ISlideKeyed { SlideKeys: { } keys }` and `keys.Count == group.Items.Count` return `keys[index]`; else if the item is a `MediaItem` with a path return `KeysFor(new[]{path}, null)[0]` (sha); else null.
  - `public static void GroupSlideEdits.SetHidden(MediaGroupItem group, IReadOnlyList<int> indices, bool hidden, string? description = null, bool regenerate = true)` - validates via `SortedDistinct`; records nothing if every addressed item already has `IsHidden == hidden`; default description "Hide Slide"/"Hide Slides"/"Unhide Slide"/"Unhide Slides".
  - `internal sealed class SetGroupSlidesHiddenAction : GroupSlideAction`: `DoCore` stores each item's old `IsHidden`/`SlideKey`, sets `IsHidden = hidden`, and sets `SlideKey` (for `MediaItem`s) to `KeyFor(group, i)` when hiding, `null` when unhiding; `UndoCore` restores both.

- [ ] **Step 1: Failing tests** (`GroupSlideHiddenTests`):
  - `Hide_SetsFlag_UndoRestores_RedoReapplies` (3 slides, hide index 1; `Items[1].IsHidden`; `Slides[1].IsHidden` after regenerate; undo then redo).
  - `HideSeveral_IsOneUndoStep`; `Unhide_ClearsSlideKey_UndoRestoresIt`.
  - `Hide_AlreadyHidden_RecordsNothing` (`p.UndoStack` has no new step).
  - `Hide_MediaItem_StoresSlideKey`: temp `.png` file with known bytes; `SlideKey` starts with `sha:`.
  - `Hide_PdfGroupWithSlideKeys_UsesGroupKey`: a `PDFSlidesGroupItemInstance` test subclass or reflection-set `_slideKeys` is acceptable; `SlideKey == "id:1"` style value taken from `SlideKeys`.
  - `DeleteGroupWithHiddenSlide_ThenUndo_HiddenFlagsReturn` (Review Focus 4; delete the item through `p.UndoStack` the way `PlaylistItemActionsTests` does, undo, assert flags).
  - `HideSlide_DoesNotChangeSelectedSlide` (selected slide stays selected, never navigates).
- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter GroupSlideHidden`; Expected: FAIL.
- [ ] **Step 3: Implement** the interface, `KeyFor`, the action and `SetHidden` per Interfaces. Description text goes through the existing undo menu text path unchanged.
- [ ] **Step 4: Run** the filter; Expected: PASS. Run `GroupSlideActionsTests` too; Expected: PASS.
- [ ] **Step 5: Commit** `feat: undoable hide/unhide of group slides`.

---

### Task 5: Hidden state survives Sync

**Files:**
- Modify: `HandsLiftedApp.Core/Models/RuntimeData/SlideIdentity.cs` (`CarryHidden`)
- Modify: `PDFSlidesGroupItemInstance.cs:188` (`ApplySlidesFromDirectory`, make it `internal` for the test), `PowerPointPresentationItemInstance.cs:333` (`ApplySlidesFromDirectory`), `GoogleSlidesGroupItemInstance.cs:219-237` (inside `Sync` callback)
- Test: `HandsLiftedApp.Tests/Undo/SlideIdentityHiddenTests.cs` (new; temp `.png` files with distinct bytes, `SlideIdentity` is `internal` and the tests assembly has `InternalsVisibleTo`)

**Interfaces:**
- Consumes: `SlideKey`/`IsHidden` (Task 1).
- Produces: `internal static void SlideIdentity.CarryHidden(IReadOnlyList<MediaGroupItem.GroupItem> oldItems, IReadOnlyList<MediaGroupItem.GroupItem> newItems, IReadOnlyList<string?> newKeys, IReadOnlyList<string> newFiles)`. For each old hidden `MediaItem` with a `SlideKey` (in old order): pick the unused new index with an equal key, closest to the old index (same tie rule as `MapIndex`, **one-to-one**: a new slide is claimed at most once); if none and the old key starts with `sha:` while `newKeys` are not `sha:` keys, retry against lazily computed `KeysFor(newFiles, null)`. Matched new `MediaItem` gets `IsHidden = true` and `SlideKey = newKeys[j]`. Unmatched old hidden slides are dropped.
- Each Sync call site: capture `var oldItems = Items.ToList();` before `Items = newItems`, then call `CarryHidden(oldItems, newItems, newKeys, files)` after `newKeys` is computed and **before** `GenerateSlides()`.

- [ ] **Step 1: Failing tests** (`SlideIdentityHiddenTests`):
  - `CarryHidden_SameFileContent_ReHidesAtNewPosition` (pages A,B,C hidden B; new order C,B,A,D -> only B hidden, new `SlideKey` set).
  - `CarryHidden_RemovedPage_IsDropped` (Review Focus 5; nothing hidden afterwards).
  - `CarryHidden_IdenticalPages_AreMatchedOneToOne` (Review Focus 5; old hidden item at index 1 of two identical pages; new has two identical pages -> exactly one hidden, the closest).
  - `CarryHidden_IdKeys_Match` (newKeys `id:s1,id:s2,id:s3`, old hidden `SlideKey = "id:s2"`).
  - `CarryHidden_OldShaKeyNewIdKeys_FallsBackToHash`: old hidden key `sha:<hash of file X>`, `newKeys` are `id:` keys, `newFiles` contains a file with the same bytes as X -> that slide is hidden.
  - `CarryHidden_NoHiddenOldItems_TouchesNothing`; `CarryHidden_SlideItems_Ignored`.
  - `PdfApplySlidesFromDirectory_KeepsHiddenPages`: `PDFSlidesGroupItemInstance` with hidden page, temp dir containing the (re-ordered) pngs, call `ApplySlidesFromDirectory(dir)`; the matching new slide `IsHidden`.
- [ ] **Step 2: Run** `tools\test.ps1 -Project Tests -Filter SlideIdentityHidden`; Expected: FAIL.
- [ ] **Step 3: Implement** `CarryHidden` and wire the three call sites per Interfaces.
- [ ] **Step 4: Run** the filter plus `SyncSlideHoldTests`; Expected: PASS.
- [ ] **Step 5: Commit** `feat: keep hidden slides hidden across Sync`.

---

### Task 6: Context menu, greyed thumbnail, click guard

**Files:**
- Modify: `HandsLiftedApp.Core/ViewModels/MainViewModel.cs` (add `ToggleSlideHiddenCommand` next to `DeleteSlideCommand`:161 and the property near :892)
- Modify: `HandsLiftedApp.Core/Models/UI/SlideMarks.cs` (`HideHeader`, `UnhideHeader`, raised in `Changed()`)
- Modify: `HandsLiftedApp.Controls/ListBoxItem.axaml` (two MenuItems near :272; `hidden` style near :337)
- Modify: `HandsLiftedApp.Controls/Behaviours/SlideThumbnailBehavior.cs`
- Test: `HandsLiftedApp.Tests/ViewModels/SlideMenuCommandsTests.cs` (extend), `HandsLiftedApp.UiTests/HiddenSlideUiTests.cs` (new; model on `SlideMarksUiTests` + `FindFlyoutMenuItem`/`ClickInPopup` from `MainWindowSmokeTests`)

**Interfaces:**
- Consumes: `GroupSlideEdits.SetHidden` (Task 4), `Slide.IsHidden`, `SlideMarks.Instance.ResolveIndices`.
- Produces: `ReactiveCommand<object, Unit> MainViewModel.ToggleSlideHiddenCommand` (parameter = `(Slide, group)` pair exactly like `DeleteSlideCommand`): `hide = !slide.IsHidden` (the clicked slide decides for all marked slides), `GroupSlideEdits.SetHidden(group, ResolveIndices(slide, group), hide)`, then `SlideMarks.Instance.Clear()`. `SlideMarks.HideHeader` = `Count > 1 ? $"Hide {Count} slides" : "Hide"`; `UnhideHeader` = `Count > 1 ? $"Unhide {Count} slides" : "Unhide"`.

- [ ] **Step 1: Failing view-model tests** (`SlideMenuCommandsTests` style): `ToggleSlideHidden_HidesSlide`; `ToggleSlideHidden_OnHiddenSlide_Unhides`; `ToggleSlideHidden_WithMarks_HidesAllMarked_ThenClearsMarks`; `HideHeader_ReflectsMarkCount`.
- [ ] **Step 2: Failing headless UI tests** (`HiddenSlideUiTests`): open main window with a media group of 3 image slides (as `SlideMarksUiTests` does), then
  - right-click slide 2 menu has "Hide" and no "Unhide"; clicking it sets `Items[1].IsHidden`, and the menu then offers "Unhide";
  - hidden thumbnail's `ListBoxItem` has class `hidden` and lower `Opacity`; **take a `Screenshot` and read it** to confirm it looks greyed;
  - a plain left click on the hidden thumbnail leaves `SelectedSlideIndex` unchanged; a left click on a visible one still navigates;
  - ctrl-click on a hidden thumbnail still marks it (marking never navigates);
  - song slides show no Hide item (menu is removed for song slides, existing behaviour).
- [ ] **Step 3: Run** `tools\test.ps1 -Project Tests -Filter SlideMenuCommands` and `-Project UiTests -Filter HiddenSlideUiTests`; Expected: FAIL.
- [ ] **Step 4: Implement.** Command and headers per Interfaces. `ListBoxItem.axaml`: two `MenuItem`s ("Hide" bound to `SlideMarks.HideHeader`, visible when the slide is not hidden; "Unhide" bound to `SlideMarks.UnhideHeader`, visible when hidden), both `Command="{Binding $parent[Window].DataContext.ToggleSlideHiddenCommand}"`, same `CommandParameter` MultiBinding and the same `isDuplicatableSlideConverter` visibility as Delete; style `ListBoxItem.hidden` sets `Opacity` to `0.4` (greying; adjust only if the screenshot reads badly). `SlideThumbnailBehavior`: keep the `hidden` class in sync with `Slide.IsHidden` (subscribe to the slide's `PropertyChanged` while attached; resync on `DataContextChanged`, like `SyncMarkedClass`); in `Source_PointerReleased`, a plain left click (`GestureFor(...) == None`) on a hidden slide returns before sending `NavigateToSlideReferenceAction`; mark gestures still work.
- [ ] **Step 5: Run** both filters, then both full projects (`tools\test.ps1`); Expected: all PASS. Also run `-NoBuild -Repeat 10` on `HiddenSlideUiTests` to catch timing flakes.
- [ ] **Step 6: Commit** `feat: Hide/Unhide in the slide context menu, greyed hidden thumbnails`.

---

### Task 7: Live-app check and manual checklist

**Files:**
- Create: `docs/superpowers/plans/2026-11-30-hide-slides-manual-checklist.md`

- [ ] **Step 1:** `tools\devtools.ps1 start`, create a playlist with an image group (5 images, autoplay 3s) and a PDF group; hide slide 3; confirm greyed in the strip, `shot` and **read the image**. `/click` hidden slide: stays on the old slide. Arrow keys skip it. Let autoplay run past it. Save, `stop`, `start -RealData` is **not** used; reload the saved playlist from the throw-away profile and confirm still hidden.
- [ ] **Step 2:** Write the checklist file listing what needs a human with a real mouse/projector: hide the *live* slide and press Next; right-click menu on a multi-selection; Sync a real PDF/PowerPoint after hiding a page; undo/redo from the Edit menu; stage display "next slide" preview skips hidden.
- [ ] **Step 3:** `tools\devtools.ps1 stop`; commit `docs: hide slides manual checklist`.

---

## Self-Review

- **Spec coverage:** persist in XML (T1); greyed in view + menu (T6); autoplay skip (T3); not clickable (T2 guard + T6 click guard); next/prev/remote/stage-next skip, loop-back, all-hidden item skip (T2); undo (T4); Sync survival incl. key fallback (T5); marks cleared after action (T6). Stage display "next slide" uses `GetNextSlide` (`PlaylistInstance` line 138), covered by T2. Remote control goes through `NavigateToReference`/`GetNextSlide`, covered by T2.
- **Type consistency:** `IsHidden`, `SlideKey`, `SlideVisibility.NextVisibleIndex/FirstVisibleIndex/LastVisibleIndex/HasVisible`, `ISlideKeyed.SlideKeys`, `SlideIdentity.KeyFor/CarryHidden`, `GroupSlideEdits.SetHidden`, `ToggleSlideHiddenCommand`, `SlideMarks.HideHeader/UnhideHeader` are used with the same names throughout.
- **My calls beyond the spec** (flag in review): marks are cleared after hide/unhide (consistent with delete/duplicate/move); the clicked slide's state decides hide-vs-unhide for a mixed multi-selection; the `sha:` hash fallback in `CarryHidden` (closes the "hide after restart, then Sync a PowerPoint" gap where the saved key is a hash but Sync keys are source ids); autoplay with no visible target stays stopped.

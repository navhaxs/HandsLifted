# Design Gallery Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the main window's Design panel with a horizontal gallery of designs that can be dragged onto songs, scripture, Slide Blocks and media groups.

**Architecture:** A UI-free rule (`DesignDrop`) decides what a drop does; one executor (`DesignDropApply`) does it; the outline and centre views only show an overlay and call those two. A new `DesignGallery` replaces `SlideThemeDesigner` in `DesignerView`; the designer window keeps the old control.

**Tech Stack:** C#, Avalonia 12.1.1, ReactiveUI, MSTest, Avalonia.Headless.

**Spec:** `docs/superpowers/specs/2027-01-02-design-gallery-design.md`

## Global Constraints

- Read CLAUDE.md first. Never run `find`/`grep` shellouts; work only in this worktree.
- Overlay text, exactly: `Link "X" to song`, `Link "X" to scripture`, `Apply "X" to N slides`, `Apply "X" to 1 slide` (whole target), `Apply "X" to slide` (one thumbnail).
- Song designs: songs only. Scripture designs: scripture only. General: both. Any design: Slide Blocks and media groups. Nothing else accepts.
- Applied layout is `SlideThemeApplier.DefaultKind(theme.Type)`.
- Every drop and every gallery action is exactly one undo step, in exactly one history.
- Live output gets no new push path: do not raise `ActiveSlide` from a drop.
- Previews never build slide instances.
- `SlideThemeDesigner` keeps its layout, list, settings and undo buttons in the designer window.
- "X" in overlay text is `theme.Name`.
- Tests: `tools\test.ps1 -Project Tests|UiTests -Filter <Name>`. New test bodies that touch `ReactiveObject`s use `DispatcherTestThread.Run` (Tests) or `HeadlessSession.Run` (UiTests).

## Review Focus

1. A drop on a media group leaves the playlist not marked unsaved: it must be dirty (Task 2).
2. Drag cancelled (Esc, released elsewhere) leaves an overlay on screen: no overlay remains (Task 6).
3. The dragged design was removed (undo, designer window) before the drop: refused, no exception (Task 6).
4. Two drops within 1.5 s merge into one undo step: they stay two (Task 2).
5. A hovered tile is removed (design deleted) and its timer keeps running: timer stops (Task 5).

## File structure

| File | Responsibility |
|---|---|
| `Core/Models/Library/DesignDrop.cs` | Accept/verb/slides rule, no UI |
| `Core/Models/Library/DesignDropApply.cs` | Performs a planned drop as one undo step |
| `Core/Undo/GroupLayoutAction.cs` | Apply-layout step for a media group, by item UUID and index |
| `Core/Undo/ExternalThemeEdit.cs` | Keeps gallery edits out of a designer window's history |
| `Core/Models/Library/DesignActions.cs` | Gallery add/duplicate/remove/move/default/import on the playlist history |
| `Core/Views/Designer/DesignGallery.axaml(.cs)` | Sections, "+" button, menus, opening the designer |
| `Core/Views/Designer/DesignTile.cs` | One tile: thumbnail, label, badges, hover cycling, drag start |
| `Core/Controls/DesignDragData.cs`, `DesignDropOverlay.cs` | Drag format; overlay on the adorner layer |

(`Core` = `HandsLiftedApp.Core`.)

---

### Task 1: Drop rules

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/DesignDrop.cs`
- Test: `HandsLiftedApp.Tests/Models/Library/DesignDropTests.cs`

**Interfaces:**
- Produces:

```csharp
public enum DesignDropEffect { Link, Apply }
public sealed record DesignDropPlan(DesignDropEffect Effect, ThemeLayoutKind? Kind,
    IReadOnlyList<CustomSlide> Slides, string Text);
public static class DesignDrop
{
    // slide: the thumbnail pointed at, null for the whole item. marked: that group's marked custom slides.
    public static DesignDropPlan? Plan(BaseSlideTheme theme, Item item,
        CustomSlide? slide = null, IReadOnlyCollection<CustomSlide>? marked = null);
}
```

- [ ] **Step 1: Write failing tests**
  - `Song_AcceptsSongAndGeneral_RefusesScripture`: Song and General give `Effect == Link`, `Kind == null`, text `Link "Blue" to song`; Scripture gives null.
  - `Scripture_AcceptsScriptureAndGeneral_RefusesSong`: text `Link "Blue" to scripture`.
  - `MissingSong_IsRefused`: a `SongItemInstance` whose `ResolvedSong` is null gives null.
  - `Group_WholeItem_CountsOnlySlidesWithABox`: group of two slides with text, one empty slide, one `MediaItem`: `Slides.Count == 2`, text `Apply "Blue" to 2 slides`, `Kind` is Stanza / FollowingSlides / Slide for Song / Scripture / General themes.
  - `Group_NoEligibleSlide_IsRefused`.
  - `Group_OneSlide` → `Apply "Blue" to slide`; a slide not in the group or without a box → null.
  - `Group_MarkedSlide_AppliesToAllMarked` → `Apply "Blue" to 2 slides`; pointing at an unmarked slide applies to it alone.
  - `SlideBlock_BehavesLikeGroup`, `PdfItemAndSectionHeading_AreRefused`.
- [ ] **Step 2:** `tools\test.ps1 -Project Tests -Filter DesignDropTests` → FAIL (type missing).
- [ ] **Step 3: Implement `DesignDrop.Plan`.** Song: `SongItemInstance` with `ResolvedSong != null`. Scripture: `ScriptureItemInstance`. Groups: `MediaGroupItemInstance` (includes `SlideBlockItemInstance`); candidates are `Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData)` filtered by `SlideThemeApplier.FindBody(s, kind) != null`.
- [ ] **Step 4:** Run again → PASS.
- [ ] **Step 5:** Commit `feat: design drop rules`.

---

### Task 2: Performing a drop

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/DesignDropApply.cs`, `HandsLiftedApp.Core/Undo/GroupLayoutAction.cs`
- Modify: `HandsLiftedApp.Core/Models/Library/SlideThemeApply.cs` (expose the localised layout)
- Test: `HandsLiftedApp.Tests/Undo/DesignDropApplyTests.cs` (set-up as in `ApplyThemeTests.cs` and `SlideBlockEditTests.cs`)

**Interfaces:**
- Consumes: Task 1.
- Produces:
  - `public static bool DesignDropApply.Execute(PlaylistInstance playlist, Item item, BaseSlideTheme theme, DesignDropPlan plan)`; false = nothing changed.
  - `internal static LayoutSnapshot SlideThemeApply.LocalisedLayout(BaseSlideTheme theme, ThemeLayoutKind kind, string? mediaLibraryPath)`, used by `Execute` as well.
  - `internal sealed class GroupLayoutAction : IUndoableAction, IPositionalAction` — holds playlist, item UUID, and per changed slide its index in `Items` plus before/after `SlideSnapshot`.

- [ ] **Step 1: Write failing tests**
  - `Link_SetsSongDesign_AsOneStep`: `item.Design == theme.Id`; one `Undo()` restores the old id.
  - `Link_Scripture_SetsDesignAndUndoes`.
  - `TwoDropsQuickly_AreTwoSteps`: drop A then B immediately; one undo leaves A.
  - `Group_Apply_IsOneStep_AndSurvivesGroupDeleteAndUndo`: apply, delete the group from the playlist, undo the delete, undo again: the slides of the **rebuilt** group have the old style; redo restyles them.
  - `Group_Apply_MarksPlaylistDirty`: after `MarkSaved`, a drop leaves the playlist dirty through its `PlaylistDirtyTracker`.
  - `Block_Apply_EditorClosed_GoesToPlaylistHistory`: the block's slides change; playlist undo restores.
  - `Block_Apply_EditorOpen_GoesToWindowHistory`: window undo restores; playlist `CanUndo` is false (put this one in UiTests if a window is needed).
- [ ] **Step 2:** `tools\test.ps1 -Project Tests -Filter DesignDropApply` → FAIL.
- [ ] **Step 3: Implement.**
  - Link: `playlist.UndoStack.EndMerge()`, then `SongItemInstance.Design = theme.Id` or `ScriptureItemInstance.ResolvedDesignTheme = theme` (the theme pickers' path; the existing recorders make the step), then `EndMerge()`. Do not record a second step. Return false when the id is already set.
  - Slide Block: `SlideBlockEditorWindow.Find(block.SlideBlockId)`; if open call its `ApplyTheme(theme, plan.Kind.Value, plan.Slides)` (first check the window's slide objects are the block's; map by position if not); else `SlideThemeApply.Execute(playlist.UndoStack, ...)`.
  - Media group: `GroupLayoutAction`; each write inside `ExternalSlideEdit.Begin(slide)`; `Do`/`Undo` find the group by UUID in `playlist.Items` and throw `InvalidOperationException` if it is gone.
  - Catch the same exceptions as `SlideBlockEditorWindow.ApplyTheme` and send the same `MessageWindowViewModel` ("Couldn't apply the theme").
- [ ] **Step 4:** Run → PASS. Also `-Filter ApplyTheme` still passes.
- [ ] **Step 5:** Commit `feat: apply or link a dropped design as one undo step`.

---

### Task 3: Gallery actions on the playlist history

**Files:**
- Create: `HandsLiftedApp.Core/Undo/ExternalThemeEdit.cs`, `HandsLiftedApp.Core/Models/Library/DesignActions.cs`
- Modify: `HandsLiftedApp.Core/Undo/ThemeEditRecorder.cs`, `HandsLiftedApp.Core/Views/Designer/SlideThemeDesigner.axaml.cs` (use the shared remove rule, duplicate and export/import helpers)
- Test: `HandsLiftedApp.Tests/Undo/DesignActionsTests.cs`

**Interfaces:**
- Produces:

```csharp
internal static class ExternalThemeEdit { bool IsActive { get; } IDisposable Begin(); }
public sealed class DesignActions
{
    public DesignActions(PlaylistInstance playlist);   // steps go on playlist.UndoStack
    public BaseSlideTheme Add(SlideThemeType type);
    public BaseSlideTheme Duplicate(BaseSlideTheme theme);      // name "{Name} (Copy)"
    public void AddImported(BaseSlideTheme theme);              // new Id if it clashes
    public string? Remove(BaseSlideTheme theme);                // null if removed, else the refusal title
    public void MoveTo(BaseSlideTheme theme, SlideThemeType type);
    public void SetDefault(BaseSlideTheme theme, DefaultThemeKind kind);
    public static string? RemoveRefusal(BaseSlideTheme theme, PlaylistInstance playlist, AppPreferencesViewModel? prefs);
}
```

Refusal titles, unchanged: `Cannot remove a theme that is set as a default`, `Must have at least one slide theme`.

- [ ] **Step 1: Write failing tests:** one per method asserting the change, `Undo()` reverses it and `Redo()` repeats it; both refusals record nothing; `DesignerRecorder_DoesNotAlsoRecord`: with a `ThemeEditRecorder` on a second stack over the same collection, add / move / remove, their undo and redo leave that stack's `CanUndo` false; a direct edit afterwards is still recorded there once.
- [ ] **Step 2:** `tools\test.ps1 -Project Tests -Filter DesignActions` → FAIL.
- [ ] **Step 3: Implement.** Reuse `ThemeStructureAction`, `ThemeEditAction` (for Move, description `Move Theme`, no-op resync) and `SetDefaultThemeAction`; wrap theme actions in an `IUndoableAction` that runs `Do`/`Undo` inside `ExternalThemeEdit.Begin()`. In `ThemeEditRecorder`, while `IsActive`: record nothing, but still hook/unhook themes and refresh `_last`.
- [ ] **Step 4:** Run → PASS; `-Filter ThemeEditRecorder` still passes.
- [ ] **Step 5:** Commit `feat: design actions on the playlist history`.

---

### Task 4: The gallery replaces the panel

**Files:**
- Create: `HandsLiftedApp.Core/Views/Designer/DesignGallery.axaml(.cs)`, `DesignTile.cs`
- Modify: `DesignerView.axaml` (Design tab hosts `<designer:DesignGallery />`), `SlideThemeDesigner.axaml(.cs)` (delete `PreviewOnly`, `PreviewOnlyPanel`, `OpenDesignerButton`, `OpenedDesigner` and the preview methods)
- Test: replace `HandsLiftedApp.UiTests/DesignerPanelUiTests.cs`

**Interfaces:**
- Consumes: `DesignActions` (Task 3).
- Produces: `DesignTile : UserControl` with `BaseSlideTheme Design { get; }`; `DesignGallery` with `internal SlideDesignerWindow? OpenedDesigner`, controls named `AddDesignButton` and `GalleryScroller`; DataContext is `MainViewModel`.

Layout: one horizontal `ScrollViewer`, left aligned; per non-empty type (`ThemePickerItems.GroupOrder`, titles `ThemePickerItems.GroupTitle`) a `TextBlock.SectionHeader` above the start of its row of tiles. Thumbnail height follows the panel, clamped 72..180 (the cache renders 320 px wide); name below, trimmed, with tooltip. Vertical wheel scrolls horizontally. Star badge and "default (…)" captions as `DesignListItemTemplate` does today. FAB bottom right with a `MenuFlyout`: `General design`, `Song design`, `Scripture design`, `Import...`. Tile context menu: `Open in designer`, `Export`, `Duplicate`, `Remove`, `Move to`, the three `Set as default…` items. No undo/redo buttons.

- [ ] **Step 1: Write failing UI tests**
  - `Gallery_ShowsSectionsInOrder_EmptyOnesHidden`: headers `General`, `Song Themes` for those two types only; first tile's left edge within 24 px of the scroller's; tiles in one row (equal Y); screenshot `design-gallery`.
  - `Gallery_HasNoUndoButtons`.
  - `Fab_AddsAScriptureDesign_AndScrollsItIntoView` (`FindFlyoutMenuItem("Scripture design")`, `ClickInPopup`); the playlist stack can undo.
  - `Gallery_FollowsRenameAndTypeChange`.
  - `DoubleClick_OpensDesignerOnThatDesign`, and Enter on a focused tile does the same (port the window assertions of the old test: maximized, right list selection, editor visible and refits).
  - `ContextMenu_Remove_RefusesADefault`.
  - Keep `Panel_KeepsTheLogoAndCaptionsTabs`.
- [ ] **Step 2:** `tools\test.ps1 -Project UiTests -Filter DesignerPanel` → FAIL.
- [ ] **Step 3: Implement.** Subscribe to `Playlist.Designs` and each theme's changes only while attached (themes outlive the view). Open the designer as `OpenDesignerButton_OnClick` does now (`new SlideDesignerWindow`, `ShowTheme`).
- [ ] **Step 4:** Run → PASS; `-Filter ThemeDesigner` and `-Filter ThemePicker` still pass. Read the screenshot.
- [ ] **Step 5:** Commit `feat: design gallery in the main window`.

---

### Task 5: Hover preview

**Files:**
- Modify: `DesignTile.cs`
- Test: `HandsLiftedApp.UiTests/DesignTileHoverTests.cs`

**Interfaces:**
- Produces: `internal static TimeSpan DesignTile.HoverStep` (default 1.5 s, tests shorten and restore it); named children `HoverProgress` (`ProgressBar`, 0..1) and `HoverCaption`; `internal bool IsPreviewPlaying`.

- [ ] **Step 1: Write failing tests**
  - `Hover_CyclesLayouts`: song tile shows `Song title` then `Stanza` then `Song title`; scripture shows `First slide`/`Following slides`; progress visible and advancing.
  - `Hover_GeneralDoesNothing`.
  - `Leave_RestoresTheUsualPicture`: `LayoutKind == null`, bar and caption hidden, `IsPreviewPlaying` false.
  - `RemovingAHoveredDesign_StopsItsTimer`.
- [ ] **Step 2:** `tools\test.ps1 -Project UiTests -Filter DesignTileHover` → FAIL.
- [ ] **Step 3: Implement** with a `DispatcherTimer`, running only while hovered and attached; kinds from `ThemeLayoutDrafts.KindsOf`, captions `SlideThemeDesigner.TabHeader`, picture via `ThemePreviewImage.LayoutKind`. Poll with generous timeouts in tests.
- [ ] **Step 4:** Run → PASS.
- [ ] **Step 5:** Commit `feat: design hover preview`.

---

### Task 6: Dragging, and dropping on the outline

**Files:**
- Create: `HandsLiftedApp.Core/Controls/DesignDragData.cs`, `DesignDropOverlay.cs`
- Modify: `DesignTile.cs`, `Controls/Navigation/PlaylistOutlineView.axaml.cs`
- Test: `HandsLiftedApp.UiTests/DesignDropOutlineUiTests.cs` (drive events as `SlideExtractDropTests.cs` does)

**Interfaces:**
- Consumes: Tasks 1, 2, 4.
- Produces:

```csharp
public sealed record DesignDragData(Guid ThemeId)
{
    public static readonly DataFormat<DesignDragData> Format =
        DataFormat.CreateInProcessFormat<DesignDragData>("application/x-handslifted-design");
}
public static class DesignDropOverlay
{
    public static void Show(Control target, string text);   // replaces this target's overlay; not hit-testable
    public static void Clear(Control target);
    public static void ClearAll();
    internal static IReadOnlyCollection<string> Texts { get; }   // what is showing
}
```

- [ ] **Step 1: Write failing tests**
  - `DragOverSongRow_ShowsLinkText`: effects `Copy`, `Texts == ["Link \"Blue\" to song"]`, no insert indicator; screenshot.
  - `DropOnSongRow_LinksAndInsertsNothing`.
  - `DropOnGroupRow_AppliesToAllSlides`.
  - `DragOverHeadingOrBelowLastRow_IsRefused`: effects `None`, no overlay, no indicator.
  - `UnknownThemeId_IsRefused`.
  - `ClearAll_LeavesNoOverlay`.
- [ ] **Step 2:** `tools\test.ps1 -Project UiTests -Filter DesignDropOutline` → FAIL.
- [ ] **Step 3: Implement.** Tile: start `DragDrop.DoDragDropAsync(pressedArgs, data, DragDropEffects.Copy)` past a 6 px deadzone (keep the `PointerPressedEventArgs`), stop the hover preview first, call `DesignDropOverlay.ClearAll()` in `finally`. Outline: `DragOver`, `Drop`, `DragLeave` handle `DesignDragData.Format` first and return; the target is the `ListBoxItem` under the pointer; resolve the theme by id in `Playlist.Designs`. The label may extend past the narrow row.
- [ ] **Step 4:** Run → PASS; `-Filter SlideExtractDrop` still passes.
- [ ] **Step 5:** Commit `feat: drag a design onto the outline`.

---

### Task 7: Dropping on the centre slides view

**Files:**
- Modify: `HandsLiftedApp.Core/Views/ItemSlidesView.axaml(.cs)`
- Test: `HandsLiftedApp.UiTests/DesignDropSlidesUiTests.cs`

**Interfaces:**
- Consumes: Tasks 1, 2, 6; `SlideMarks.Instance.Resolve(slide, group)`.

Targets: the handlers go on the item's `Border.item-border` (with `DragDrop.AllowDrop`), subscribed once. Song/scripture: anywhere in the block, overlay on the border. Groups: the header area (name the header `Grid` `ItemHeaderArea`) → whole item, overlay on the border; a thumbnail whose DataContext is a `CustomSlide` → that slide or the marks, overlay on each target `ListBoxItem`; anywhere else → `None`.

- [ ] **Step 1: Write failing tests**
  - `SongBlock_HeaderAndSlides_BothLink` (overlay covers the block; screenshot).
  - `GroupHeader_AppliesToAll`, overlay text `Apply "Blue" to 2 slides`.
  - `GroupSlide_AppliesToThatOneOnly`, text `Apply "Blue" to slide`.
  - `MarkedSlides_AllGetIt`.
  - `GapBetweenSlides_AndMediaSlide_AreRefused`.
  - `SlideBlock_ThumbnailDrop_ChangesTheBlock`.
  - `DragLeave_RemovesOverlay`; a file drag and a slide drag still show their insert line.
- [ ] **Step 2:** `tools\test.ps1 -Project UiTests -Filter DesignDropSlides` → FAIL.
- [ ] **Step 3: Implement.** The existing `DropContainer` handlers must return at once, leaving `e` untouched, for a design drag (today they set `None` for unknown formats). Resolve the target from `e.Source`'s visual ancestors.
- [ ] **Step 4:** Run → PASS; `-Filter SlideMarks` and `-Filter SlideBlockHoverAdd` still pass.
- [ ] **Step 5:** Commit `feat: drag a design onto items and slides`.

---

### Task 8: Notes, manual checklist, full run

**Files:**
- Create: `docs/superpowers/plans/2027-01-02-design-gallery-manual-checklist.md`
- Modify: `CLAUDE.md` (short "Design gallery" section: the files above, `ExternalThemeEdit`, design drags use their own format and existing handlers must ignore them; fix the now-false "main window's Designer panel" paragraph under Theme layouts)

- [ ] **Step 1:** Write the checklist: real drag from gallery to outline row, block header, single thumbnail, marked slides; Esc mid-drag; drop while the item's editor window is open; hover while scrolling; 125%/150% scaling; live slide keeps its look until re-clicked.
- [ ] **Step 2:** `tools\test.ps1` → all pass.
- [ ] **Step 3:** Launch with `tools\devtools.ps1 start` (NDI off), open the Designer panel, take a screenshot and read it; `tools\devtools.ps1 stop`.
- [ ] **Step 4:** Commit `docs: design gallery notes and checklist`.

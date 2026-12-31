# Slide Block Library Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a hand-made media group be saved as a library file (a "slide block"), listed in a library, created there, and added to playlists by reference so an edit updates every playlist.

**Architecture:** Extract the generic core of `SongLibraryIndex` into `LibraryItemIndex<T>` (C-lite), build `SlideBlockIndex : LibraryItemIndex<SlideBlockItem>` on it, add a `SlideBlockReference` playlist item resolved by a `SlideBlockItemInstance` facade, a `SlideBlockLibrary` for listing, and a block editor window hosting the existing `MediaGroupItemEditor`.

**Tech Stack:** C# / .NET 10, Avalonia 12, ReactiveUI, XmlSerializer, MSTest (`HandsLiftedApp.Tests`, `HandsLiftedApp.UiTests`).

**Spec:** `docs/superpowers/specs/2026-12-31-slide-block-library-design.md`

## Global Constraints

- Work on `master`. The tree has unrelated uncommitted changes (`HandsLiftedApp.GoogleSlidesImporter/Main.cs`, `.vscode/`, `docs/render-pipeline-handover.md`): **stage only the files a task names**, never `git add -A`.
- `HandsLiftedApp.Data` stays Avalonia-free (`DataTypeParityTests.DataProject_HasNoAvaloniaReference`). `SlideBlockItem` / `SlideBlockReference` live in Data; everything else in Core.
- Song behaviour must not change: `SongLibraryIndex` public members keep names and signatures; existing `SongLibraryIndexTests`, `SongItemInstanceTests`, `ItemInstanceFactoryTests`, `HandsLiftedDocXmlSerializerTests` pass untouched (Task 1 gate).
- Media paths in a block file: relative to `AppPreferences.MediaLibraryPath`, absolute in memory; outside the media library stays absolute (same rule as `HandsLiftedDocXmlSerializer.ToRelativePathIfUnderMediaLibrary`); `avares://` untouched.
- A block is a playlist item only through `SlideBlockReference`; `SlideBlockItem` is never in `Playlist.Items` and is not added to `Playlist`'s `XmlInclude` list.
- Never use `find`/`grep` via shell; scope Glob/Grep to project dirs. No em dash in `Log.*` calls (use "-").
- Run tests with `tools\test.ps1` (`-Filter <TestName>`, `-NoBuild`); a plain `dotnet build` prints hundreds of warnings.
- Any UI step must be clicked through in the running app (`tools\devtools.ps1`), see CLAUDE.md flyout/popup rules.
- Commit messages end with the `Co-Authored-By` line from the session's attribution reminder.

## Review Focus

- Block file with no `<UUID>` element (hand-made/old): scan must give it a stable id and stamp it once, not a new id each launch. (Task 3)
- A block deleted or renamed on disk while a playlist references it: instance shows "(Missing slide block)", no crash, comes back if the file reappears. (Task 5)
- Editing a block (from any playlist or the library) must not mark any playlist dirty and must not push onto a playlist's undo stack. (Task 6)
- Same block referenced twice in one playlist and in two playlists: both instances update, slide objects are not shared, selecting a slide in one does not move the other. (Task 5)
- Block edited while live on the projector: selection clamps to the new slide count, hidden slides are never selected. (Task 5)
- Media path outside the media library, and a custom-slide image path: save/load round trip leaves both loadable. (Task 3)

## File Structure

| File | Responsibility |
|---|---|
| `Core/Models/Library/LibraryItemIndex.cs` (new) | Generic UUID-keyed cache, write-through saves, change/removal/save-failed streams |
| `Core/Models/Library/SongLibraryIndex.cs` (modify) | Song hooks only; public API unchanged |
| `Data/Models/Items/SlideBlockItem.cs` (new) | `SlideBlockItem : MediaGroupItem`, root `SlideBlock` |
| `Data/Models/Items/SlideBlockReference.cs` (new) | Playlist reference item |
| `Core/Models/Library/SlideBlockIndex.cs` (new) | Block index + media path hooks |
| `Core/Models/Library/SlideBlockLibrary.cs` (new) | Folder scan, listing |
| `Core/Models/RuntimeData/Items/SlideBlockItemInstance.cs` (new) | Per-playlist facade over the shared block |
| `Core/Views/Editors/SlideBlockEditorWindow.axaml(.cs)` (new) | Block editor host window |
| Modify: `Globals.cs`, `Library/Config/LibraryConfig.cs`, `LibraryViewModel.cs`, `SetupWindowViewModel.cs`, `CreateItem.cs`, `ItemInstanceFactory.cs`, `HandsLiftedDocXmlSerializer.cs`, `Data/Models/Playlist.cs`, `Undo/GroupSlideActions.cs`, library views | wiring |

Tests live in `HandsLiftedApp.Tests` (mirroring source folders) and `HandsLiftedApp.UiTests`.

---

### Task 1: Extract `LibraryItemIndex<T>` (no behaviour change)

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/LibraryItemIndex.cs`
- Modify: `HandsLiftedApp.Core/Models/Library/SongLibraryIndex.cs`
- Test: `HandsLiftedApp.Tests/Models/Library/SongLibraryIndexTests.cs` (add cases only)

**Interfaces:**
- Produces (namespace `HandsLiftedApp.Core.Models.Library`):
  ```csharp
  public abstract class LibraryItemIndex<T> where T : Item
  {
      public IObservable<Guid> Changed { get; }
      public IObservable<Guid> Removed { get; }
      public IObservable<(Guid Id, Exception Error)> SaveFailed { get; }
      public int Count { get; }
      public T? Resolve(Guid id);
      public void Register(T item, string filePath, string libraryDirectory);
      public void RegisterFromScan(T item, string filePath, string libraryDirectory);
      public void ImportAndCache(T item, string libraryDirectory);
      public bool Unregister(Guid id);          // drops entry + pending save, raises Removed
      public void NotifyChanged(Guid id);
      public void SaveNow(Guid id);
      public void FlushPendingSaves();
      protected virtual string FileExtension => ".xml";
      protected abstract void OnRegistering(T item, string libraryDirectory);
      protected abstract object? BeforeSave(T item, string libraryDirectory);
      protected abstract void AfterSave(T item, object? token);
  }
  ```
- `SongLibraryIndex : LibraryItemIndex<SongItem>` keeps `SongChanged` (forwards to `Changed`).

- [ ] **Step 1: Baseline** - run `tools\test.ps1 -Filter SongLibraryIndex`, `SongItemInstance`, `ItemInstanceFactory`, `HandsLiftedDocXmlSerializer`; record all green.
- [ ] **Step 2: Add failing tests** to `SongLibraryIndexTests`: `Unregister_RemovesEntryAndRaisesRemoved` (register, `Unregister(id)` returns true, `Resolve(id)` null, `Removed` emitted once with id) and `Unregister_UnknownId_ReturnsFalse`. Run: FAIL (member missing).
- [ ] **Step 3: Implement** `LibraryItemIndex<T>` by moving `_byId`, `_uuidByPath`, debouncers (500 ms), subjects, `Register` (existing-identity-wins; calls `OnRegistering` only for a new entry), `RegisterFromScan` + `FileLacksPersistedUuid`, `ImportAndCache` (`FilenameUtils.ReplaceInvalidChars(title or uuid) + FileExtension`), `NotifyChanged`, `SaveNow`, `FlushPendingSaves` and the save routine out of `SongLibraryIndex`. Save routine: `var token = BeforeSave(...)`, `new XmlSerializer(typeof(T))`, write, `catch` logs and raises `SaveFailed`, `finally AfterSave(item, token)`. Add `Unregister`/`Removed`.
- [ ] **Step 4: Reduce `SongLibraryIndex`** to the two song hooks: `OnRegistering` resolves `MotionBackgroundVideoPath` to absolute with `RelativeFilePathResolver.ToAbsolutePath(libraryDirectory, ...)`; `BeforeSave` rewrites it to relative when fully qualified and returns the absolute value as the token; `AfterSave` restores it. Add `public IObservable<Guid> SongChanged => Changed;`.
- [ ] **Step 5: Run** the Step 1 set plus the new tests, then the whole `tools\test.ps1`. Expected: all pass. If any song test changes, the extraction is wrong: fix it, do not edit the test.
- [ ] **Step 6: Commit** `refactor: extract LibraryItemIndex<T> from SongLibraryIndex` (stage the three files).

---

### Task 2: Data types `SlideBlockItem` and `SlideBlockReference`

**Files:**
- Create: `HandsLiftedApp.Data/Models/Items/SlideBlockItem.cs`, `HandsLiftedApp.Data/Models/Items/SlideBlockReference.cs`
- Modify: `HandsLiftedApp.Data/Models/Playlist.cs` (add `[XmlInclude(typeof(SlideBlockReference))]` only), `HandsLiftedApp.Core/CreateItem.cs:129-134` (root `"SlideBlock" => typeof(SlideBlockItem)`), `HandsLiftedApp.Core/ItemInstanceFactory.cs` (guard, see Task 5)
- Test: `HandsLiftedApp.Tests/Models/Items/SlideBlockXmlTests.cs`

**Interfaces:**
- Produces: `[XmlRoot("SlideBlock", Namespace = Constants.Namespace)] public class SlideBlockItem : MediaGroupItem { }`; `[XmlRoot("SlideBlockReference", Namespace = Constants.Namespace)] public class SlideBlockReference : Item { public Guid SlideBlockId { get; set; } }`.

- [ ] **Step 1: Write failing tests** in `SlideBlockXmlTests`: `SlideBlockItem_RoundTrips_TitleLoopTimerHiddenAndSlides` (block with `Title`, `IsLooping = true`, an auto-advance timer, one `MediaItem { IsHidden = true }` and one `SlideItem`; serialize with `new XmlSerializer(typeof(SlideBlockItem))`, assert root element local name `SlideBlock`, deserialize, assert every field and `UUID` equal); `SlideBlockReference_InPlaylist_RoundTrips_SlideBlockIdAndOwnUuid`; `SlideBlockItem_IsNotInPlaylistXmlIncludes` (reflection over `Playlist` `XmlIncludeAttribute`s contains `SlideBlockReference` and not `SlideBlockItem`). Run: FAIL (types missing).
- [ ] **Step 2: Implement** the two classes (constructor-less; follow `SongItemReference`).
- [ ] **Step 3: Add** the `XmlInclude` and the `CreateItem` root-name arm. Add test `CreateItem_GenerateItem_SlideBlockFile_ReturnsSlideBlockItem` (write a temp file, assert type).
- [ ] **Step 4: Run** `tools\test.ps1 -Filter SlideBlock` and `DataTypeParityTests`. Expected: pass.
- [ ] **Step 5: Commit** `feat: SlideBlockItem and SlideBlockReference data types`.

---

### Task 3: `SlideBlockIndex` with media-path hooks, wired into `Globals`

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/SlideBlockIndex.cs`
- Modify: `HandsLiftedApp.Core/Globals.cs` (property next to line 56, `FlushPendingSaves()` next to line 210)
- Test: `HandsLiftedApp.Tests/Models/Library/SlideBlockIndexTests.cs`

**Interfaces:**
- Consumes: `LibraryItemIndex<SlideBlockItem>` (Task 1), `SlideBlockItem` (Task 2).
- Produces: `public sealed class SlideBlockIndex : LibraryItemIndex<SlideBlockItem>` with `protected override string FileExtension => ".slideblock.xml"`; `Globals.Instance.SlideBlockIndex`.
- Path rule (both directions): applies to every `MediaItem.SourceMediaFilePath`, every `SlideItem.SlideData.SlideElements.OfType<ImageElement>().FilePath`, and `SlideData.BackgroundGraphicFilePath`. `OnRegistering` makes relative paths absolute against `MediaLibraryPath` via `RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath, null, path)`. `BeforeSave` relativises paths that are under the media library (reuse the rule in `HandsLiftedDocXmlSerializer.ToRelativePathIfUnderMediaLibrary`: make it `internal` and call it, do not copy it) and returns the original absolute values as the token; `AfterSave` restores them.

- [ ] **Step 1: Failing tests** (use a temp dir as `MediaLibraryPath` via `Globals.Instance.AppPreferences`; restore after): `Save_WritesMediaPathsRelativeToMediaLibrary_AndKeepsAbsoluteInMemory` (assert file text contains the relative path and not the absolute; in-memory item still absolute after `SaveNow`); `Save_ImageElementAndBackgroundPaths_AreRelativisedToo`; `Save_PathOutsideMediaLibrary_StaysAbsolute`; `Register_RelativePathsOnDisk_BecomeAbsoluteInMemory` (load via `CreateItem.GenerateItem` then `Register`); `NotifyChanged_DebouncesWrite_AndRaisesChanged`; `RegisterFromScan_FileWithoutUuid_KeepsSameIdAcrossTwoScans_AndStampsFileOnce`; `Unregister_RaisesRemoved`; `SaveFailure_RaisesSaveFailed` (read-only target). Run: FAIL.
- [ ] **Step 2: Implement** `SlideBlockIndex` hooks as above; add `SlideBlockIndex` to `Globals` and flush it on shutdown beside the song index.
- [ ] **Step 3: Run** `tools\test.ps1 -Filter SlideBlockIndex`. Expected: pass.
- [ ] **Step 4: Commit** `feat: SlideBlockIndex with media path hooks`.

---

### Task 4: `LibraryType.SlideBlock` and `SlideBlockLibrary`

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/SlideBlockLibrary.cs`
- Modify: `Library/Config/LibraryConfig.cs:7` (append `SlideBlock` at the end of the enum, never reorder), `ViewModels/LibraryViewModel.cs:157-163` (`LibraryType.SlideBlock => new SlideBlockLibrary(libDef)`), `ViewModels/SetupWindowViewModel.cs` (rows and table for SlideBlock like `SongLibraryRows`, lines ~32-58) and the Setup window view that lists the song table (find with Grep `SongLibraryRows` in `HandsLiftedApp.Core/Views`), `ViewModels/LibraryQueryViewModel.cs` (`ActiveSlideBlockLibrary`, mirror `ActiveSongLibrary`).
- Test: `HandsLiftedApp.Tests/Models/Library/SlideBlockLibraryTests.cs`

**Interfaces:**
- Produces: `public class SlideBlockLibrary : Library` with `public SlideBlockItem? Resolve(LibraryItem item)`, `public string CreateFile(SlideBlockItem block)` (writes via `SlideBlockIndex.ImportAndCache` into `Config.Directory`, then `TriggerRefresh()`, returns the path).
- Scan is **synchronous** in the constructor (files are small; `BuildLibraryOrNull` already runs before playlist load, so no wait step is needed, unlike songs): for each `*.slideblock.xml` it `CreateItem.GenerateItem(path)` as `SlideBlockItem` and calls `Globals.Instance.SlideBlockIndex.RegisterFromScan(...)`; `Items` lists them (`FullFilePath`, title from the block). A file that fails to parse is logged (Warning) and skipped. `Search` filters by title like the base `Library`.

- [ ] **Step 1: Failing tests:** `Scan_ListsSlideBlockFilesOnly` (a `.slideblock.xml`, a song `.xml`, a `.png`: only the first listed), `Scan_RegistersBlocksInIndex`, `Scan_CorruptFile_IsSkippedWithoutThrowing`, `CreateFile_WritesFile_RegistersAndAppearsInItems`, `BuildLibraryOrNull_SlideBlockType_ReturnsSlideBlockLibrary`, `OldConfigWithoutSlideBlock_StillLoads` (config yaml with only Song/Media). Run: FAIL.
- [ ] **Step 2: Implement** and wire the config/Setup rows (label default `"Slide Blocks"`).
- [ ] **Step 3: Run** `tools\test.ps1 -Filter SlideBlockLibrary`, `LibraryViewModel`. Expected: pass.
- [ ] **Step 4: Commit** `feat: SlideBlock library type and library`.

---

### Task 5: `SlideBlockItemInstance`, factory and serializer

**Files:**
- Create: `HandsLiftedApp.Core/Models/RuntimeData/Items/SlideBlockItemInstance.cs`
- Modify: `ItemInstanceFactory.cs`, `HandsLiftedDocXmlSerializer.cs` (`SerializeItem`), `Undo/GroupSlideActions.cs:25` (`PlaylistOf`), `Models/RuntimeData/Items/MediaGroupItemInstance.cs` (one protected seam, below)
- Test: `HandsLiftedApp.Tests/Models/RuntimeData/Items/SlideBlockItemInstanceTests.cs`, extend `ItemInstanceFactoryTests`, `HandsLiftedDocXmlSerializerTests`

**Interfaces:**
- Consumes: `Globals.Instance.SlideBlockIndex` (Task 3), `SlideBlockReference` (Task 2).
- Produces: `public sealed class SlideBlockItemInstance : MediaGroupItemInstance` with `public Guid SlideBlockId { get; init; }`, `public SlideBlockItem? ResolvedBlock`, `public bool IsMissing`, `public SlideBlockItemInstance(PlaylistInstance? playlist)`, `Dispose()`.
- Behaviour: `Title`, `IsLooping`, `AutoAdvanceTimer`, `Items` mirror the resolved block (`Items = block.Items`, the same collection object) and the instance builds its **own** slides with `GenerateSlides()`; slide objects are never shared between instances. It subscribes to `SlideBlockIndex.Changed` (filtered to its id, on the UI thread) and `Removed`; on change: `GenerateSlides()`, reset `Cached = null` on every slide (CLAUDE.md "reactive runtime slide instances"), clamp `SelectedSlideIndex` into `[-1, Slides.Count-1]` and call `SlideVisibility.MoveSelectionOffHiddenSlide(this)`; on `Removed` or unresolved id: `IsMissing = true`, `Title = "(Missing slide block)"`, no slides.
- Seam in `MediaGroupItemInstance`: its constructor forwards `ContentChanged` to `ItemDataModified`. Make that forwarding skippable for the block instance (for example a `protected virtual bool ContentChangesMarkItemModified => true;` read at event time, overridden to `false`), so a block edit does not dirty the playlist.
- `GroupSlideEdits.PlaylistOf` returns null for a `SlideBlockItemInstance` (no positional undo steps against shared data).
- Factory arms, placed **before** the `MediaGroupItem` arm: `SlideBlockReference` -> instance (`UUID = reference.UUID`, `SlideBlockId`, `SlideTransitionDurationMs`); `SlideBlockItem` (add-from-library) -> if `SlideBlockIndex.Resolve(item.UUID) == null` call `ImportAndCache(item, playlistDirectoryPath ?? Path.GetTempPath())`, then a fresh instance with `SlideBlockId = item.UUID` and a new playlist-item `UUID` (same reasoning as the `SongItem` arm). `SerializeItem` writes `new SlideBlockReference { UUID, SlideBlockId, SlideTransitionDurationMs }` for a `SlideBlockItemInstance` (check this arm precedes any `MediaGroupItemInstance` arm there).

- [ ] **Step 1: Failing tests:** `Resolves_Title_Slides_AndHiddenFlags_FromBlock`; `TwoInstances_SameBlock_HaveDistinctSlideObjects_AndBothUpdateOnChange` (add a slide to the block, `NotifyChanged`, both `Slides.Count` grow; `ReferenceEquals` of their first slides is false for media slides); `SelectionInOneInstance_DoesNotMoveTheOther`; `ChangeWhileLive_ClampsSelection_AndSkipsHiddenSlide` (select last, remove last item, assert clamped; hide the clamped slide, assert moved off it); `Removed_SwitchesToMissingPlaceholder_AndBackOnReRegister`; `UnresolvedId_IsMissing_NoThrow`; `BlockEdit_DoesNotRaiseItemDataModified`; `BlockEdit_DoesNotPushPlaylistUndoStep` (playlist `UndoStack` count unchanged after `GroupSlideEdits.Insert` on the instance); `SerializeItem_WritesReference_AndLoadRoundTrips_ToInstanceWithSameBlockId`; `Factory_SlideBlockItem_ImportsWhenUnknown_AndCreatesFreshItemUuid`; `Factory_BareSlideBlockItem_IsNeverBuiltAsPlainMediaGroup`. Tests touching reactive pipelines run inside `DispatcherTestThread.Run(...)`; `UndoStack.Clear()` after setup. Run: FAIL.
- [ ] **Step 2: Implement** the instance, seam, `PlaylistOf` guard, factory arms and serializer arm. Reuse `MediaGroupItemInstance.GenerateSlides`; do not copy it.
- [ ] **Step 3: Run** `tools\test.ps1 -Filter SlideBlock`, then `MediaGroupItemInstance`, `GroupSlide`, `ItemInstanceFactory`, `HandsLiftedDocXmlSerializer`, `PlaylistDirty`. Expected: pass, no regressions.
- [ ] **Step 4: Commit** `feat: SlideBlockItemInstance, reference serialisation and factory`.

---

### Task 6: Block editor window and block-scoped undo

**Files:**
- Create: `HandsLiftedApp.Core/Views/Editors/SlideBlockEditorWindow.axaml` + `.cs`, `HandsLiftedApp.Core/ViewModels/Editor/SlideBlockEditorViewModel.cs`
- Modify: `Undo/GroupSlideActions.cs` (`PlaylistOf` / `Run` / `BeginTransaction`: add `UndoStackOf`, below)
- Test: `HandsLiftedApp.Tests/Undo/SlideBlockEditTests.cs`, `HandsLiftedApp.UiTests/SlideBlockEditorUiTests.cs`

**Interfaces:**
- Produces: `public sealed class SlideBlockEditorViewModel : ReactiveObject` with `SlideBlockItem Block`, `MediaGroupItemInstance Editing` (a `MediaGroupItemInstance(null)` whose `Items` is `Block.Items` and whose `Title` mirrors `Block.Title`), `UndoStack UndoStack`. `Editing` is what `MediaGroupItemEditor` binds to (the editor casts its DataContext to `MediaGroupItemInstance`).
- `GroupSlideEdits`: introduce `internal interface IUndoScope { UndoStack UndoStack { get; } }` implemented by a small `SlideBlockEditingInstance : MediaGroupItemInstance, IUndoScope`; `Run`, `BeginTransaction` and `GroupSlideAction` use `UndoStackOf(group)` = the `IUndoScope` stack if present, else the playlist's as today. `GroupSlideAction.Resolve` already returns the original group when there is no playlist: keep that.
- `NotifyChanged` trigger: the view model subscribes `Block.ContentChanged` -> `Globals.Instance.SlideBlockIndex.NotifyChanged(Block.UUID)`, and also a custom slide's own element edits. **Verify first** (test below) whether editing a text element on a `SlideItem.SlideData` raises `Block.ContentChanged`; if not, subscribe to the element collections' and elements' `Changed` streams per `SlideItem` and re-raise via `NotifyChanged`. Do not write per keystroke into the undo stack (CLAUDE.md inline-edit rule; `CustomSlideEditHistories` already owns custom slide edit history per window).
- Window: closes by `SaveNow` + dispose of subscriptions; opens via `SlideBlockEditorWindow.Open(SlideBlockItem block)` (one window per block id: focus the existing one). Ctrl+Z / Ctrl+Y call the window's `UndoStack` (mirror how `SongEditorWindow` wires its stack). Shows a one-line banner "Changes here update every playlist using this slide block."

- [ ] **Step 1: Failing tests:** `Insert_OnEditingInstance_UsesWindowStack_NotPlaylist`; `UndoInsert_RestoresBlockItems_AndTriggersWriteThrough`; `EditingCustomSlideText_RaisesNotifyChanged` (decides the subscription above); `EditingBlock_DoesNotDirtyPlaylist_WhenReferencedByOne` (end-to-end with a `SlideBlockItemInstance` in a playlist); `UndoStackOf_PlaylistGroup_StillUsesPlaylistStack` (regression). Run: FAIL.
- [ ] **Step 2: Implement** the scope, view model and window. Reuse `GenericContentEditorView`'s `MediaGroupItemEditor` template; do not fork the editor.
- [ ] **Step 3: UiTest** (`HeadlessSession.Run`): open the window for a block with two slides, `Click` "Add Custom Slide" through the editor, assert `Block.Items.Count == 3` and (poll, bounded) the file on disk contains three items; screenshot, read it.
- [ ] **Step 4: Run** `tools\test.ps1 -Filter SlideBlock`, `GroupSlide`, `Undo`. Expected: pass.
- [ ] **Step 5: Commit** `feat: slide block editor window with block-scoped undo`.

---

### Task 7: Library UI: list, create, preview, add to playlist, edit from playlist

**Files:**
- Modify: `Views/LibraryView/LibraryQueryView.axaml(.cs)` (new-item button `AddItem_OnClick` at `.cs:92` branches on library type), `Views/LibraryView/LibraryPaneView.axaml.cs` / `ViewModels/LibraryQueryViewModel.cs` (list SlideBlock libraries), `ViewModels/LibraryItemPreviewViewModel.cs` + a `SlideBlockPreview` view beside `Views/LibraryView/SongPreview.axaml` (thumbnail strip + "Add to playlist" button sending `new AddItemByFilePathMessage(new List<string>{ path })`, like `SongPreview`), the playlist item context menu (find via Grep `Edit` menu items for songs/groups in `Views`) for an "Edit slide block" entry on `SlideBlockItemInstance`, and the slide menu in `ListBoxItem.axaml` (hide destructive slide edits for `SlideBlockItemInstance`, keep navigation).
- Test: `HandsLiftedApp.UiTests/SlideBlockLibraryUiTests.cs`; manual checklist `docs/superpowers/plans/2026-12-31-slide-block-manual-checklist.md`

**Interfaces:**
- Consumes: `SlideBlockLibrary.CreateFile`, `SlideBlockEditorWindow.Open`, `LibraryQueryViewModel.ActiveSlideBlockLibrary`.
- "New slide block": prompts for a title (reuse an existing small title-prompt dialog if one exists, else a one-textbox window), creates `new SlideBlockItem { Title = title }`, `CreateFile`, then `SlideBlockEditorWindow.Open`. Double-click a library row opens the editor. Add-to-playlist goes through the existing `AddItemByFilePathMessage` path: confirm `PortableAssetCopier.ImportIntoMediaLibrary` leaves a `.slideblock.xml` path unchanged (non-media file, see its summary) with a test.
- Preview thumbnails: slides of the resolved block via the same slide thumbnail rendering the slide list uses (media entries show their media thumbnail), not `CustomSlideThumbnail` alone.

- [ ] **Step 1: Failing tests:** `AddToPlaylistMessage_ForBlockFile_InsertsSlideBlockItemInstance_WithoutCopyingFile`; `LibraryList_ShowsBlockTitleAndIcon`; UiTest `NewSlideBlock_CreatesFile_ListsIt_AndOpensEditor`; UiTest `AddedBlock_EditedInEditor_UpdatesBothPlaylistsInstances` (two `PlaylistInstance`s). Use `button.FindFlyoutMenuItem` + `ClickInPopup` for any menu step. Run: FAIL.
- [ ] **Step 2: Implement** the UI pieces above.
- [ ] **Step 3: Live click-through** with `tools\devtools.ps1 start`: configure a SlideBlock library in Setup, create a block with a custom slide and an image, add it to a playlist, edit it from the playlist item menu, confirm the slide list updates and the file on disk changed, delete the file and confirm "(Missing slide block)", then `stop`. Read each `shot` image. Write the checklist file with these steps.
- [ ] **Step 4: Run** the full `tools\test.ps1`. Expected: all pass (`-NoBuild -Repeat 10` for the new UiTests to hunt flakes).
- [ ] **Step 5: Commit** `feat: slide block library UI`.

---

### Task 8: Documentation

**Files:** Modify `CLAUDE.md` (new "Slide blocks" section: the index hooks, reference/instance split, block editor and undo scope, media path rule, "block is only a playlist item through a reference"), Modify the spec status line to "Implemented".

- [ ] **Step 1:** Write the section (about 20 lines, same style as the Undo/Custom slide editor sections); note the existing manual Save/Load buttons in `MediaGroupItemEditor` (root `MediaGroupItem`, not `SlideBlock`) are unchanged.
- [ ] **Step 2: Commit** `docs: describe slide blocks in CLAUDE.md`.

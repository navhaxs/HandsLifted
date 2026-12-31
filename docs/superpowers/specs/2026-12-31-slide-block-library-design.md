# Slide blocks: reusable media groups in the library

Date: 2026-12-31. Status: implemented.

## Intent and why

Custom slides (CustomSlideDesigner) can only be made inside a playlist media group. Churches repeat the same slide sets every week (e.g. confession slides). Today each playlist holds its own copy, so a wording fix means editing every playlist.

A **slide block** is a media group saved as a library file. Playlists reference it by id, so edit once and every playlist shows the change, as songs already do.

## Goals

- Save a media group to disk as an XML file (a "slide block").
- List slide blocks in the library as a recognised type (`LibraryType.SlideBlock`).
- Create a new slide block from inside a library.
- Add a block to a playlist by reference (`SlideBlockReference` holds a `SlideBlockId`). Edits write through to the file and are live in every open playlist.
- Loop, auto-advance timer, per-slide hidden flag and slide transition duration live in the block file (all already persisted on `MediaGroupItem` / `GroupItem` / `Item`).
- Extract the generic core of `SongLibraryIndex` into `LibraryItemIndex<T>` so songs and blocks share it.

## Non-goals

- Blocks for PDF, PowerPoint, Google Slides or online-video groups (they rebuild slides on Sync; `HiddenSlideKeys` is irrelevant). Library blocks hold hand-made groups only (`MediaItem` and `SlideItem` entries).
- "Detach to local copy" and "save existing playlist group as block". Nice follow-ups; not in this work. (The doc keeps the door open: a group's `Items` serialize the same either way.)
- Generalising `SongLibrary`, `SongItemInstance`, `SongItemReference` or the library UI. They stay song-only; blocks get parallel classes.
- Per-playlist overrides of loop, timer or hidden slides.

## Anti-goals

- Song behaviour must not change. `SongLibraryIndex`'s public API stays as is; the existing `SongLibraryIndexTests` and song instance tests pass untouched.
- A block edit must never silently fork into a per-playlist copy.

## Constraints

- `HandsLiftedApp.Data` stays Avalonia-free (see CLAUDE.md). `SlideBlockReference` and any block XML root live in Data; the index, library, instance and UI live in Core.
- Namespace does not tell the project. Check the `.csproj` a file is compiled into.
- Undo/redo: items are found again by UUID. A reference item's own undo (delete, move) works like a song reference. Edits to the block's contents go through the block's own editor, not the playlist undo stack (same rule as song contents). Confirm in the plan.
- No `find`/`grep` shellouts; scope searches to project dirs.
- UI changes need a click-through in the running app (flyout and dialog rules in CLAUDE.md).

## Approaches considered

- **A. Copy the song design**: parallel index, reference, library, instance. Simple, but duplicates debounce/flush/changed logic.
- **B. Reference by file path, no shared cache**: little code, but open playlists diverge, renames break references, no live edit-once. Rejected: fails the goal.
- **C. Generalise first**: shared index. Chosen, scoped as **C-lite**: extract only the index core; leave library, instance and reference classes song-only.

Decision (user): C-lite. Extraction is step 1 and must be green on its own before any block code.

## Design

### 1. `LibraryItemIndex<T>` (Core, `Models/Library/`)

Holds what is generic today in `SongLibraryIndex`: `_byId`, `_uuidByPath`, per-id save debouncers (500 ms), `Changed` subject, `SaveFailed` subject, `Count`, `Resolve`, `Register` (existing object identity wins), `NotifyChanged`, `SaveNow`, `FlushPendingSaves`, and the serialise-to-file with try/catch/finally.

`T : Item` (needs `UUID`, `Title`). Virtual hooks:

- `OnRegistering(T item, string libraryDirectory)`: songs resolve `MotionBackgroundVideoPath` to absolute; blocks resolve media paths to absolute.
- `BeforeSave(T item, string libraryDirectory)` returns an undo token / `AfterSave(item, token)`: songs rewrite motion path to relative and restore it in `finally`; blocks do the same for media and custom-slide image paths.
- `XmlSerializer` created for `typeof(T)`.
- File naming in `ImportAndCache` (title + `.xml`; a block uses a distinct extension or root element, see open items).

`SongLibraryIndex : LibraryItemIndex<SongItem>` keeps `RegisterFromScan`, `FileLacksPersistedUuid` (legacy UUID stamping) and the motion-background hooks. Public members keep their names and signatures. `Globals.Instance.SongLibraryIndex` unchanged.

### 2. Slide block file and index

- Root element `SlideBlock` (new `[XmlRoot]`) holding the same content as `MediaGroupItem` (Title, UUID, IsLooping, AutoAdvanceTimer, Items incl. `IsHidden`, `SlideTransitionDurationMs`). Simplest: a small `SlideBlockItem : MediaGroupItem` in Data with its own XmlRoot, so the file and the shared in-memory object are one type. Builder decides if subclassing fits `XmlInclude` rules, otherwise wrap.
- `SlideBlockIndex : LibraryItemIndex<SlideBlockItem>` in `Globals`, flushed on shutdown next to the song index.
- Media paths inside: stored relative to the **media library** (`AppPreferences.MediaLibraryPath`), absolute in memory, exactly like playlists (`ToRelativePathIfUnderMediaLibrary`), not relative to the block's own library folder (that folder can live anywhere). A path outside the media library stays absolute with the existing "not portable" warning; blocks do not copy it in. Custom-slide images go through `PortableAssetCopier` (`Media/Images`, `Media/Pasted`), so they are in the media library already. `avares://` URIs are left alone (existing guard).
- Custom-slide element image paths are not relativised anywhere today (`SerializeGroupItems` only touches `MediaItem`). The block hooks walk the `SlideItem` element tree and apply the same rule to image elements. This is new code, with a round-trip test.
- Missing referenced media: render as the existing missing-media behaviour; do not drop the block.

### 3. Library type and listing

- `LibraryType.SlideBlock` added. Setup window gets a "Slide block libraries" table like the song one (`SetupWindowViewModel`, `LibraryViewModel.CreateLibrary` switch). Existing stored configs without the type keep working (enum append only, do not renumber).
- `SlideBlockLibrary : Library` scans its folder for block files, registers each into `SlideBlockIndex` (UUID stabilisation for a file with no `<UUID>`, same idea as songs), lists by title.
- Library views and the add-item browser show blocks with a block icon and title; preview shows the slide thumbnails (reuse `CustomSlideThumbnail`).

### 4. Create and edit inside a library

- "New slide block" in the library pane: creates an empty block file (title prompt), registers it, opens the existing media-group / custom-slide editor on the shared object. Edits call `NotifyChanged`, which debounces the write-through save and notifies instances.
- Editing a block from a playlist opens the same editor on the same shared object. The editor must warn that it changes the block everywhere (one line, builder chooses placement).

### 5. By-reference playlist item

- `SlideBlockReference : Item` in Data (`SlideBlockId : Guid`; own `UUID` for playlist identity, as `SongItemReference`). XML root `SlideBlockReference`.
- `HandsLiftedDocXmlSerializer` and `ItemInstanceFactory` learn the new type. If the id is unresolved at load, show a "(Missing slide block)" placeholder item (no crash; mind the constructor/debounce race documented in the song-missing memory: set the id before anything subscribes).
- `SlideBlockItemInstance` is a facade over the resolved block, built on the same shared `Items`. It re-raises and re-renders on `SlideBlockIndex.Changed` for its id. It reuses `MediaGroupItemInstance` slide generation where possible rather than copying it. Builder decides whether it derives from or wraps `MediaGroupItemInstance`.
- Items and slide objects are reused across regenerate passes: reset `Cached = null` on reused slides when content changes (CLAUDE.md "reactive runtime slide instances").
- Adding from the library inserts a `SlideBlockReference`. Marks, multi-select, drag reorder and delete work on the reference like any item.

## Decisions made after the builder review (author's calls, open to correction)

1. **Block editing = a block editor window, like the song editor.** It hosts the existing media-group / custom-slide editing UI on the shared `SlideBlockItem`, with its own `UndoStack` and a snapshot recorder (pattern: `SongEditRecorder`). Library "New" and "Edit" from a playlist both open it. The playlist's undo stack and dirty tracking never see block edits (a reference serialises to its id only, so the playlist is correctly not dirtied). If the existing editors only accept `MediaGroupItemInstance`, the plan adds the thin host needed; this is the largest piece of the work.
2. `NotifyChanged` is triggered by the editor window subscribing to `MediaGroupItem.ContentChanged` (covers in-place edits), debounced by the index.
3. **Each `SlideBlockItemInstance` builds its own slide objects** over the shared `Items` data (own `Cached`, own marks, own selection). Only the data is shared. On a block change every instance regenerates its slides.
4. **Block live on the projector while edited elsewhere:** the instance regenerates and clamps `SelectedSlideIndex` to the new range. Editing is not blocked. The live slide re-renders in place when it still exists.
5. **A block is only ever a playlist item through `SlideBlockReference`.** `SlideBlockItem` is never added to `Playlist.Items`. `ItemInstanceFactory` and the serializer must not treat a bare `SlideBlockItem` as a media group (check the order of `is MediaGroupItem` arms).
6. **Library UI is minimal, built on song/media pieces:** a library entry per block (title + block icon), a "New slide block" button, double-click to edit, add-to-playlist through the existing library add flow. Preview shows the block's slides as a thumbnail strip using the same slide thumbnail rendering the slide list uses (media entries use their media thumbnail), not `CustomSlideThumbnail` alone. No new add-item tab beyond what the library add flow already offers.
7. `SongLibraryIndex.SongChanged` stays as a forwarding property to the generic `Changed`.
8. **Block deleted or renamed while referenced:** `SlideBlockIndex` raises a removal signal; live instances switch to the "(Missing slide block)" placeholder. A rename keeps the id (UUID is in the file), so references survive; moving a file within the library folder is picked up on next scan.

## Left to the builder

- File extension vs root-element detection for block files (a distinct extension such as `.slideblock.xml` is preferred so a library scan cannot mistake it for a song).
- Subclass vs wrap for `SlideBlockItem`.
- Exact hook shapes on `LibraryItemIndex<T>`.
- Editor warning placement and icon.
- Whether `SlideBlockItemInstance` derives from `MediaGroupItemInstance`.

## Testing

- Step 1 (extraction): existing `SongLibraryIndexTests`, `SongItemInstanceTests`, `ItemInstanceFactoryTests`, `HandsLiftedDocXmlSerializerTests` green before any block code. Run `tools\test.ps1`.
- New `SlideBlockIndexTests` mirroring the song ones: register, write-through debounce, flush, relative/absolute round trip, UUID stamping, save-failure signal.
- Serializer round trip for `SlideBlockReference`; unresolved-id placeholder.
- Instance test: edit in block updates two playlist instances.
- UiTests: create block in library, add to playlist, edit and see the second playlist change; screenshot and read it.
- Manual checklist for flyout and dialog flows in the real app.

## Risks

- Touching the song save path once. Mitigation: extraction first, existing tests as the net, no behaviour change.
- Shared mutable block object edited while shown live. Same exposure as songs today.
- Media paths for blocks used from several playlists: all resolved against the block's library directory, never the playlist's.

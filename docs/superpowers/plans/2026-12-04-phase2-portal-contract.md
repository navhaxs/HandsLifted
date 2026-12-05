# Phase 2 plan: portal contract, mappers, media store, font provider

Date: 2026-12-04. Design: `docs/superpowers/specs/2026-12-04-web-portal-b2-design.md` (sections 5, 6, 7, 8). Status: **draft, not started**.
Goal of phase 2: everything the web core and the sync client need, with **no user-visible change** to the desktop app.

## Decision: `HandsLiftedApp.Data` becomes truly Avalonia-free (2026-12-05)

I first proposed leaving `Data` alone and adding parallel record types plus mappers (cheaper). The decision is the opposite: decouple `Data`, so the web core and the desktop share one set of song/theme/item models and there is no second copy to keep in sync.

Survey of `HandsLiftedApp.Data` (33 files use Avalonia/ReactiveUI; csproj references `Avalonia`, `ReactiveUI.Avalonia`, `AvaloniaUI.DiagnosticsSupport` (Debug) and `XTransitioningContentControl`). The coupling is of three kinds:

| Kind | Where | Fix |
|---|---|---|
| **Avalonia value types** | `XmlColor`, `XmlFontFamily`, `XmlFontWeight`, `ColorExtensions`, `ColorHelper`, the two font JSON converters; `BaseSlideTheme` (20 hits), `SlideElement` (11), `SongItem`, `CommentItem`, `SectionHeadingItem`, `CustomSlide` use `Color`/`FontFamily`/`FontWeight`/`FontStyle`/`HorizontalAlignment`... | `Data`-owned types (`ArgbColor`, `FontWeightValue`, own alignment enums, family as string). Core gets conversions to Avalonia types and `Rendering` snapshots. Biggest piece: it fans out to every Core call site, found by compile errors. |
| **Avalonia-only members** | `ImageSlide`/`SongTitleSlide` (`Bitmap`), `Slide` (`Avalonia.Animation`), `LogoSlide` (`XTransitioningContentControl`), `Playlist` (`Avalonia.Controls`, probably design-mode), `XmlSerialization` (`Avalonia.Logging`) | Move the member to Core (partial/derived class or an extension) or replace with a plain abstraction (`ILogSink`, own `SlideTransition` enum). |
| **ReactiveUI base class** | ~25 files: `ReactiveObject`, `RaiseAndSetIfChanged`, `WhenAnyValue` | **Not Avalonia.** Plain `ReactiveUI` (the base package, no UI framework) does not need Avalonia. **Decided 2026-12-05:** swap `ReactiveUI.Avalonia` for plain `ReactiveUI` in `Data` and keep the models reactive. Dropping ReactiveUI from `Data` entirely would touch undo and every view model: a separate decision, only if WASM proves it cannot carry `ReactiveUI`/`System.Reactive` (to be measured in task 0e). |

The XML/playlist file format must not change: `XmlColor` & co. serialise to the same strings, pinned by round-trip tests before the work starts.

Also true: the desktop already has the "shared song" behaviour decided in section 6 (`SongLibraryIndex` = UUID-keyed cache, write-through edits; songs have stable UUIDs; `SongItem.Design` is a theme `Guid`).

Consequence for the rest of the plan: the web core and desktop share the `Data` models (`SongItem`, `BaseSlideTheme`, ...), so there is one model, not two.

## Decision: wire format is JSON through small DTOs (2026-12-05)

The WASM probe (task 0e) showed `XmlSerializer` and Newtonsoft *can* run in the browser (needs `WasmStripILAfterAOT=false` and a trimmer root for Data), so they are not ruled out. Alternatives considered (MessagePack, Protobuf, CBOR/BSON, FlatBuffers/MemoryPack, a SQLite file, YAML) were rejected: PocketBase speaks JSON and cannot query inside binary blobs, payloads are small text (media goes via Drive), and binary adds nothing here.

**Decided:** the portal contract is a set of small plain DTOs (`SongDto`, `ThemeDto`, `PlanDto`, ...) serialised with a **source-generated `System.Text.Json` context** (trim-safe, no reflection roots, inspectable in PocketBase). XML stays the **desktop file format** (existing playlists and songs). Desktop and WASM core map between the DTOs and the `Data` models in one shared place. This brings back a thin mapper layer: the DTO is the stable, versioned contract, so internal model changes and XML quirks do not leak onto the wire. MessagePack-CSharp could replace the JSON serialiser later without changing the DTOs.

## Rules for every task

- TDD where there is logic; run `tools\test.ps1` (both test projects) and the Rendering golden tests before and after. Never run `find`/`grep` shell commands (CLAUDE.md); scope Glob/Grep to a project folder.
- New contract and its tests must stay UI-free: `dotnet list <project> package --include-transitive` shows no Avalonia/ReactiveUI.
- Tests that touch live themes need `Dispatcher.UIThread.RunJobs()` first and, for `ReactiveObject` pipelines, `DispatcherTestThread.Run(...)` (CLAUDE.md).
- Commit per task. Nothing here is pushed; nothing changes the playlist XML format.

## Tasks

### 0. Decouple `HandsLiftedApp.Data` from Avalonia

The largest task of the phase; done in small, individually green steps on the branch (a full non-incremental build after each: errors surface in waves, CLAUDE.md).

- **0a. Safety net first.** Pin current behaviour: playlist XML round-trip tests for colour/font family/font weight/theme/song items (golden XML strings), `ThemeSnapshotTests`, the Rendering goldens, `tools\test.ps1` baseline. No code change.
- **0b. Value types.** Introduce `Data`-owned `ArgbColor`, `FontWeightValue` (+ family as a string, style/alignment enums) and make `XmlColor`/`XmlFontFamily`/`XmlFontWeight`, `ColorHelper`, `ColorExtensions` and the two JSON converters use them, serialising to exactly the same strings. Add Core conversions (`ToAvalonia()`/`ToData()`) and fix call sites, project by project (`Core`, `Controls`, `Desktop`, tests). Keep `BaseSlideTheme.ToSnapshot()` output identical.
- **0c. Avalonia-only members.** Move `ImageSlide`/`SongTitleSlide` bitmaps, `Slide` animation types, `LogoSlide`, `Playlist`'s `Avalonia.Controls` use and `XmlSerialization`'s `Avalonia.Logging` into Core (derived/partial classes, extensions) or replace with an own enum/`ILogSink`.
- **0d. Drop the references.** Remove `Avalonia`, `AvaloniaUI.DiagnosticsSupport`, `XTransitioningContentControl` from `HandsLiftedApp.Data.csproj`; swap `ReactiveUI.Avalonia` for `ReactiveUI`. Guard: `dotnet list HandsLiftedApp.Data package --include-transitive` shows no `Avalonia*` (a test or `tools` check, like the Rendering one).
- **0e. WASM check (timeboxed).** Add `Data` to the spike host and render a theme/song loaded through the real model classes; measure size and confirm `ReactiveUI`/`System.Reactive` work under trimming and no threads. If they do not, record it and open the "drop ReactiveUI" decision.

**Status (2026-12-05): task 0 DONE** (0a-0e), all three test projects green (59 / 1243 / 73). Notes:
- Property names became `TextArgb`/`BackgroundArgb`/`DropShadowArgb`/`ForegroundArgb`/`ItemGroupArgb`; `FontFamilyAsAvalonia` removed (`FontFamilyAsText` + `FontFamilyTextConverter`). Saved XML/JSON text is unchanged (pinned by `DataTypePinningTests`, `DataTypeParityTests`).
- One intended behaviour change: a composite font family (`compositefont:A, B#A, B`) is no longer re-wrapped on every load.
- Live click-through covered the theme designer only; custom slide editor and song editor were covered by headless tests, not clicked through live.
- **0e result (see `spikes/RealRendererWasm/RESULTS.md`): all probe steps pass in the browser: plain ReactiveUI (explicit init + Immediate schedulers), `XmlSerializer`, Newtonsoft, and rendering a slide from a model-built theme. The earlier failures were `WasmStripILAfterAOT` stripping IL (needs `false`) plus Data needing a trimmer root. "Drop ReactiveUI" is not forced and XML/Newtonsoft are not ruled out; `System.Text.Json` for the contract remains an optional design choice.**

Done when: `Data` builds with no Avalonia package, all existing tests plus the pinned XML round trips pass, the desktop looks and behaves the same (headless UI tests + a devtools click-through of theme designer, song editor, slide editor), and the WASM check is reported in `spikes/RealRendererWasm/RESULTS.md`.

Risks: (1) fan-out into Core/Controls/Desktop is large but mechanical; (2) font weight/colour parsing has quirks that the pinned tests must capture first; (3) `Calculated*` async properties on `BaseSlideTheme` must keep their ordering semantics; (4) undo snapshots compare XML, so any serialisation drift shows up there.

### 1. `HandsLiftedApp.Portal` contract project (UI-free, shrunk)

New project, `net10.0`, references `HandsLiftedApp.Data` (now UI-free) and nothing else; added to the solution. Only the new things, as `sealed record`s with a **source-generated `System.Text.Json` context** (reflection serialisation is disabled by trimming in WASM, found in the spike):

- Common: `RecordMeta` (`Id` UUID, `Version` int, `UpdatedAt` UTC, `Deleted` bool). Client-generated UUIDs so the desktop can create records offline.
- `MediaRef`: `Kind` (`Drive`, `Server`, `Local`), `Name`, `Md5`, `DriveFileId?`, `DriveRelativePath?` (path under the Drive mount root, because the desktop keeps using the mount), `ServerFileId?`.
- Songs and themes: `SongRecord` / `ThemeRecord` DTOs (`RecordMeta` + the persisted content as plain fields, stable names, no `Calculated*` values), mapped to and from `SongItem` / `BaseSlideTheme` in task 3. `MotionBackgroundVideoPath` / background paths become `MediaRef` in one place (the media store, task 5).
- `FontRecord`: family, weight, italic, source (`Google`/`Custom`), license note (required), `File: MediaRef`.
- `PlanRecord` + `SlotRecord`: date, name; slots with type (`Song`, `Talk`, `Announcement`, `Media`, `Scripture`, `Heading`), order, title, owner, status (`Empty`/`Draft`/`Ready`), `SongId?`, `ThemeId?` (the slot's theme choice), and content reference.
- `PullRequest`/`PullResponse`, `PushRequest`/`PushResult` (per-record accepted / rejected-with-server-copy): defines the push/pull protocol shape without picking a transport.

Done when: round-trip tests pass for each type, a committed sample JSON file per type is parsed, unknown fields are tolerated, and the package check shows no Avalonia.

**Status (2026-12-05): tasks 1 and 2 DONE** (13 tests, `tools	est.ps1 -Project PortalTests`, no Avalonia in either package list). Shipped: `RecordMeta`, `MediaRef`, `FontRecord` (+ `Validate()` requiring a licence note), `SlotRecord`, `PlanRecord`, `RecordEnvelope` (collection + meta + raw JSON data, so one message can carry any collection), `PullRequest/Response`, `PushRequest/Result` (`PushItemResult`: accepted with `NewVersion`, or rejected with `ServerCopy`), `SchemaVersion` on each top-level record/message, `PortalJsonContext` + `PortalJson.Serialize/Deserialize` (camelCase, enums by name, nulls omitted, unknown fields ignored). A test fails if a contract type is missing from the JSON context. Verified in the trimmed WASM build (probe in `spikes/RealRendererWasm`). **`SongRecord` / `ThemeRecord` are deliberately not here yet: they are defined with their mappers in task 3.**

### 2. `HandsLiftedApp.Portal.Tests`

Pure MSTest project (no Avalonia, no dispatcher), mirroring `HandsLiftedApp.Rendering.Tests`. `tools\test.ps1 -Project PortalTests`. Add it to the script.

### 3. Song and theme mappers (Data model <-> DTO)

With `Data` UI-free, one mapper layer serves desktop and WASM: `SongMapper` / `ThemeMapper` in `HandsLiftedApp.Portal` convert `SongItem` / `BaseSlideTheme` to and from `SongRecord` / `ThemeRecord` (versioned: `SchemaVersion`, stable field names, no `Calculated*` or other derived values). Wire JSON uses the source-generated `System.Text.Json` context from task 1; XML stays only as the desktop file format. Tests: live object -> DTO -> JSON -> DTO -> live object equality for every persisted property; a test that fails when a new persisted `BaseSlideTheme` property is not covered by the DTO (same idea as `ThemeSnapshotTests`).

**Status (2026-12-05): task 3 DONE** (26 Portal tests in total, also verified in the trimmed WASM build). `SongRecord` (+ `StanzaRecord`) and `ThemeRecord` in `HandsLiftedApp.Portal`; `SongMapper` / `ThemeMapper` (`ToRecord(model, version, updatedAt)` / `ToSong` / `ToTheme`); `HeadlessReactiveUI.Init()` (the init + Immediate schedulers the Data models need outside the desktop). Decisions made while building it:
- Record ids are the model ids (`SongItem.UUID`, `BaseSlideTheme.Id`); `ThemeId` = `SongItem.Design` / `SongStanza.Design` (empty Guid = use the default).
- Colours are always `#aarrggbb` (never colour names); font weight is the numeric weight (names such as Normal/Regular and SemiBold/DemiBold share numbers).
- Media paths become `MediaRef` through a `MediaPathMap` (default: kind `Local`, path kept as the name, lossless). Task 5's media store supplies the real Drive/server mapping.
- A stanza's default colour (derived from its name when unset) is written explicitly, as the XML already did.
- `SongItem.Arrangement` (the current arrangement list) is persisted in XML, so it is in the contract.
- Coverage guard: `ThemeMapper.MappedMembers` / `SongMapper.MappedMembers` must equal the model's persisted members (`[DataMember]` for themes; public settable non-`[XmlIgnore]` properties for songs), and every theme member has a mutation test proving the mapper reads it. Adding a persisted property to the model fails these tests until it is added to the record and mapper.
- Not covered: non-song playlist items (scripture, media groups, ...), which stay desktop-only for now.

Risk: song XML has legacy quirks (no persisted UUID before a past fix, relative motion-background path). Desktop-side reads go through the already-registered `SongLibraryIndex` entry, so those are normalised first.

### 4. Plan model decision (small, mostly design)

**Status (2026-12-05): task 4 DONE** (`PlanBuilder` + `ScriptureReference` in Portal, 20 new tests; 46 Portal tests total). Decision as proposed: no conversion of existing playlists; the plan is the source and the playlist is built from it. `PlanBuilder.Build(plan, defaultTranslation)` returns the items plus a list of `SlotIssue`s (slots that could not be built, with a reason: no song chosen, unreadable scripture reference, Talk/Announcement/Media not supported yet). Item UUID = slot id, so rebuilding a changed plan keeps item identity. Limitations to carry into phase 4: a song slot's `ThemeId` is not applied (`SongItemReference` has no theme field; the song's own theme is used); scripture translation is a single builder argument, not per slot; a bare chapter ("Psalm 23") is stored as verses 1..999.

Decide and document how a playlist relates to a plan. Proposal for this phase: **no automatic conversion** of existing playlists. Phase 4 builds a playlist from a plan (song slots -> `SongItemInstance` by UUID, scripture and heading items -> the existing item types; Talk/Announcement/Media slots -> media group items using `MediaRef`s). In phase 2 only the record types exist, plus an in-memory `PlanBuilder` test showing a plan can be turned into the item list for song/heading/scripture slots.

### 5. `IMediaStore`

**Status (2026-12-05): task 5 DONE** (7 tests in `HandsLiftedApp.Tests/MediaStoreTests.cs`; Core now references Portal). Differences from the text below: the interface also has `CheckAsync(media, verifyChecksum)` returning `MediaStatus` (Ok / Missing / ChecksumMismatch), which the Saturday report (task 7) will use; both stores share `FileMediaStoreBase`; `DriveMountMediaStore.CreatePathMap(mountRoot)` is the real `MediaPathMap` (path under the mount -> Drive ref with forward-slash relative path, anything else stays Local). The Drive store treats a `DriveRelativePath` that escapes the mount (`..`, rooted) as missing. `avares://` counts as available but has no file path. Not tested: opening an `avares://` asset (needs a running Avalonia app). No call sites are rewired yet. A full run showed one unrelated flake (`SongLibraryIndexTests.RegisterFromScan_FileGenuinelyLacksPersistedUuid_StampsIt`, a file-lock IOException; it passed 5 of 5 on rerun).

In `HandsLiftedApp.Portal` (interface, UI-free): `Task<Stream?> OpenAsync(MediaRef)`, `bool IsAvailableLocally(MediaRef)`, `Task EnsureLocalAsync(MediaRef, IProgress<double>?, CancellationToken)`, `string? TryGetLocalPath(MediaRef)` (the renderer and mpv want file paths).

Implementations in Core:

- `LocalDiskMediaStore`: today's behaviour (paths resolved through `RelativeFilePathResolver`; `avares://` left alone).
- `DriveMountMediaStore`: resolves `DriveRelativePath` under a configured Drive mount root; verifies `Md5` when asked (can be slow; optional, used by the Saturday report); reports missing files.

No call-site rewiring in this task beyond what the song mapper needs. Wiring `PortableAssetCopier` and the playlist media paths through the store is a later step because it touches the portable-playlist rules (copy-on-add into `Media/`, `Themes/`). Tests: temp folders for both stores; a missing file, a changed checksum, an `avares://` path.

### 6. Desktop `IFontProvider` backed by the font library

- `FontLibraryProvider : IFontProvider`: loads font files from a local font cache folder with `SKTypeface.FromData`, returns a fresh typeface per call (CLAUDE.md rule), falls back to `SystemFontProvider`.
- Registered in Core's module initializer next to `AvaloniaRenderServices`; no fonts cached means identical behaviour to today.
- Spike item (timeboxed, report in the plan's notes): can the Avalonia-drawn views (`CustomSlideRender` thumbnails, stage display next-slide) use cached fonts, or must they switch to the Skia path? SkiaSharp variable-font handling: test one variable font and one static set.
- Tests: weight/italic selection from a temp folder of the spike's Arial files; fallback; fresh-instance rule.

### 7. Pull-report primitives

Pure functions in the contract/Core: given a pulled set of records, report missing media (via the stores), missing fonts for each theme in use, and songs without a theme. Feeds the Saturday check in phase 4. Tests with fake stores.

### 8. Documentation

- Section 5 step 1 is already amended (decouple `Data`); update phase 2 in section 8 to match.
- CLAUDE.md: replace the "`HandsLiftedApp.Data` may use Avalonia" assumptions (e.g. the namespace-vs-project section's dependency note), add the UI-free rule and the package check for `Data`, and a short "Portal contract" section (project, versioning fields, serializer).

## Out of scope for phase 2

PocketBase collections and any server code; the sync client and its UI; web UI; plan <-> playlist conversion in the app; wiring `PortableAssetCopier` through `IMediaStore`; Google Drive API access.

## Order and checkpoints

0a -> 0b -> 0c -> 0d -> 0e (checkpoint: `Data` Avalonia-free, all tests and click-through green) -> 1 -> 2 -> 3 -> 5 -> 6 -> 4 -> 7 -> 8. Task 0 must go first and finish before any parallel work touches `Data`. After it, tasks 5 and 6 are independent of each other and could run in parallel sessions in separate worktrees.

## Open questions this plan does not settle

- Exact `ThemeRecord` shape for `ThemeSnapshot` fields that change as the renderer evolves (versioning of the contract itself: a `SchemaVersion` field per record type, added in task 1).
- Whether stanza colours and other editor-only fields belong in the contract (proposal: yes for stanza colour, since songs round-trip through the web editor).
- Whether the desktop pulls the whole library or only referenced songs (design doc, open).

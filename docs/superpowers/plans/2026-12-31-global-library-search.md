# Global Library Search Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Find tab's search box searches every library (media subfolders included) and adds a result to the playlist.

**Architecture:** An app-wide `GlobalLibrarySearch` service (owned by `LibraryViewModel`) keeps the media file list in memory and ranks matches from all libraries. A `GlobalSearchViewModel` plus `GlobalSearchResultsView` present them and raise "result chosen"; the Add Item Find tab is the first host.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, ReactiveUI 23, MSTest, Avalonia.Headless.

**Spec:** `docs/superpowers/specs/2026-12-31-global-library-search-design.md`

## Global Constraints

- Typing must never wait on disk or a cloud drive: no file IO on the UI thread in `Search`.
- No scanning until the first non-empty search; no slower app start.
- No change to how a single library searches (`Library.Search`, `LibrarySearch`, the library pane, `ResultsView`).
- Nothing in the service, view model or results view may depend on the Add Item dialog.
- Home's `Media/Pasted` is excluded (`PortableAssetCopier.PastedSubfolder`). Scripture libraries are excluded.
- Separate copies of a file are both listed (accepted). The same full path is listed once.
- Log messages use "-", never an em dash.
- Never run `find`/`grep` in a shell. Ignore `.claude/worktrees/`.
- Tests run with `tools\test.ps1 -Project <Tests|UiTests> -Filter <name>`.

## Review Focus

- Escape in the search box must clear the box, not close the dialog (the close button is `IsCancel`). Test in Task 4.
- A file deleted or renamed since the scan is chosen: playlist unchanged, dialog stays open, list rescans. Test in Task 4.
- A media folder that is unmounted or has an unreadable subfolder: other results still show. Test in Task 2.
- Library setup changes while a scan is running: stale results must not be kept. Test in Task 2.
- Several words in any order, any case, with extra spaces ("  Sin   CONFESSION "). Test in Task 2.

---

### Task 1: Ranked song matching

**Files:**
- Modify: `HandsLiftedApp.Core/Models/Library/SongLibrary.cs`
- Modify: `HandsLiftedApp.Core/Models/Library/SongFuzzyMatcher.cs`
- Test: `HandsLiftedApp.Tests/Models/Library/SongLibraryTests.cs`

**Interfaces:**
- Produces: `internal IReadOnlyList<(LibraryItem Item, bool TitleMatch)> SongLibrary.SearchRanked(string[] tokens)` (tokens lower-case, non-empty).

- [ ] **Step 1: Write the failing test** `SearchRanked_FlagsTitleMatchesApartFromLyricMatches`, using that file's existing song-writing and index-wait helpers: songs "Grace Song" (lyrics "hello") and "Other" (lyrics "grace upon grace"). After `IsIndexReady`:

```csharp
var hits = library.SearchRanked(new[] { "grace" });
Assert.AreEqual(2, hits.Count);
Assert.IsTrue(hits.Single(h => h.Item.Title == "Grace Song").TitleMatch);
Assert.IsFalse(hits.Single(h => h.Item.Title == "Other").TitleMatch);
```

- [ ] **Step 2:** Run `tools\test.ps1 -Project Tests -Filter SearchRanked`. Expected: build error, `SearchRanked` not defined.
- [ ] **Step 3: Implement.** Add `internal static bool SongFuzzyMatcher.MatchesTitle(string[] tokens, string title)` (every token scores above 0 against the title, subsequence allowed). `SearchRanked` returns entries with `Score > 0`, flagged by `MatchesTitle`. While the index is not ready, return items whose title contains every token, all flagged `true`. `Search` stays unchanged.
- [ ] **Step 4:** Run the same command. Expected: PASS.
- [ ] **Step 5: Commit** `feat: ranked song matching for global search`

---

### Task 2: `GlobalLibrarySearch` service

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/GlobalSearchResult.cs`
- Create: `HandsLiftedApp.Core/Models/Library/MediaFileScanner.cs`
- Create: `HandsLiftedApp.Core/Models/Library/GlobalLibrarySearch.cs`
- Modify: `HandsLiftedApp.Core/Models/Library/Library.cs` (add `public bool IsHome { get; init; }`)
- Modify: `HandsLiftedApp.Core/ViewModels/LibraryViewModel.cs` (set `IsHome = true` on the Home library in `RebuildLibraries`; add the service property)
- Test: `HandsLiftedApp.Tests/Models/Library/GlobalLibrarySearchTests.cs`

**Interfaces:**
- Consumes: `SongLibrary.SearchRanked` (Task 1).
- Produces:

```csharp
public enum GlobalResultKind { Song, SlideBlock, Image, Video, Pdf, PowerPoint }

// Location: library label, plus " > sub > folder" for media below the root
public sealed record GlobalSearchResult(GlobalResultKind Kind, string Title, string FullPath, string Location, bool TitleMatch);

public sealed record MediaFile(string FullPath, string Name, string RelativeFolder, GlobalResultKind Kind);

internal static class MediaFileScanner
{
    // excludedRelativeFolder is relative to root; null means none
    public static IReadOnlyList<MediaFile> Scan(string root, string? excludedRelativeFolder);
}

public sealed class GlobalLibrarySearch
{
    public GlobalLibrarySearch(Func<IReadOnlyList<Library>> libraries,
        Func<string, string?, IReadOnlyList<MediaFile>>? scan = null);   // default MediaFileScanner.Scan
    public bool IsScanning { get; }
    public bool IsCurrent { get; }      // the cache matches the current media library folders
    public Task RefreshAsync();         // scans off the calling thread; joins a scan already running
    public IReadOnlyList<GlobalSearchResult> Search(string? term);       // memory only
    public IObservable<Unit> ObserveChanges();   // scan finished, song index ready, a library's Items changed
}
// LibraryViewModel
public GlobalLibrarySearch GlobalSearch { get; }   // = new(() => Libraries)
```

- [ ] **Step 1: Write the failing tests** in `GlobalLibrarySearchTests`, on temp folders, with `Library` instances built from `LibraryConfig.LibraryDefinition` and a counting `scan` wrapper:

| Test | Setup | Assertions |
|---|---|---|
| `Search_FindsMediaAtAnyDepth` | `root/a/b/confession.jpg` | after `RefreshAsync`, one result, `Location == "Sermons > a > b"`, `Kind == Image` |
| `Constructor_AndEmptyTerm_DoNotScan` | any | scan count 0 after construction and `Search("  ")`; result empty |
| `Search_UsesCache_UntilRefreshed` | add a file after first refresh | not found; found after `RefreshAsync` |
| `Scan_SkipsHiddenAndPasted_AndUnsupported` | Home with `Media/Pasted/x.png`, hidden folder, hidden file, `x.txt`, `Media/Images/x2.png` | only `x2.png` |
| `SamePathInTwoLibraries_ListedOnce_UnderSpecificLibrary` | Home root contains the other library's folder, Home first in the list | one result, `Location` starts with the other label |
| `AllWordsRequired_AnyOrder_AnyCase` | `Confession of Sin.jpg`, `Confession.jpg` | `Search("  Sin   CONFESSION ")` returns only the first |
| `TitleMatchesComeFirst_ThenByTitle` | song "Zed" with lyrics "grace", media `grace2.jpg`, `grace10.jpg` | order `grace2.jpg`, `grace10.jpg`, `Zed` |
| `SlideBlocks_MatchByTitle` | a `SlideBlockLibrary` with block "Confession" | `Kind == SlideBlock`, title without `.slideblock` |
| `MissingFolder_OtherResultsStillShow` | one media library pointing nowhere | the others' results returned, no throw |
| `LibrariesChangedDuringScan_DiscardsStaleResult` | `scan` blocks on a `ManualResetEventSlim`; swap the library list, release | await `RefreshAsync`: only new library's files; `IsCurrent` true |

- [ ] **Step 2:** Run `tools\test.ps1 -Project Tests -Filter GlobalLibrarySearch`. Expected: build errors (types missing).
- [ ] **Step 3: Implement.**
  - Scanner: manual directory walk, skipping hidden entries, `try/catch` per folder (log a warning, keep going), depth limit 16, extensions `Library.SupportedMediaExtensions`, kind from the `Constants.SUPPORTED_*` lists.
  - "Media libraries" are those that are neither `SongLibrary` nor `SlideBlockLibrary`. The cache signature is their directories plus `IsHome`; on a mismatch the cache is ignored by `Search`, and `RefreshAsync` rescans until the signature it scanned still matches.
  - A missing root logs one warning per folder, as `Library.Refresh` does.
  - `Search`: lower-case tokens split on spaces; media matches when the file name contains every token; blocks by `LibraryItem.Title`; songs via `SearchRanked` (`Title` = `LibraryItem.Title`, `Location` = library label). Dedupe by full path (case-insensitive) visiting `IsHome` libraries last. Order: `TitleMatch` descending, then `NaturalSortStringComparer` on title (`OrdinalIgnoreCase`), then location.
- [ ] **Step 4:** Run the same command. Expected: all PASS.
- [ ] **Step 5: Commit** `feat: global library search service`

---

### Task 3: `GlobalSearchViewModel`

**Files:**
- Create: `HandsLiftedApp.Core/ViewModels/Search/GlobalSearchViewModel.cs`
- Test: `HandsLiftedApp.Tests/ViewModels/GlobalSearchViewModelTests.cs`

**Interfaces:**
- Consumes: `GlobalLibrarySearch` (Task 2).
- Produces:

```csharp
namespace HandsLiftedApp.Core.ViewModels.Search;
public sealed class GlobalSearchViewModel : ReactiveObject, IDisposable
{
    public GlobalSearchViewModel(GlobalLibrarySearch search);
    public string SearchTerm { get; set; }
    public bool HasQuery { get; }                               // term is not blank; immediate
    public IReadOnlyList<GlobalSearchResult> Results { get; }   // debounced 100 ms
    public GlobalSearchResult? SelectedResult { get; set; }
    public bool IsScanning { get; }
    public bool HasNoResults { get; }                           // HasQuery, searched, empty, not scanning
    public void Refresh();                                      // forces a rescan
}
```

- [ ] **Step 1: Write the failing tests** (inside `DispatcherTestThread.Run`, polling with a bounded wait while pumping the dispatcher):
  - `FirstQuery_StartsOneScan_LaterQueriesDoNot`: scan count 0 before typing, 1 after "a" then "ab" (one media library).
  - `NewViewModel_AnswersFromCache_ThenRescans`: second view model on the same service, after adding a file: type, old file appears, new file appears, scan count 2.
  - `ShowsScanningNotNoResults_WhileScanRuns`: blocked scan: `IsScanning` true, `HasNoResults` false; released with no match: `HasNoResults` true.
  - `Selection_SurvivesRefresh_AndNothingIsPreselected`: `SelectedResult` null after results arrive; select one, `Refresh()`, the selection has the same `FullPath`.
  - `ClearingTerm_EmptiesResults`: `HasQuery` false, `Results` empty.
- [ ] **Step 2:** Run `tools\test.ps1 -Project Tests -Filter GlobalSearchViewModel`. Expected: build error.
- [ ] **Step 3: Implement.** Re-run `Search` on the debounced term and on `ObserveChanges()`, observed on `RxSchedulers.MainThreadScheduler` (search runs on the UI thread: it is memory only and library collections belong to that thread). On a non-blank term call `RefreshAsync` if this instance has not yet, or `!IsCurrent`. Re-select by `FullPath` after replacing `Results`.
- [ ] **Step 4:** Run the same command. Expected: PASS.
- [ ] **Step 5: Commit** `feat: global search view model`

---

### Task 4: Results view and the Find tab

**Files:**
- Create: `HandsLiftedApp.Core/Views/Search/GlobalSearchResultsView.axaml` and `.axaml.cs`
- Modify: `HandsLiftedApp.Core/Views/AddItem/Pages/StartView.axaml` and `.axaml.cs`
- Modify: `HandsLiftedApp.Core/ViewModels/AddItem/AddItemViewModel.cs`, `Pages/StartViewModel.cs`
- Modify: `HandsLiftedApp.Core/Controls/HandleAddItemButtonClick.cs`, `HandsLiftedApp.Core/Assets/AddItemFlyoutResourceDictionary.axaml.cs`
- Modify: `CLAUDE.md` (short "Global library search" section: service, view model, view, how a second host uses them)
- Test: `HandsLiftedApp.UiTests/GlobalSearchUiTests.cs`

**Interfaces:**
- Consumes: `GlobalSearchViewModel` (Task 3), `LibraryViewModel.GlobalSearch`.
- Produces:

```csharp
// GlobalSearchResultsView, DataContext = GlobalSearchViewModel
public event EventHandler<GlobalSearchResult>? ResultChosen;
public void FocusFirstResult();
// AddItemViewModel
public GlobalSearchViewModel Search { get; }      // created on first use
public void BeginSearchSession();                 // disposes and replaces Search
// StartViewModel
public GlobalSearchViewModel Search => AddItemViewModel.Search;
```

- [ ] **Step 1: Write the failing UI tests.** Open the main window, set `MainViewModel.LibraryViewModel.Libraries` to a temp song library ("Confession Song") and a temp media library (`May/confession-bg.png`), open the dialog with `HandleAddItemButtonClick.ShowAddWindow(null, window)`, type into the `SearchBox`'s `TextBox`.
  - `TypingListsResultsFromAllLibraries`: both titles and the text "Media > May" become visible; the library tiles are hidden; `Screenshot("global-search")`.
  - `AddButton_AddsItem_AndClosesDialog`: click Add on the song row: playlist has one `SongItemInstance`, the dialog is closed.
  - `Escape_ClearsBox_ThenDialogStaysOpen`: Escape with text: text empty, dialog open, tiles visible.
  - `Enter_AfterTyping_AddsNothing_DownThenEnterAdds`: Enter in the box: playlist empty. Down, Enter: one item.
  - `ChoosingDeletedFile_KeepsDialogOpen`: delete the song file, click Add: playlist empty, dialog open.
- [ ] **Step 2:** Run `tools\test.ps1 -Project UiTests -Filter GlobalSearch`. Expected: FAIL (no results appear).
- [ ] **Step 3: Implement.**
  - Find tab: a `Grid` with rows `Auto,*`: the `SearchBox` (`SearchText="{Binding Search.SearchTerm, Mode=TwoWay}"`), then the existing tiles `ScrollViewer` (hidden when `Search.HasQuery`) and the results view (shown when it is). Delete the unused `SearchBox_OnSearchClicked` and `SearchBox_OnSearchButtonClick`.
  - Results view: `ListBox` two-way on `SelectedResult`; row = kind `MaterialIcon` (converter: `Music`, `CardMultiple`, `Image`, `Video`, `FilePdfBox`, `FilePowerpoint`), title, location in grey, "Add" button (`Focusable="False"`). Double-tap on the row (not on the button) and Enter on the selection raise `ResultChosen`. Text lines "Still scanning folders..." (`IsScanning`) and "No results" (`HasNoResults`).
  - `StartView`: Escape with non-blank term clears it and sets `e.Handled`; Down calls `FocusFirstResult`. On `ResultChosen`: if `!File.Exists(FullPath)` call `Search.Refresh()` and stop; otherwise send `AddItemByFilePathMessage(new List<string> { FullPath }, AddItemViewModel.ItemInsertIndex)` and close the window.
  - Call `BeginSearchSession()` before `Page` is set at both places that open the dialog.
- [ ] **Step 4:** Run the same command. Expected: PASS. **Read** `HandsLiftedApp.UiTests/bin/Debug/net10.0/screenshots/global-search.png`.
- [ ] **Step 5:** Run `tools\test.ps1`. Expected: all projects pass.
- [ ] **Step 6:** Ask the user to try it in their normal app (the throw-away devtools profile has no libraries): type "confession" in Find, expect results from the Drive subfolders and typing that stays responsive during the scan.
- [ ] **Step 7: Commit** `feat: global library search on the Add Item Find tab`

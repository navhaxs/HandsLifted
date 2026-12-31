# Global library search - design

Status: approved.

## Intent

The search box on Add Item > Find does nothing today (`StartView.SearchBox_OnSearchClicked` is empty and
`SearchText` is not bound). An operator should be able to type once and find a song, slide block or media file
in **any** library, then add it to the playlist without first choosing a library. Media is mostly filed in
subfolders (on the current setup: about 10 files at the top of the media libraries, about 300 below), so the
search must reach into subfolders.

A later feature will put the same search somewhere in the main window, so nothing in it may depend on the
Add Item dialog.

## Goals

- Typing in the Find search box shows matches from all libraries in one list.
- Media libraries are searched at every depth.
- Nothing is scanned until the first search. The file list is then kept in memory for as long as the app runs.
- The search engine and the results list are reusable by a future main-window entry point.

## Non-goals (first version)

- A preview pane for the selected result.
- Any main-window UI.
- Matching on folder names (folders are shown, not searched).
- Searching inside media files, PDFs or presentations.
- Scripture/Bible libraries (they are not browsable libraries).

## Anti-goals

- Typing must never wait on disk or a cloud drive.
- No slower app start, and no scanning for someone who never searches.
- No change to how a single library searches (library pane, Add Item results page).

## Approaches

| | How | Trade-off |
|---|---|---|
| **A. In-memory file list, refreshed in the background (chosen)** | Scan media folders once, search the list | Instant results; a file added moments ago appears a moment late |
| B. Walk folders on every search | No cache | Always current, but lags on Google Drive folders |
| C. Saved index plus folder watching | Index file on disk | Fast right after launch; much more code, unreliable change notifications on Drive |

A was chosen: the data is small (hundreds of files) and it keeps typing instant.

## Behaviour

- Empty box: the Find page looks as it does today (library tiles). Non-empty box: the tiles are replaced by
  the result list.
- Search runs as you type (debounced, like the existing library search). Pressing Enter is not required.
- **First search** starts the media scan. Songs and slide blocks show at once; media results join when the
  scan finishes, with a "Still scanning folders..." line meanwhile.
- **Cache:** kept across Add Item dialog openings. The first search made from a newly opened dialog answers
  from the cache and starts one quiet background rescan; the list updates when it finishes. Changing the
  library setup (Setup window) or the media library path discards the cache; the next search rescans.
- **Sources:** song libraries, slide block libraries, media libraries, and the Home media library. Home's
  `Media/Pasted` folder is left out (clutter). A file reachable from two libraries is listed once, under the
  more specific library rather than Home. Two separate copies of a file (adding to a playlist copies it into
  the media library) are both listed; this is accepted for now, as the import and media library strategy
  needs its own rethink.
- **Media file types:** the set libraries already accept (images, video, PDF, PowerPoint). Hidden files and
  folders are skipped.
- **Matching:** songs by title, copyright and lyrics (the existing fuzzy matcher). Slide blocks and media by
  name, every typed word required, case-insensitive.
- **Order:** title/name matches before lyrics-only or copyright-only song matches; within a group by title.
- **Row:** kind icon, title, library name (plus subfolder path for media), Add button. Double-click also adds.
  Enter adds the selected row.
- **Selection (designer's call):** no row is preselected, so Enter straight after typing does nothing. Down
  arrow moves from the box into the list. A selected row stays selected when the list refreshes.
- **Adding** works as it does today: the file goes to the dialog's insert position through
  `AddItemByFilePathMessage`, and the dialog closes.
- **No matches:** "No results" (only once any scan has finished).
- **Unavailable folders** (drive not mounted) are skipped with one warning; they never block other results.
- **Escape** in a non-empty box clears it.

```
Add Item > Find
  [ confession                       x ]
  | [block] Confession of sin    Confessions          [Add] |
  | [song]  Confession Song      Songs                [Add] |
  | [video] confession-bg.mp4    Sermon Media > May   [Add] |
  | Still scanning folders...                               |
```

## Structure

- **`GlobalLibrarySearch`** (Core, one app-wide instance, no UI types): owns the media file cache, takes the
  current libraries, and turns a search term into ranked results. It also reports whether a scan is running.
  Scans run off the UI thread; only one runs at a time.
- **Global search view model and results control:** the list, the scanning and empty states. The host supplies
  what "add this result" does (the dialog: insert at its position and close; a future main window: its own
  rule).
- The Find page hosts the search box and the control.

## Testing

- Unit tests for the search service on temporary folders: recursion, hidden and `Pasted` exclusion,
  de-duplication, ranking, lazy first scan, cache reuse, rescan, invalidation, missing folder.
- A headless UI test: type in the Find box, see results from two libraries including a subfolder, add one.
- A screenshot check of the result list.

## Left to the builder

Class and file names, how the dialog-opened rescan is signalled, row styling.

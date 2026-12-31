# Slide block library: manual click-through

Done live on 2026-12-31 with `tools\devtools.ps1`-style launch (empty throw-away profile). Items marked (not done) still need a human.

1. Setup > Library > "+ Add Slide Block Library": set a folder. Persisted to `library.yml` as `Type: SlideBlock`. Done.
2. Library window / main-window Library pane: pick "Slide Blocks", click "New slide block", enter a title (dialog is the Rename dialog, so it says "Rename"). File `<title>.slideblock.xml` appears, editor window opens. Done.
3. Editor: Insert Item > Add Slide writes a third item to the file; selecting the slide and adding a Text element writes through (nested element edit). Done.
4. Library pane preview shows the block's slide thumbnails plus "Edit slide block" and "Add to playlist". Done.
5. "Add to playlist": playlist gets a `SlideBlockItemInstance` titled after the block, 1 slide. Done.
6. Add a slide in the editor while the item is in the playlist: the playlist item goes 1 -> 2 slides, the playlist undo stack stays at "Add Item". Done.
7. Delete the block file and refresh the library: playlist item shows "(Missing slide block)". (not done live: the library context menu did not open from a synthetic pointer; covered by `Removed_SwitchesToMissingPlaceholder_AndBackOnReRegister`).
8. (not done) Double-click a library row opens the editor; right-click Duplicate makes an independent block (new id); Delete removes it.
9. (not done) Playlist item "Edit" button opens the block editor; a playlist slide menu Delete / Duplicate / Hide / Change Media / Split opens the block editor instead.
10. (not done) Image slide inside a block: add media inside the library folder tree and confirm it survives save/reload with a relative path.

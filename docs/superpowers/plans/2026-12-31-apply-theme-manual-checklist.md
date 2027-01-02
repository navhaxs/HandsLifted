# Apply a theme to a slide block: manual click-through

Done live on 2027-01-01 with `tools\devtools.ps1` (fresh temp profile, NDI off, hand-written themes with layouts), except items marked (not done), which need a human. Buttons and menus were invoked through devtools, not a real mouse.

Setup: a block with a one-text-box slide, an image-only slide and a slide with three text boxes; a General theme with a fixed picture and fixed text, a Song theme, and the block added to a playlist.

Apply theme (banner button)
1. The menu lists the playlist's themes under their group titles. Done.
2. A General theme: the text slide and the largest box of the multi-box slide take the Body box's position and style; other boxes stay; fixed picture and text arrive; the image-only slide is untouched; the status says "Applied to 2 slides". Done.
3. The same theme again: "Nothing to change", no duplicates, also after a restart. Done.
4. A Song theme on top: the first theme's picture and text are replaced, not added to. Done.
5. The playlist and library thumbnails follow while the editor is open. Done.

Apply layout (right-click a thumbnail in the block editor)
6. Right-click > Apply layout > theme > Song title: only that slide changes; its text becomes the Title; an empty Copyright box appears. Done (menu opened with a synthetic right-click, submenus with the keyboard).
7. Move the real mouse through the submenus; each right-clicked thumbnail applies to itself. (not done)
8. The item is absent from the menu on a media slide and in an ordinary group editor. (not done live; covered by a UI test)

Undo and editing
9. The editor's Undo and Redo buttons and Ctrl+Z step through applies; the slide editor's own arrows are greyed after an apply. Done.
10. Type into Copyright after applying, then block Undo and Redo: the typed text comes back. Done (through the Text field).
11. Type on the canvas (double-click) and, with the box still open, apply: the typed text is kept. (not done live; covered by a UI test)
12. A filled Copyright box stays when another theme is applied. Done. It can overlap the new layout's boxes or sit behind them: move or delete it by hand.

Persistence
13. Exit, restart, open a playlist that uses the block: slides look the same, and editing from the item's Edit > Edit item applies as before. Done (hand-written playlist and recent list).
14. Save the playlist with Save As and load it. (not done: file dialog)

Pictures and failures
15. A theme picture outside the media library is copied into Media\Images. (not done live; covered by a unit test)
16. With no media library and such a theme: a "Couldn't apply the theme" message, the banner says so, the block file is unchanged. Done. The message belongs to the main window, so the main window comes in front of the block editor with the message over it.
17. Motion theme: only its still background colour and picture are copied. (not done)

Output
18. An applied slide on the projector, stage display and NDI. (not done)

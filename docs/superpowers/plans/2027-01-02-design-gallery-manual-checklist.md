# Design gallery: manual click-through

Needs the live app and a real mouse (`tools\devtools.ps1 start`, unlocked desktop): headless tests raise drag events by hand and cannot start a real drag.

Set up: a playlist with a song, a scripture reading, a Slide Block, a media group (custom slides with text, and one picture) and a section heading; one design of each type.

Dragging from the gallery
1. Song design onto a song's outline row: the overlay says `Link "X" to song`; drop: the song takes it, nothing is inserted, no insertion line shows at any point. One Undo restores.
2. Scripture design onto a reading's block header in the slides view, then onto one of its slides: `Link "X" to scripture` over the whole block.
3. A design onto a group's header: `Apply "X" to N slides`; all its slides with text change, the picture does not. One Undo restores.
4. Onto a single thumbnail: `Apply "X" to slide`, overlay on that thumbnail only.
5. Mark several slides (shift/ctrl-click), drop onto one of them: all marked slides get it. Onto an unmarked one: that slide alone.
6. Refused (no-drop cursor, no overlay): heading row, space below the last row, space between thumbnails, the picture slide, a song design on a reading, the live pane, the "add item" button.
7. Press Esc mid-drag, and release outside the window: no overlay remains.
8. The overlay label on a narrow outline row covers part of the item's title: check that it is still clear which row is the target.
9. With a long playlist and a long slides view, drag near the edges: overlays stay within what is on screen.
10. Drag a slide, a file and a playlist item afterwards: their insertion lines still work.

Drop while an editor is open
11. With a Slide Block's editor window open, drop onto its slides in the main window: the editor shows the change, and the editor's Undo (not the main window's) takes it back.
12. With a media group's editor open, and with a slide's text box being typed in: drop; the typed text is kept; Undo in the main window restores the style and leaves slides edited since alone.
13. With the song editor open on a song, link a design to it: the step is on the song editor's history.

Live output
14. Drop onto the item that is live: the projector keeps its old look until the slide is clicked again.

Gallery
15. Hover a song and a scripture design: layouts cycle with the bar and name; a General design does nothing.
16. Scroll with the wheel while hovering: previews stop on the tile left behind.
17. Hover a design while the gallery gains one (rest the mouse on a tile and press Ctrl+Z to bring back a removed design): the preview either carries on or stops cleanly and starts again on the next hover; no other tile is left cycling.
18. "+" > each kind: the new design is scrolled into view, clear of the button.
19. Tile menu: Duplicate, Remove (refused for a default), Move to, Set as default; each is one Undo in the main window. Repeat with the designer window open: its Undo does not list them.
20. Export a design from its tile menu, then Import... it from "+": it comes back as a separate design. (No automated test.)
21. Double-click and Enter open the designer window on that design.
22. Make the bottom panel short and tall: thumbnails follow. At 125% and 150% display scaling, headings, names and captions are not clipped or wrapped.

# Themes as layouts: manual click-through

Done live on 2026-12-31 with `tools\devtools.ps1` (fresh temp profile, NDI off), except items marked (not done), which need a human.

Old libraries
1. Put a theme file without layouts in the themes folder, open the designer, select it, switch tabs, toggle Preview, restart: the file's content and timestamp do not change. Done (hand-written song and scripture themes).
2. Same with a copy of the church's real theme library; slides look as before, except that long scripture headers now shrink to fit. (not done)

Designer
3. A song theme has tabs "Song title" and "Stanza", a scripture theme "First slide" and "Following slides", a general theme "Slide". Done.
4. Add a text box on Stanza and type: the list thumbnail follows, the file gains both layouts. Done.
5. "Copy from Stanza" on Song title: background and fixed boxes arrive, Title and Copyright stay. Done.
6. Editor Undo/Redo buttons and Ctrl+Z / Ctrl+Y: add, type and copy are separate steps; undoing the first removes the layouts again. Done.
7. Role button: lists only the layout's roles; picking Body moves it from the other box; one undo step. Done.
8. Set Background to MotionBackground: the video, speed and folder settings appear, the layout still shows its colour. Done without a video.
9. Edit each of the other layouts by dragging and resizing with the real mouse. (not done; boxes were resized through the number fields)
10. Add a logo picture to a layout: it is copied into the media library and stored relative in the theme file. (not done: file dialog)
11. Export a theme with layouts and a picture, import it again. (not done: file dialog)
12. Designer panel (main window, "Designer" button) at the church machine's screen size: theme list, a preview per layout and the theme settings are readable; "Open designer" opens the designer window on the same theme.

Font weight
20. On a theme layout and on a custom slide, pick a weight from the toolbar's weight button while typing in a box: typing carries on, Bold follows, each pick is one Undo.
21. Pick a weight with a font from the media library's Fonts folder: only its weights (and the box's own) are listed. (not done)

Output
13. A reading uses the saved First slide and Following slides boxes, also after "Set as default for Scripture" on an existing reading. Done (thumbnails).
14. A long scripture header shrinks into its box. Done (thumbnails).
15. A song uses the saved Song title and Stanza layouts, and a layout picture, on the projector, stage display, main NDI and thumbnails. (not done)
16. Motion theme with a video at 70% layout opacity: the colour shows over the video on projector and NDI. (not done)
17. Change the theme of one reading from its item's Edit > Theme list. (not done: the nested flyout does not open from devtools)

General themes
22. Take a song theme with an edited Stanza, set "Applies To" to General, then change the Slide layout: songs and readings using it follow the Slide layout; set it back to SongTheme and the old Stanza returns. (not done live)

Persistence
18. Edit a file theme, restart: layouts, thumbnails and the scripture default are still there. Done.
19. Edit the built-in default theme, exit from the app menu, restart: the layout is still there. Done.

Layouts are edited in the designer window ("Open designer" or app menu > Slide Designer).

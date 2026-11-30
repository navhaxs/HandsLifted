# Hide / unhide slides: manual checklist

What a human with a real mouse, a projector and real files still has to check. The live-app run (devtools, empty profile, locked-screen safe: `/pointer`, `/key`, `/click` invoke) already covered: right-click Hide/Unhide on a custom-slide group, greyed thumbnail, a plain click on a hidden slide doing nothing, Right/Left skipping hidden slides (including hiding the live slide), Ctrl+Z / Ctrl+Y, and Next/Prev with one visible or zero visible slides (no crash, no error logs).

## Not covered by the live run

Setup: a playlist with a hand-made media group of 5+ slides (Add Item > Media, or Group > Blank Group then Add Custom Slide), plus a PDF group, a PowerPoint group and (if you have one) a Google Slides group.

### Hand-made groups (images / custom slides)
- [ ] Right-click slide 3 with a real mouse: the real popup shows "Hide"; click it. Thumbnail goes grey, number stays legible. Right-click it again: the menu says "Unhide".
- [ ] Left-click the hidden slide: nothing happens (live slide and projector unchanged). Shift/ctrl-click it: it gets marked without going live.
- [ ] Hide the LIVE slide (projector showing it), then press Next, then Prev: projector moves to the neighbouring visible slides, never onto a hidden one. The slide that was hidden stays on screen until you navigate (expected).
- [ ] Shift/ctrl-select 3 slides, right-click one: menu says "Hide 3 slides". Click it: all three grey, marks clear. Select them again: menu says "Unhide 3 slides"; click it.
- [ ] Mixed selection (some hidden, some not): the menu follows the slide you right-clicked (hidden -> Unhide, visible -> Hide).
- [ ] Drag a hidden slide to a new position and drop it: it moves, stays grey, still skipped by Next/Prev.
- [ ] Drag a visible slide next to hidden ones and a multi-selection that includes a hidden slide: hidden flags travel with their slides.
- [ ] Duplicate a hidden slide: note whether the copy is hidden or visible (the spec does not say) and flag it if it looks wrong.
- [ ] Edit menu (and Ctrl+Z / Ctrl+Y with focus NOT in a text box): "Undo Hide Slide" / "Redo" labels are right; undo un-hides, redo re-hides; multi-hide is ONE undo step.
- [ ] Autoplay (group menu: Edit > Autoplay Timer, set 3 s, tick the checkbox; the nested flyout could not be driven by devtools, so this was never run live): start the group, watch it pass over the hidden slide every lap.
- [ ] Autoplay with only ONE visible slide left: timer shows paused, nothing flashes or loops, app stays responsive. Unhide a slide: autoplay can be resumed.
- [ ] Autoplay when EVERY slide in the group is hidden: timer stays stopped, no error toast, Next/Prev moves on to the next playlist item (or stays, per the all-hidden rule) without hanging.
- [ ] Stage display window: after you navigate, its "next slide" preview never shows a hidden slide. Hiding/unhiding the next slide while it is open may leave the preview stale until the next navigation (known: the next slide is only recomputed when the live slide changes); verify it is right after you navigate.
- [ ] Projector window: hide slides while it is open; it never lights a hidden slide on Next/Prev.
- [ ] Remote control (phone / WebSocket client): next and previous skip hidden slides; jumping straight to a hidden slide by number behaves as you expect (note it).
- [ ] Hidden slides inside a song or scripture item: Hide is not offered (media-group slides only); nothing odd appears in their menus.

### Imported groups (Sync must keep hidden pages hidden)
- [ ] PDF group: hide page 2, save, press Sync / re-import with the SAME file: page 2 is still hidden.
- [ ] PDF group: replace the file with one that has fewer pages so the hidden page is gone, Sync: no other page becomes hidden by mistake.
- [ ] PDF group: replace with a file where a page was inserted before the hidden one, Sync: the originally hidden page stays hidden (key match), the new page is visible.
- [ ] PowerPoint group: hide a slide, save, Sync: still hidden. Then restart the app, Sync again: still hidden.
- [ ] PowerPoint group: delete the hidden slide in PowerPoint, Sync: a different slide does NOT become hidden.
- [ ] Google Slides group (if available): hide a slide, Sync: still hidden; delete that slide online, Sync: nothing else hides.
- [ ] Undo after a Sync: hide steps for that group are dropped, no crash (by design Sync itself is not undoable).
- [ ] Hide the LIVE page of a PDF / PowerPoint group while the projector shows it (and, for a PowerPoint embedded video or an online-video group, while the video plays): the projector does not re-transition and the video does not restart.
- Known limitations (do not file as bugs): an online-video group loses its hidden flags when it is re-Synced; a hide or unhide made while a Sync of that group is still running can be lost.

### Save and reopen
- [ ] Hand-made group with hidden slides: Save As to a real folder, close the app, reopen the playlist: same slides still grey, thumbnails render, Next/Prev still skip them. Open the file in a text editor: only the hidden slides carry `IsHidden="true"`.
- [ ] PDF, PowerPoint and Google Slides groups with hidden pages: save, reopen: hidden pages still hidden (stored as `HiddenSlideKeys` on the group), visible ones untouched.
- [ ] Open a playlist saved BEFORE this feature: loads normally, nothing hidden.
- [ ] Auto-save: hide a slide, wait for auto-save (or watch the title dirty dot clear), reopen from the Welcome screen recent list: still hidden.

## Things the live run could not do (devtools limits)
- Save As / Load use native file dialogs: persistence was verified only by the headless tests and by reading `IsHidden` on the live slide objects (`/dc`), not by reading a saved file from a running app.
- The Autoplay Timer flyout (a flyout nested in the group's Edit popup) does not show up in `/windows` or `/tree`, so autoplay could not be configured live.
- The "Edit item" window opened by an accidental Space key could not be closed through devtools (`Escape` / `Alt+F4` synthetic keys are ignored): close such windows by hand.
- No real drag-and-drop, no projector or stage display window, no PDF / PowerPoint / Google Slides files were available in the throw-away profile.

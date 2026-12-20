# Pinned item header: manual click-through checklist

Headless tests cannot open real popups, drag, or edit a title box with a keyboard. Run `tools\devtools.ps1 start` (stop your own running app first: it locks the Desktop build output), add 3+ songs and a section, scroll so a song's card is above the viewport, then check each line against the PINNED header (read a `shot` after each):

- [ ] Pin shows the topmost song's title, **Edit** button and arrangement pills; hidden at the very top of the playlist.
- [ ] A section heading at the top keeps the song above it pinned.
- [ ] Next song's card slides the pin up as it arrives (no cover-up, no flicker).
- [ ] **Edit** in the pin opens the song editor for that song.
- [ ] Title box in the pin: click, type, Enter: the item's title changes (and the card's, after scrolling back).
- [ ] Title edit started in the pin, then scroll so the pin switches song: the edit commits to the first song only.
- [ ] Drag a pill in the pin: arrangement reorders; card pills match.
- [ ] Hover a pill: "+" buttons show; the insert flyout opens and adds a stanza.
- [ ] Right-click a pill: Repeat and Remove work.
- [ ] Right-click the pin header: Move Up / Move Down / Duplicate Item / Remove Item act on the pinned song; Remove leaves no ghost pin.
- [ ] Thumbnail size slider while pinned: pin stays, no flicker.
- [ ] Click an outline entry (NavigateToItem) and use the next/prev slide buttons (FocusSelectedItem): the target header/slide is not hidden behind the pin.
- [ ] Item flash on navigate still highlights the card header.
- [ ] Very tall header (PowerPoint/PDF status row): pin stays within ~40% of the viewport.
- [ ] Light and dark theme: pin background/border readable.

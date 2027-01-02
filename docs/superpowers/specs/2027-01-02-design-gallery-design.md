# Design gallery in the main window

Date: 2027-01-02. Status: approved 2027-01-02.

Items marked **(my call)** were not asked for; change any of them.

## Intent

The main window's Design panel is a rough prototype: narrow vertical lists, a large preview, a settings column, and
no way to put a design on anything from there. It becomes a gallery you browse and drag from. Editing a design stays
in the designer window.

## Goals

1. A horizontally scrolling, left-aligned row of large design thumbnails with the name underneath.
2. Designs grouped by type (General, Song Themes, Scripture Themes), each group's heading at its start.
3. A design with more than one layout cycles through them while the mouse is over it, with a progress bar showing
   that the preview is playing.
4. One floating "+" button, bottom right, whose menu chooses the kind of design to create.
5. Drag a design onto the playlist outline or the centre slides view to put it on a song, a scripture reading, a Slide
   Block, a media group or one custom slide in either.
6. The overlay shown while dragging says **Link** or **Apply**, whichever will happen.
7. No undo/redo buttons in the panel.

## Non-goals

- The designer window (`SlideDesignerWindow` / `SlideThemeDesigner`) keeps its layout, vertical list, settings and
  its own undo/redo buttons.
- No new kind of link: Slide Blocks and media groups still get a one-off copy of a layout.
- No unlinking by drag; the existing theme pickers do that.
- No designs on PDF, PowerPoint, Google Slides, online-video, image or video content.
- Choosing a specific layout at drop time. "Apply layout" in the Slide Block editor window still does that; the main
  window has no such menu and does not gain one, and media group editors do not gain it either **(my call)**.
- Reordering designs in the gallery.

## Anti-goals

- A drop that silently does something other than what the overlay said.
- A drop that breaks the existing drags (slides, files, playlist reordering).
- Dragging that changes what is live other than by the theme change itself.

## Media groups

An ordinary media group (a group embedded in the playlist, holding pictures, videos and custom slides) is treated
as a Slide Block, except that it lives in the playlist: a change to it affects that playlist only. Everything below
that says "Slide Block" includes it. Only its custom slides can take a design. PDF, PowerPoint and Google Slides
groups are not included.

## Follow-up after this work

**Editor parity** (not part of this spec): give media group editors the "Apply layout" menu that the Slide Block
editor window has.

## Approaches

| | A. New gallery control (chosen) | B. Rework `SlideThemeDesigner` |
|---|---|---|
| What | A new `DesignGallery` replaces the designer control in the main window; the window keeps the old control | One control with a gallery mode and an editor mode |
| Trade-off | The design menu actions (export, import, duplicate...) must be shared by two controls | Less duplicated list code; two unlike layouts in one control, with undo behaving differently by window |

A was chosen: the two surfaces have little layout in common. Dragging uses Avalonia's drag and drop with an
in-process data format of its own; there was no real alternative.

## Panel

- `DesignerView`'s "Design" tab hosts the gallery. Logo and Captions tabs are unchanged.
- `SlideThemeDesigner`'s `PreviewOnly` mode, the large previews and the settings column leave the main window. The
  now-unused `PreviewOnly` code and its tests are removed or replaced.
- One row, scrolled horizontally; the ordinary vertical mouse wheel scrolls it **(my call)**.
- Each tile: 16:9 thumbnail as tall as the panel allows (with a sensible minimum), name below, trimmed with a
  tooltip **(my call)**. The default-theme star badge and "default (...)" captions stay. Empty groups are hidden.
- Double-click a tile (or Enter) opens the designer window on that design **(my call)**.
- Right-click menu: Open in designer, Export, Duplicate, Remove, Move to, Set as default (the three existing kinds).
- "+" menu: General design, Song design, Scripture design, Import... **(my call for Import, which has no other home
  once the list context menu goes)**. A new design is scrolled into view.

## Hover preview

- Song (Song title, Stanza) and Scripture (First slide, Following slides) designs cycle; General has one layout and
  does not.
- About 1.5 s per layout, looping, with a thin bar along the bottom of the thumbnail filling over each step and the
  layout's name shown on the thumbnail **(my call)**.
- Leaving the tile, or starting a drag, returns to the usual picture and stops all timers.
- Previews are drawn through `ThemePreviewImage` / `ThemeThumbnailCache`, never through slide instances.

## Drag and drop

### What accepts what

| Target | General | Song | Scripture | Effect | Overlay text |
|---|---|---|---|---|---|
| Song item | yes | yes | no | link | Link "X" to song |
| Scripture item | yes | no | yes | link | Link "X" to scripture |
| Slide Block or media group, whole | yes | yes | yes | copy | Apply "X" to N slides |
| One custom slide in either | yes | yes | yes | copy | Apply "X" to slide |
| Anything else | no | no | no | - | no-drop cursor |

- One shared, UI-free rule decides, for a design and a target, whether it is accepted, the effect, the verb, and the
  slides affected. Both views use it.
- "N" counts only the slides that can take a layout (those `SlideThemeApplier.FindBody` finds a box on). N = 0
  refuses the drop.
- The layout applied is `SlideThemeApplier.DefaultKind`: Stanza, Following slides or Slide.
- Dropping on a marked slide applies to all marked slides of that block, like its right-click menu **(my call)**.

### Where to drop

- **Playlist outline:** the whole row of an item is the target. A design drag never shows the insertion line and
  never inserts anything.
- **Centre view, songs and scripture:** anywhere on the item's block (header or slides); the overlay covers the
  whole block.
- **Centre view, Slide Blocks:** the header targets every slide, with the overlay over the whole
  block. A slide thumbnail targets that slide (or the marks), with the overlay on the thumbnail(s). The space
  between thumbnails accepts nothing **(my call)**.

### What a drop changes

- **Link** sets the item's `Design`. A song's theme lives on the library song, so every playlist using the song
  changes, as with the theme picker today.
- **Apply** copies the layout once (`SlideThemeApply` / `SlideThemeApplier`). A Slide Block is shared, so every
  playlist using it changes; a media group changes in this playlist only. The media-library rule for layout pictures and its error message apply as today.
- Every drop is exactly one undo step. Thumbnails update straight away.
- **Live output follows today's behaviour for a theme or slide edit** **(my call)**: a drop adds no new path that
  pushes the live slide. Where the edit happens in place, the projector, NDI and previews keep the old look until the
  operator clicks the slide again.

## Undo

- Gallery actions (add, import, duplicate, remove, move to, set default) are each one step on the playlist's undo
  history (Edit menu / Ctrl+Z in the main window). Loading a playlist clears it, as now, although designs are
  app-wide.
- The designer window keeps its own history and buttons.
- Each change lands in exactly one history, including while a designer window is open.
- Drops go where the same edit goes today: the playlist's history, or the open song editor's or Slide Block
  editor's history when that window is editing the target.

## Constraints

- Follow the CLAUDE.md rules: slide block edits from a playlist go through `SlideBlockEdits` (or the open window's
  history with `ExternalSlideEdit`); undo steps must survive items being rebuilt; non-`Focusable` rules and popup
  traps for flyouts; no slide instances for previews.
- Design drags use their own data format, so existing file, text and slide drop handlers ignore them.

- Applying a layout to a media group from the playlist is new: its undo step goes on the playlist's history and must
  still work after the group has been deleted and restored (see "Items are found again by UUID" in CLAUDE.md).

## Testing

- Unit tests for the accept/verb rule and each undo step (including a designer window open at the same time).
- Headless UI tests for grouping, the "+" menu, hover cycling, and drop targets and overlay text, with screenshots.
- A manual checklist for real drag and drop, which headless tests cannot fully cover.

## Left to the builder

Control structure, overlay styling, drag threshold, auto-scroll while dragging, sharing of the design menu actions.

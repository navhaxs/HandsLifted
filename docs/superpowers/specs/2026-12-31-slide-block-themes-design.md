# Themes as slide layouts: design

2026-12-31. Status: approved; stages 1-3 implemented, the reflow editor (stage 4) still to be designed. Replaces the earlier draft ("theme text box" settings).

## Goal

A theme is made of slide layouts, each as flexible as a free custom slide: background, images and any number of
text boxes. One editor serves themes and custom slides. Songs and scripture render from these layouts, and a theme
can be applied to a slide block. A bulk reflow editor follows and gets its own design doc.

## Decisions

| Question | Decision |
|---|---|
| Theme content | Layouts, each a `CustomSlide`. One theme holds all the layouts of its type. |
| Songs and scripture | Stay linked to their theme: editing it changes them, as today. |
| Slide blocks | Applying a theme copies a layout onto the slides once. No link. |
| Re-apply | Replaces the images and fixed text the theme added before. Your own additions stay. |
| Themes offered for a block | All, grouped by type. |
| Motion video behind blocks | Not in this work. |
| Reflow entry point (later) | The slide block editor window. |

## Layouts

| Theme type | Layouts | Placeholders |
|---|---|---|
| General | Slide | Body |
| Song | Song title | Title, Copyright |
| | Stanza | Body |
| Scripture | First slide | Header, Body |
| | Following slides | Body |

`TextElement` gains `Role`: None (default), Body, Title, Copyright, Header. A text box with a role is a
placeholder: its position and style are used, and its own text is only sample text in the editor. A layout has at
most one box per role. Everything else in a layout (images, fixed text) is drawn as it is, in its z-order, above
or below the placeholders.

### Missing layouts

A General theme can be used by songs and scripture, as today, and a theme's type can be changed. A missing layout
is derived when needed, not saved until edited:

| Needed | Derived from |
|---|---|
| Stanza, Following slides | The Slide layout |
| Song title | Slide layout's background and images, default Title and Copyright boxes |
| First slide | Slide layout, its Body box shortened below a default Header box |
| Slide | Stanza, else Following slides |

Scripture derived from a saved Slide layout keeps 80 px side margins while that layout's Body box is at its
default position; a moved or resized box is used as it is.

A General theme always renders from its Slide layout: Stanza, Following slides, Song title and First slide saved
while it had another type are ignored (and kept). If it has no saved Slide layout, the layout the Slide tab shows
(Stanza, else Following slides) is the source.

Changing type deletes nothing.

## Theme model

`BaseSlideTheme` keeps: id, name, type, background mode (plain or motion), motion video and speed, scripture
maximum shrink. It gains one optional `CustomSlide` per layout kind.

Background colour, image and opacity move to each layout. Font, colour, alignment, line height, shadow and autofit
move to the text boxes.

### Existing themes

A theme loaded without layouts has them built from its old values, so it looks the same:

| Layout | Box (x, y, w, h) | Alignment |
|---|---|---|
| Stanza, Slide (from song or general) | 50, 80, 1820, 920 | theme text alignment, centred vertically |
| Song title: Title | 80, 80, 1760, 920 | theme title alignment, both ways |
| Song title: Copyright | 80, 780, 1760, 240 | theme copyright alignment, bottom |
| Following slides (scripture) | 80, 80, 1760, 920 | theme text alignment, top |
| First slide (scripture) | Header at the top, Body below it | as above |

A General theme gets only the Slide layout. The old values stay in the saved file unchanged, so an older app
version can still open it, but does not see layout edits and drops the layouts if it saves the theme. This is
accepted: all machines are updated together.

The song title keeps its rule that a bottom-aligned title never overlaps the copyright text.

## Rendering

**Custom slides** gain, all off by default: per text box drop shadow (offset, blur, colour) and autofit with a
minimum size ratio; per slide background opacity. The snapshot carries the numeric font weight, not a bold flag.

**Songs and scripture** keep their own spec builders and line drawing, but take geometry and style from the
layout's placeholders, so converted themes render as before. The layout's other elements are added to the render
spec, which needs an image element; this covers projector, stage display, main NDI output and thumbnails. Motion
video, including colour painted over it at partial opacity, works as today.

Autofit follows today's song rule: shrink until the typed lines fit without wrapping; wrap only at the minimum.

**Scripture.** A reading fills the First slide's Body box, then as many Following slides as it needs.

- The header has its own box and style instead of flowing with the text. A long header shrinks to fit rather
  than pushing the body down. This is a visible change from today.
- If the font shrinks to avoid an extra slide, both layouts shrink by the same proportion.
- Verse numbers stay superscript inside the Body text.

**Song lyric splitting** (`ReflowMetrics`) measures against the Stanza Body box.

## Theme designer

The theme list stays. Beside it: a tab per layout of the theme's type, holding the custom slide editor, then a
small panel for theme settings. The preview with sample song or scripture text stays as a toggle.

The editor toolbar gains a role selector (themes and blocks), and shadow, autofit and background opacity controls
(everywhere). "Copy from the other layout" fills a layout from its sibling.

Undo stays one history per theme, covering every layout's elements (`ThemeEditRecorder` takes over what
`CustomSlideEditRecorder` compares).

## Applying a theme to a slide block

An "Apply theme" button in the block editor lists the themes of the open playlist. It uses the Slide layout
(General), Stanza (Song) or Following slides (Scripture) on every slide. Right-clicking a slide offers any other
layout, for example Song title for an opening slide.

- **Body text** is the slide's Body box, or the largest text box if none is marked. It takes the placeholder's
  position and style and keeps its text. With Song title it becomes the Title, and Copyright starts empty. With
  First slide, Header starts empty.
- **Other layout elements** are copied onto the slide and marked as from the theme. A re-apply removes the marked
  ones first.
- **Background** colour, image and opacity are copied.
- Images from outside the media library are copied into it, since block files are shared between playlists.
- Your own text and images, media slides, and slides with no text box are left alone.
- One undo step in the block editor's history. An open slide editor window must not record it as its own edit.

## Order of work

Each stage gets its own plan and is usable on its own.

1. **Custom slides:** roles, shadow, autofit, background opacity, weight.
2. **Themes as layouts:** model, conversion, rendering, designer.
3. **Apply theme** to slide blocks.
4. **Reflow editor** (separate design).

## Testing

- Before stage 2, add golden images of song stanza, song title and scripture from today's themes, including
  alignment and shadow variations. Converted themes must match them; the header change is the one expected
  difference.
- Unit tests: old theme XML converts and round-trips; derived layouts; body box choice; re-apply does not
  duplicate; apply then undo restores every slide; scripture pagination with two box sizes.
- UI tests of the designer and Apply theme, plus a check in the running app with `tools\devtools.ps1`.

## Out of scope

Reflow editor, themes on ordinary media groups, motion video behind blocks, a live theme link for blocks,
extra layouts defined by the user.

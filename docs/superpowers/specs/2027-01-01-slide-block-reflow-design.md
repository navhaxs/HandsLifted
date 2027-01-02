# Reflow editor for slide blocks: design

2027-01-01. Status: approved. Stage 4 of `2026-12-31-slide-block-themes-design.md`.

## Goal

Edit the words of a whole slide block as text, and move the slide breaks, without losing each slide's layout. The
individual slide editor stays available.

## Decisions

| Question | Decision |
|---|---|
| Where | A "Slides / Reflow" switch in the slide block editor window. |
| Text model | One numbered text box per slide, with a live thumbnail beside it. |
| Split | Ctrl+Enter. Enter and blank lines are ordinary text. |
| Main text | The box Apply theme picks: Body, else Title, else the largest unmarked box you added. |
| A split-off slide | A full copy of the source slide. |
| Merge | Asks first only if the removed slide has something of its own. |
| Slides without text | Shown in place as locked rows. |
| Too much text | Flagged, with "Split to fit". Nothing moves by itself. |
| Whole block | One "Fit" command, over matching neighbours only. |
| Row actions | Hide or show, delete, add blank slide below, move up, move down. |
| Saving | The slide changes when you leave its box. |
| Undo | One history for the whole window, including slide editor edits. |

## The view

The switch sits in the window's top bar. The window opens in Slides mode. Reflow replaces the slide editor and the
thumbnail strip; the title, Apply theme, Save, Undo and Redo stay. Switching modes keeps the same slide selected, and
double-clicking a reflow thumbnail opens that slide in Slides mode.

Each row: slide number, the text box, the thumbnail, and the row actions. Hidden slides are dimmed and labelled, and
can be edited. An empty block shows "Add slide".

Rows without a main box (media slides, custom slides with no text) show the thumbnail and what they are. They can be
hidden, shown, deleted and moved. A custom slide also has "Add text", which adds a Body box filling the usual body area
(50, 80, 1820, 920) with no fill.

Up on the first line and Down on the last line move to the neighbouring box.

## Editing

**Typing.** The thumbnail previews the draft. The slide itself is written (saved, shown on the projector if live, one
undo step) when focus leaves the box, and before any split, merge, row action, Apply theme, Fit, undo, redo, Save,
mode switch or window close. While a box holds unwritten typing, Ctrl+Z is the text box's own undo; otherwise it is the
window's history.

**Split (Ctrl+Enter).** Text before the cursor stays. Text after it goes to a new slide directly below: a copy of the
slide (background, every element, hidden flag), with that text in the main box. Line breaks at the cut are trimmed.
The cursor moves to the start of the new box. At the very start or end, one of the two is empty.

**Merge.** Backspace at the start of a box joins it to the row above; Delete at the end joins the row below. The upper
slide survives and the texts are joined with a line break. Nothing merges across a locked row. If the removed slide has
a picture, a text box or a background picture that the survivor lacks, a prompt names it and offers Cancel. The prompt
also warns when only one of the two slides is hidden and words are moving: the joined slide keeps the upper one's flag,
so they stop or start being shown.

**Row actions.** Hide or show sets whether the slide is skipped when presenting. The block is shared, so this applies in
every playlist that uses it. It goes through `GroupSlideEdits.SetHidden`. Delete removes the slide without a prompt (Undo restores it). Add blank slide below is a split with
empty new text. Move up and down swap with the neighbouring row, locked or not.

Each split, merge, row action or "Add text" is one undo step, including any unwritten typing it had to write first as
its own step before it.

## Too much text, and Fit

A row is flagged when the text, drawn as the projector draws it, runs outside its box ("Text doesn't fit"), or autofit
draws it below 75% of its set size ("Shrunk to N%").

**The Fit rule.** Fill a slide as far as its box allows at the set font size, then start another. Break at the best
point that fits, in this order: blank line, sentence end, line end, clause punctuation, between words. Words and
capitals never change.

An existing slide break ranks with a blank line and is measured as one, so that two slides join only if their text fits
with a blank line between them; joined, it is written as a single line break. Several blank lines in a row count as one.
The pass repeats until the breaks stop moving, so that a second Fit finds nothing to do. A slide with no words is a wall
and is never removed.

Autofit boxes need one more thing: autofit shrinks text before wrapping it, so a long typed line would stay small.
For a box with autofit on, Fit also breaks a line wider than the box into several lines (clause punctuation, else
between words). With autofit off, lines wrap by themselves and none are added.

**Split to fit** (on a flagged row) applies the rule to that slide, adding copies of it below.

**Fit** (in the Reflow view's toolbar) applies it to the whole block. It works on each run of adjacent slides that are
the same apart from their main text: same background, elements, box style and hidden flag. The run's text is joined,
re-split, and written back into as many slides as needed, adding copies or removing spares. Locked rows and
differently styled slides (a heading, one with its own picture) are walls. Fit is one undo step and shows how many
slides it changed, or "Everything already fits".

## One undo history

In a slide block window, slide editor edits are recorded on the window's history instead of one history per slide.
Ctrl+Z, the window's buttons and the slide toolbar's buttons all undo the last thing done, in either mode. Undo or
redo selects the slide it changed. The block title and loop setting stay outside undo, as today.

This replaces the Apply theme limitation: applying a theme no longer drops a slide's earlier editor history in this
window. Other editor windows keep one history per slide.

Implementation rules:

- `CustomSlideEditHistories` gives slides of a block window recorders that share the window's `UndoStack`.
- A change made by a window-level step (reflow, Apply theme) goes in `ExternalSlideEdit`. A recorder on a shared stack
  then only refreshes its baseline; it must not clear the stack.
- Two editor steps may merge only if they belong to the same slide.
- Reflow text changes are recorded as slide snapshots, held by slide reference. Adding, removing and moving slides use
  `GroupSlideEdits`, grouped in one transaction with the text change. `Items` is edited in place, never replaced.

## Structure

- A reflow view (control and view model) in Core, given the block's `Items` and the window's stack.
- The split, merge and Fit logic in Core, free of UI, so it can be tested directly. Fit measures with
  `CustomSlideTextLayout`, the same code that draws.
- No change to the block file format, slide models or renderer.

## Order of work

1. One history in the block window. Usable alone.
2. The Reflow view: editing, split, merge, row actions, locked rows.
3. Overflow flags, Split to fit, Fit.

## Testing

- Unit: split and merge keep layout and roles; merge prompt condition; Fit break order, runs and walls, idempotence,
  words unchanged; undo restores every slide exactly.
- History: interleaved slide editor and reflow edits undo in order; edits to two slides never merge; Apply theme then
  undo; delete a slide and undo past an edit of it.
- A slide hidden from Reflow is skipped in a playlist that shows the block; undo shows it again.
- UI (headless): mode switch, typing commits on leaving the box, Ctrl+Enter, Backspace merge, flagged row.
- Check in the running app with `tools\devtools.ps1`.

## Out of scope

Reflow for ordinary media groups, editing boxes other than the main one, rich text within a box, drag to reorder in the
Reflow view, a hide control in Slides mode, fixed 2/3/4-line splitting, automatic overflow onto new slides.

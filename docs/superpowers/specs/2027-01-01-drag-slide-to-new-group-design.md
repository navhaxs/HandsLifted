# Drag a slide out into its own new group

## Intent
In the playlist slides view, dragging a slide out of its media group onto a playlist position makes it a new group there.

## Behaviour
- Drop targets: a gap in the playlist outline, or any "+" add-item button in the slides view. No indicator for a drag that cannot make a group (song slide, slide block).
- Result: a new `MediaGroupItem` at that position holding the dragged slide(s), as one undo step.
- Marked slides dragged together all go into the one new group, order kept.
- Title: a single media slide uses its file name, extension included (as a dropped file does); otherwise "New media group".
- The live slide stays live in the new group.
- A source group left with no slides is **removed** in the same undo step (changed after trying it; group-to-group moves do the same).
- Sources: the same groups slides can already be dragged between. Slide blocks stay excluded.
- A PDF / PowerPoint / Google Slides source gets the slide back on its next sync (if it was emptied and removed, there is nothing left to sync).

## Non-goals
Song or scripture slides; dragging whole items; copying instead of moving.

## Approaches
1. **Chosen:** insert an empty group, then run the existing group-to-group move, in one transaction. Reuses live-slide follow and undo handling.
2. A separate extraction path: duplicates that handling.

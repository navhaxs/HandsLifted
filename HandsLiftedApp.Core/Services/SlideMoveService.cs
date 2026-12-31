using System;
using System.IO;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using System.Linq;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Services
{
    /// <summary>
    /// Moves one or several slides, as one block, within a media group, from one media group to another, or into a
    /// new group (the drag and drop of the slide thumbnails). One call is one undo step. UI thread only.
    /// </summary>
    public static class SlideMoveService
    {
        private const string Description = "Move Slide(s)";
        private const string ExtractDescription = "Move to New Group";

        /// <summary>
        /// True if slides of this item can be moved out into a new group: a media group other than a slide block.
        /// </summary>
        public static bool CanExtract(PlaylistInstance playlist, Guid sourceItemUUID) =>
            playlist.Items.FirstOrDefault(item => item.UUID == sourceItemUUID)
                is MediaGroupItem and IItemInstance and not SlideBlockItemInstance;

        /// <summary>
        /// Returns true if slides were moved (the marks are then cleared). Returns false, changing nothing, for an
        /// unknown or non-media-group source/destination, no or out-of-range indices, or a move that would leave the
        /// order unchanged. With <see cref="MoveSlideCommand.DestItemInsertIndex"/> set there is no destination group
        /// to check: the slides go into a new one.
        /// </summary>
        public static bool Execute(PlaylistInstance playlist, MoveSlideCommand command)
        {
            if (command.DestItemInsertIndex is { } insertIndex)
                return ExtractToNewGroup(playlist, command, insertIndex);

            // rules: source and dest items must both be MEDIA GROUP ITEMs
            var sourceItem = playlist.Items.FirstOrDefault(item => item.UUID == command.SourceItemUUID);
            var destItem = playlist.Items.FirstOrDefault(item => item.UUID == command.DestItemUUID);

            if (sourceItem is not (MediaGroupItem sourceGroup and IItemInstance sourceInstance) ||
                destItem is not (MediaGroupItem destGroup and IItemInstance destInstance))
                return false;

            // A slide block's slides are shared by every playlist using it and its edits have no playlist history:
            // moving slides in, out or around happens in the block editor window, never by dragging in a playlist.
            if (sourceGroup is SlideBlockItemInstance || destGroup is SlideBlockItemInstance)
                return false;

            var indices = SourceIndices(command);
            if (indices.Any(i => i < 0 || i >= sourceGroup.Items.Count))
                return false;

            var moved = sourceInstance == destInstance
                ? MoveWithinGroup(sourceGroup, indices, command.DestSlideIndex)
                : MoveBetweenGroups(playlist, sourceGroup, destGroup, indices, command.DestSlideIndex);

            if (moved) SlideMarks.Instance.Clear();
            return moved;
        }

        private static int[] SourceIndices(MoveSlideCommand command) =>
            (command.SourceSlideIndices is { Count: > 0 }
                ? command.SourceSlideIndices
                : new[] { command.SourceSlideIndex })
            .Distinct().OrderBy(i => i).ToArray();

        private static bool ExtractToNewGroup(PlaylistInstance playlist, MoveSlideCommand command, int insertIndex)
        {
            if (!CanExtract(playlist, command.SourceItemUUID)) return false;

            var sourceItem = playlist.Items.First(item => item.UUID == command.SourceItemUUID);
            var sourceGroup = (MediaGroupItem)sourceItem;
            var indices = SourceIndices(command);
            if (indices.Any(i => i < 0 || i >= sourceGroup.Items.Count))
                return false;

            var newGroup = new MediaGroupItemInstance(playlist) { Title = NewGroupTitle(sourceGroup, indices) };

            // one undo step: add the empty group + move the slides into it
            using (playlist.UndoStack.BeginTransaction(ExtractDescription))
            {
                playlist.UndoStack.Execute(new InsertPlaylistItemAction(playlist, newGroup,
                    Math.Clamp(insertIndex, 0, playlist.Items.Count), ExtractDescription));
                MoveBetweenGroups(playlist, sourceGroup, newGroup, indices, 0);
            }

            SlideMarks.Instance.Clear();
            return true;
        }

        private static string NewGroupTitle(MediaGroupItem source, int[] indices) =>
            indices.Length == 1 &&
            source.Items[indices[0]] is MediaGroupItem.MediaItem { SourceMediaFilePath: { Length: > 0 } path }
                ? Path.GetFileName(path)
                : "New media group";

        private static bool MoveWithinGroup(MediaGroupItem group, int[] indices, int gap)
        {
            // GroupSlideEdits rebuilds the slides and restores the selected slide by reference - re-ordering slides
            // must not affect the selected slide. Works without a flicker because
            // MediaGroupItemInstance.GenerateSlides() reuses existing Slide instances (by GroupItem identity) and
            // updates Slides in place (Move/Insert/Remove) instead of replacing the collection.
            return GroupSlideEdits.MoveRange(group, indices, gap, Description);
        }

        private static bool MoveBetweenGroups(PlaylistInstance playlist, MediaGroupItem sourceGroup,
            MediaGroupItem destGroup, int[] indices, int gap)
        {
            gap = Math.Clamp(gap, 0, destGroup.Items.Count);
            var itemsToMove = indices.Select(i => sourceGroup.Items[i]).ToList();

            // one undo step: insert into the destination, follow the live slide, remove from the source, and drop
            // the source if that emptied it
            using (GroupSlideEdits.BeginTransaction(destGroup, Description))
            {
                GroupSlideEdits.InsertRange(destGroup, gap, itemsToMove, Description);

                // Between the two on purpose: going forward, the live slide is followed into the destination before
                // the source loses it, and on undo it is followed back after the source has regained it and before
                // the destination loses it. Either way the projector never shows a blank or another slide.
                playlist.UndoStack.Execute(new FollowMovedSlidesAction(playlist, sourceGroup.UUID, destGroup.UUID,
                    indices, gap));

                // the groups' other selections are kept by the slide edits themselves
                GroupSlideEdits.RemoveRange(sourceGroup, indices, Description);

                if (sourceGroup.Items.Count == 0)
                    playlist.UndoStack.Execute(new RemovePlaylistItemAction(playlist, sourceGroup, Description,
                        importOnRestore: false));
            }

            return true;
        }

        /// <summary>
        /// Keeps the selection with slides that move from one group to another: if the live slide is one of them,
        /// the group they go to (or, on undo, come back to) becomes the selected item, on that slide. Groups are
        /// found by UUID, as undo may have rebuilt them.
        /// </summary>
        private sealed class FollowMovedSlidesAction : IUndoableAction
        {
            private readonly PlaylistInstance _playlist;
            private readonly Guid _sourceId;
            private readonly Guid _destId;
            private readonly int[] _indices;
            private readonly int _gap;

            public FollowMovedSlidesAction(PlaylistInstance playlist, Guid sourceId, Guid destId, int[] indices,
                int gap)
            {
                _playlist = playlist;
                _sourceId = sourceId;
                _destId = destId;
                _indices = indices;
                _gap = gap;
            }

            public string Description => SlideMoveService.Description;

            public void Do()
            {
                var source = Find(_sourceId);
                var rank = Array.IndexOf(_indices, source.SelectedSlideIndex);
                if (rank < 0) return; // the source's selected slide stays where it is

                if (ReferenceEquals(_playlist.SelectedItem, source))
                    Follow(source, Find(_destId), _gap + rank);
                source.SelectedSlideIndex = -1; // that slide is no longer in this group
            }

            public void Undo()
            {
                var dest = Find(_destId);
                var rank = dest.SelectedSlideIndex - _gap;
                if (!ReferenceEquals(_playlist.SelectedItem, dest) || rank < 0 || rank >= _indices.Length) return;

                Follow(dest, Find(_sourceId), _indices[rank]);
                dest.SelectedSlideIndex = -1;
            }

            private void Follow(IItemInstance from, IItemInstance to, int slide)
            {
                // the slide first, so the item goes live already on it
                to.SelectedSlideIndex = Math.Min(slide, to.Slides.Count - 1);
                _playlist.SelectedItemIndex = _playlist.Items.IndexOf((Item)to);

                // as navigating does: a slide held across a Sync is released, or it would resurface later
                if (to is ISlideHoldable target) target.HeldSlide = null;
                if (from is ISlideHoldable left) left.HeldSlide = null;
            }

            private IItemInstance Find(Guid id) =>
                _playlist.Items.FirstOrDefault(i => i.UUID == id) as IItemInstance
                ?? throw new InvalidOperationException($"Group {id} is no longer in the playlist");
        }
    }
}

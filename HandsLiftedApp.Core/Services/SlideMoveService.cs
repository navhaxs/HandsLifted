using System;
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
    /// Moves one or several slides, as one block, within a media group or from one media group to another (the drag
    /// and drop of the slide thumbnails). One call is one undo step. UI thread only.
    /// </summary>
    public static class SlideMoveService
    {
        private const string Description = "Move Slide(s)";

        /// <summary>
        /// Returns true if slides were moved (the marks are then cleared). Returns false, changing nothing, for an
        /// unknown or non-media-group source/destination, no or out-of-range indices, or a move that would leave the
        /// order unchanged.
        /// </summary>
        public static bool Execute(PlaylistInstance playlist, MoveSlideCommand command)
        {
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

            var indices = (command.SourceSlideIndices is { Count: > 0 }
                    ? command.SourceSlideIndices
                    : new[] { command.SourceSlideIndex })
                .Distinct().OrderBy(i => i).ToArray();
            if (indices.Any(i => i < 0 || i >= sourceGroup.Items.Count))
                return false;

            var moved = sourceInstance == destInstance
                ? MoveWithinGroup(sourceGroup, indices, command.DestSlideIndex)
                : MoveBetweenGroups(playlist, sourceGroup, sourceInstance, destGroup, destInstance, indices,
                    command.DestSlideIndex);

            if (moved) SlideMarks.Instance.Clear();
            return moved;
        }

        private static bool MoveWithinGroup(MediaGroupItem group, int[] indices, int gap)
        {
            // GroupSlideEdits rebuilds the slides and restores the selected slide by reference - re-ordering slides
            // must not affect the selected slide. Works without a flicker because
            // MediaGroupItemInstance.GenerateSlides() reuses existing Slide instances (by GroupItem identity) and
            // updates Slides in place (Move/Insert/Remove) instead of replacing the collection.
            return GroupSlideEdits.MoveRange(group, indices, gap, Description);
        }

        private static bool MoveBetweenGroups(PlaylistInstance playlist, MediaGroupItem sourceGroup,
            IItemInstance sourceInstance, MediaGroupItem destGroup, IItemInstance destInstance, int[] indices,
            int gap)
        {
            gap = Math.Clamp(gap, 0, destGroup.Items.Count);
            var itemsToMove = indices.Select(i => sourceGroup.Items[i]).ToList();

            var activeSourceIndex = sourceInstance.SelectedSlideIndex;
            bool isMovingActiveSlide = playlist.SelectedItem == sourceGroup && indices.Contains(activeSourceIndex);
            var activeRank = Array.IndexOf(indices, activeSourceIndex);
            var sourcePreviousSelectedSlide = sourceInstance.Slides.ElementAtOrDefault(activeSourceIndex);
            var destPreviousSelectedSlide = destInstance.Slides.ElementAtOrDefault(destInstance.SelectedSlideIndex);

            // one undo step: insert into the destination + remove from the source
            using (GroupSlideEdits.BeginTransaction(destGroup, Description))
            {
                GroupSlideEdits.InsertRange(destGroup, gap, itemsToMove, Description);

                if (isMovingActiveSlide)
                {
                    // Follow the live slide into the destination BEFORE the source loses it: while the source is
                    // the selected item, any change of its active slide goes straight to the projector (the
                    // main-thread scheduler runs inline), so removing first would flash a blank - or whichever
                    // slide slid into the old index - before the moved slide went live again.
                    destInstance.SelectedSlideIndex = Math.Min(gap + activeRank, destInstance.Slides.Count - 1);
                    playlist.SelectedItemIndex = destGroup.Index;
                }

                GroupSlideEdits.RemoveRange(sourceGroup, indices, Description);
            }

            if (sourcePreviousSelectedSlide != null)
            {
                // recalculate selectedSlideIndex (may become -1)
                sourceInstance.SelectedSlideIndex = sourceInstance.Slides.IndexOf(sourcePreviousSelectedSlide);
            }

            if (destPreviousSelectedSlide != null && !isMovingActiveSlide)
            {
                // recalculate selectedSlideIndex
                destInstance.SelectedSlideIndex = destInstance.Slides.IndexOf(destPreviousSelectedSlide);
            }

            return true;
        }
    }
}

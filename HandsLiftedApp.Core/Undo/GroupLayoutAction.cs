using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// A layout applied to slides of a media group, from the playlist. Deleting the group and undoing that rebuilds
    /// it with new slide objects, so the group is found again by UUID and its slides by position.
    /// </summary>
    internal sealed class GroupLayoutAction : IUndoableAction, IPositionalAction
    {
        private sealed class Change
        {
            public int Index;
            public SlideSnapshot Before = null!;
            public SlideSnapshot After = null!;
        }

        private readonly PlaylistInstance _playlist;
        private readonly Guid _itemId;
        private readonly List<Change> _changes;

        private GroupLayoutAction(PlaylistInstance playlist, Guid itemId, List<Change> changes)
        {
            _playlist = playlist;
            _itemId = itemId;
            _changes = changes;
        }

        public string Description => "Apply Theme";

        public bool AddressesItem(Guid itemId) => itemId == _itemId;

        /// <summary>
        /// Applies <paramref name="edit"/> to each of <paramref name="slides"/> it would change; null if there are
        /// none. The edit is tried on a copy first (as in <see cref="SlideEditsAction.Run"/>), so it must be
        /// repeatable. The returned step has already been applied: record it.
        /// </summary>
        public static GroupLayoutAction? Run(PlaylistInstance playlist, MediaGroupItemInstance group,
            IReadOnlyList<CustomSlide> slides, Action<CustomSlide> edit)
        {
            var changes = new List<Change>();
            for (var i = 0; i < group.Items.Count; i++)
            {
                if (group.Items[i] is not MediaGroupItem.SlideItem { SlideData: var slide } ||
                    !slides.Contains(slide)) continue;

                var before = SlideSnapshot.Of(slide);
                var copy = new CustomSlide();
                before.WriteTo(copy);
                edit(copy);
                if (before.Equals(SlideSnapshot.Of(copy))) continue;

                using (ExternalSlideEdit.Begin(slide)) edit(slide);
                changes.Add(new Change { Index = i, Before = before, After = SlideSnapshot.Of(slide) });
            }

            if (changes.Count == 0) return null;

            group.NotifySlideContentChanged();
            return new GroupLayoutAction(playlist, group.UUID, changes);
        }

        // Each direction remembers what it replaces, so later edits in a slide editor come back with the other one.
        public void Do()
        {
            var group = Group();
            foreach (var c in _changes)
            {
                var slide = SlideAt(group, c.Index);
                c.Before = SlideSnapshot.Of(slide);
                Write(slide, c.After);
            }

            group.NotifySlideContentChanged();
        }

        public void Undo()
        {
            var group = Group();
            foreach (var c in _changes)
            {
                var slide = SlideAt(group, c.Index);
                c.After = SlideSnapshot.Of(slide);
                Write(slide, c.Before);
            }

            group.NotifySlideContentChanged();
        }

        private MediaGroupItemInstance Group() =>
            _playlist.Items.FirstOrDefault(i => i.UUID == _itemId) as MediaGroupItemInstance
            ?? throw new InvalidOperationException($"Item {_itemId} is no longer in the playlist");

        private static CustomSlide SlideAt(MediaGroupItemInstance group, int index) =>
            index < group.Items.Count && group.Items[index] is MediaGroupItem.SlideItem item
                ? item.SlideData
                : throw new InvalidOperationException($"No slide at {index} of group {group.UUID}");

        private static void Write(CustomSlide slide, SlideSnapshot state)
        {
            using (ExternalSlideEdit.Begin(slide)) state.WriteTo(slide);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// A layout applied to slides from the playlist, as a step of the playlist's history. Slide editors have histories
    /// of their own, so the slides may have been edited since: a slide is only written while it still is as this step
    /// left it (or, for a redo, found it). An edited slide is left as it is.
    /// </summary>
    internal abstract class LayoutApplyAction : IUndoableAction
    {
        protected sealed class Change
        {
            public int Index; // in the group's Items
            public CustomSlide Slide = null!;
            public SlideSnapshot Before = null!;
            public SlideSnapshot After = null!;
        }

        protected readonly List<Change> Changes;

        protected LayoutApplyAction(List<Change> changes) => Changes = changes;

        public string Description => "Apply Theme";

        public void Do() => Write(redo: true);

        public void Undo() => Write(redo: false);

        protected abstract void Write(bool redo);

        /// <summary>
        /// Applies <paramref name="edit"/> to each of <paramref name="slides"/> it would change. The edit is tried on a
        /// copy first (as in <see cref="SlideEditsAction.Run"/>), so it must be repeatable.
        /// </summary>
        protected static List<Change> Apply(IEnumerable<MediaGroupItem.GroupItem> items,
            IReadOnlyList<CustomSlide> slides, Action<CustomSlide> edit)
        {
            var changes = new List<Change>();
            var index = -1;
            foreach (var item in items)
            {
                index++;
                if (item is not MediaGroupItem.SlideItem { SlideData: var slide } || !slides.Contains(slide)) continue;

                var before = SlideSnapshot.Of(slide);
                var copy = new CustomSlide();
                before.WriteTo(copy);
                edit(copy);
                if (before.Equals(SlideSnapshot.Of(copy))) continue;

                using (ExternalSlideEdit.Begin(slide)) edit(slide);
                changes.Add(new Change
                    { Index = index, Slide = slide, Before = before, After = SlideSnapshot.Of(slide) });
            }

            return changes;
        }

        /// <returns>False, writing nothing, if the slide has been edited since.</returns>
        protected static bool TryWrite(CustomSlide slide, Change change, bool redo)
        {
            var expected = redo ? change.Before : change.After;
            if (!Comparable(SlideSnapshot.Of(slide)).Equals(Comparable(expected))) return false;

            using (ExternalSlideEdit.Begin(slide)) (redo ? change.After : change.Before).WriteTo(slide);
            return true;
        }

        // A slide that has been through XML (a deleted group brought back) can come back with other line ends.
        private static SlideSnapshot Comparable(SlideSnapshot state)
        {
            var copy = new CustomSlide();
            state.WriteTo(copy);
            foreach (var text in copy.SlideElements.OfType<TextElement>())
                text.Text = text.Text.ReplaceLineEndings("\n");
            return SlideSnapshot.Of(copy);
        }
    }

    /// <summary>
    /// Slides of a media group. Deleting the group and undoing that rebuilds it with new slide objects, so the group is
    /// found again by UUID and its slides by position.
    /// </summary>
    internal sealed class GroupLayoutAction : LayoutApplyAction, IPositionalAction
    {
        private readonly PlaylistInstance _playlist;
        private readonly Guid _itemId;

        private GroupLayoutAction(PlaylistInstance playlist, Guid itemId, List<Change> changes) : base(changes)
        {
            _playlist = playlist;
            _itemId = itemId;
        }

        public bool AddressesItem(Guid itemId) => itemId == _itemId;

        /// <summary>Null if nothing would change. The returned step has already been applied: record it.</summary>
        public static GroupLayoutAction? Run(PlaylistInstance playlist, MediaGroupItemInstance group,
            IReadOnlyList<CustomSlide> slides, Action<CustomSlide> edit)
        {
            CustomSlideEditHistories.CommitInlineEdits(slides); // first, so what was being typed is kept
            var changes = Apply(group.Items, slides, edit);
            if (changes.Count == 0) return null;

            group.NotifySlideContentChanged();
            return new GroupLayoutAction(playlist, group.UUID, changes);
        }

        protected override void Write(bool redo)
        {
            var group = _playlist.Items.FirstOrDefault(i => i.UUID == _itemId) as MediaGroupItemInstance
                        ?? throw new InvalidOperationException($"Item {_itemId} is no longer in the playlist");

            var targets = Changes
                .Where(c => c.Index < group.Items.Count && group.Items[c.Index] is MediaGroupItem.SlideItem)
                .Select(c => (Change: c, Slide: ((MediaGroupItem.SlideItem)group.Items[c.Index]).SlideData))
                .ToList();
            CustomSlideEditHistories.CommitInlineEdits(targets.Select(t => t.Slide).ToList());

            var written = false;
            foreach (var (change, slide) in targets) written |= TryWrite(slide, change, redo);
            if (written) group.NotifySlideContentChanged();
        }
    }

    /// <summary>
    /// Slides of a library slide block. The block and its editor window are looked up when the step runs, and slides
    /// are found by object, as the block can be edited elsewhere in between.
    /// </summary>
    internal sealed class BlockLayoutAction : LayoutApplyAction
    {
        private readonly Guid _blockId;

        private BlockLayoutAction(Guid blockId, List<Change> changes) : base(changes) => _blockId = blockId;

        /// <summary>Null if nothing would change. The returned step has already been applied: record it.</summary>
        public static BlockLayoutAction? Run(SlideBlockItemInstance item, IReadOnlyList<CustomSlide> slides,
            Action<CustomSlide> edit)
        {
            var changes = Apply(item.Items, slides, edit);
            return changes.Count == 0 ? null : new BlockLayoutAction(item.SlideBlockId, changes);
        }

        protected override void Write(bool redo)
        {
            // a block that has since been deleted is left alone
            if (Globals.Instance.SlideBlockIndex.Resolve(_blockId) is not { } block) return;

            var window = SlideBlockEditorWindow.Find(_blockId);
            window?.CommitTyping(); // first, so what was being typed is kept

            var current = block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToHashSet();
            var written = Changes.Where(c => current.Contains(c.Slide) && TryWrite(c.Slide, c, redo))
                .Select(c => c.Slide).ToList();

            if (written.Count > 0) window?.OnSlidesRewritten(written);
        }
    }
}

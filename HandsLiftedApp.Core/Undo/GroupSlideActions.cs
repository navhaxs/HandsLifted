using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// Entry points for editing the slides (<see cref="MediaGroupItem.GroupItem"/>s) inside a media group.
    ///
    /// If the group is a live item of a playlist, each edit goes through that playlist's undo stack. Otherwise
    /// (e.g. the standalone slide editor, which has no playlist) the edit is simply applied, with no history.
    ///
    /// Edits are located by <em>index</em>, and the group by the playlist item's UUID. That is safe because the
    /// history is linear: when an action is undone or redone, the group is in exactly the state right after that
    /// action ran. It also means the actions keep working after the whole group has been deleted and brought back
    /// by undo (which rebuilds the group instance - and its slide objects - from a snapshot, keeping its UUID).
    /// </summary>
    /// <summary>
    /// A group edited in a window that owns its own history (the slide block editor): slide edits go to this
    /// stack instead of a playlist's.
    /// </summary>
    public interface IUndoScope
    {
        UndoStack UndoStack { get; }
    }

    public static class GroupSlideEdits
    {
        /// <summary>The playlist this group is currently an item of, or null if it isn't in one.</summary>
        public static PlaylistInstance? PlaylistOf(MediaGroupItem group)
        {
            // A slide block's slides live in a shared library file: an edit is applied straight to it (and saved
            // there), never as a position-based step in this playlist's history.
            if (group is SlideBlockItemInstance) return null;

            var playlist = (group as IItemInstance)?.ParentPlaylist;
            return playlist != null && playlist.Items.Contains(group) ? playlist : null;
        }

        /// <summary>
        /// The undo stack edits of this group are recorded on: the group's own when it is an <see cref="IUndoScope"/>
        /// (the slide block editor window), else its playlist's, else none (the edit is just applied).
        /// </summary>
        public static UndoStack? UndoStackOf(MediaGroupItem group) =>
            (group as IUndoScope)?.UndoStack ?? PlaylistOf(group)?.UndoStack;

        /// <summary>Groups several slide edits into one undo step. A no-op for a group with no undo stack.</summary>
        public static IDisposable BeginTransaction(MediaGroupItem group, string description) =>
            UndoStackOf(group)?.BeginTransaction(description) ?? NoopScope.Instance;

        /// <param name="regenerate">
        /// Whether the group's generated slides are rebuilt straight away. The editor windows pass false, as they
        /// rebuild on "Apply". Undo and redo always rebuild (except <see cref="SetHidden"/>, see there).
        /// </param>
        public static void Insert(MediaGroupItem group, int index, MediaGroupItem.GroupItem item,
            string description = "Add Slide", bool regenerate = true) =>
            Run(group, new InsertGroupSlideAction(group, index, item, description, regenerate));

        public static void RemoveAt(MediaGroupItem group, int index, string description = "Delete Slide",
            bool regenerate = true) =>
            Run(group, new RemoveGroupSlideAction(group, index, description, regenerate));

        public static void Move(MediaGroupItem group, int fromIndex, int toIndex, string description = "Move Slide",
            bool regenerate = true)
        {
            if (fromIndex == toIndex) return;
            Run(group, new MoveGroupSlideAction(group, fromIndex, toIndex, description, regenerate));
        }

        /// <summary>Deletes several slides as one undo step. Indices are in the group's current order.</summary>
        public static void RemoveRange(MediaGroupItem group, IReadOnlyList<int> indices,
            string description = "Delete Slides", bool regenerate = true)
        {
            var sorted = SortedDistinct(group, indices);
            if (sorted.Length == 0) return;
            Run(group, new RemoveGroupSlidesAction(group, sorted, description, regenerate));
        }

        /// <summary>Inserts several slides as one contiguous block, as one undo step.</summary>
        public static void InsertRange(MediaGroupItem group, int index, IReadOnlyList<MediaGroupItem.GroupItem> items,
            string description = "Add Slides", bool regenerate = true)
        {
            if (items.Count == 0) return;
            Run(group, new InsertGroupSlidesAction(group, index, items, description, regenerate));
        }

        /// <summary>
        /// Moves the slides at <paramref name="fromIndices"/> as one block, keeping their relative order, to the
        /// insertion point <paramref name="gap"/> (0..count, in the original index space), as one undo step.
        /// Returns false, recording nothing, if that would leave the order unchanged.
        /// </summary>
        public static bool MoveRange(MediaGroupItem group, IReadOnlyList<int> fromIndices, int gap,
            string description = "Move Slides", bool regenerate = true)
        {
            var sorted = SortedDistinct(group, fromIndices);
            if (sorted.Length == 0) return false;
            gap = Math.Clamp(gap, 0, group.Items.Count);
            var action = new MoveGroupSlidesAction(group, sorted, gap, description, regenerate);
            if (action.IsIdentity) return false;
            Run(group, action);
            return true;
        }

        /// <summary>
        /// Hides or unhides the slides at <paramref name="indices"/> as one undo step. Records nothing if every one of
        /// them is already in the requested state. Never navigates or changes the selected slide.
        ///
        /// Only flips flags: the existing slide objects are updated in place, so the live slide is never rebuilt (for a
        /// PDF / PowerPoint / Google Slides / online-video group a rebuild makes new slide objects, which the projector
        /// would re-show and a playing video would restart). Undo and redo do the same. Only when the group's slides
        /// don't map one-to-one onto its items are the slides rebuilt instead, whatever <paramref name="regenerate"/>
        /// says; true forces a rebuild anyway.
        /// </summary>
        public static void SetHidden(MediaGroupItem group, IReadOnlyList<int> indices, bool hidden,
            string? description = null, bool regenerate = false)
        {
            var sorted = SortedDistinct(group, indices);
            if (sorted.Length == 0) return;
            if (sorted.All(i => group.Items[i].IsHidden == hidden)) return;

            description ??= (hidden ? "Hide Slide" : "Unhide Slide") + (sorted.Length > 1 ? "s" : "");
            Run(group, new SetGroupSlidesHiddenAction(group, sorted, hidden, description, regenerate));
        }

        private static int[] SortedDistinct(MediaGroupItem group, IReadOnlyList<int> indices)
        {
            var sorted = indices.Distinct().OrderBy(i => i).ToArray();
            foreach (var i in sorted)
                if (i < 0 || i >= group.Items.Count)
                    throw new InvalidOperationException($"No slide at index {i} (group has {group.Items.Count})");
            return sorted;
        }

        public static void SetMediaPath(MediaGroupItem group, int index, string? newPath,
            string description = "Change Media", bool regenerate = true) =>
            Run(group, new SetGroupSlideMediaPathAction(group, index, newPath, description, regenerate));

        private static void Run(MediaGroupItem group, IUndoableAction action)
        {
            var stack = UndoStackOf(group);
            if (stack != null) stack.Execute(action);
            else action.Do();
        }

        private sealed class NoopScope : IDisposable
        {
            public static readonly NoopScope Instance = new();
            public void Dispose() { }
        }
    }

    internal abstract class GroupSlideAction : IUndoableAction, IPositionalAction
    {
        private readonly Guid _groupId;

        // these steps say "slide N of the group": see UndoStack.DiscardStepsFor
        public bool AddressesItem(Guid itemId) => _groupId == itemId;
        private readonly MediaGroupItem _fallbackGroup;
        private readonly PlaylistInstance? _playlist;
        private readonly bool _regenerateOnFirstDo;
        private bool _hasRun;

        protected GroupSlideAction(MediaGroupItem group, string description, bool regenerate)
        {
            _groupId = group.UUID;
            _fallbackGroup = group;
            _playlist = GroupSlideEdits.PlaylistOf(group);
            _regenerateOnFirstDo = regenerate;
            Description = description;
        }

        public string Description { get; }

        public void Do()
        {
            var group = Resolve();
            // redo rebuilds unless the action says it needn't
            var regenerate = _hasRun ? RegenerateOnUndoRedo(group) : _regenerateOnFirstDo;
            _hasRun = true;
            Apply(group, () => DoCore(group), regenerate);
            AfterDo(group);
        }

        public void Undo()
        {
            var group = Resolve();
            Apply(group, () => UndoCore(group), RegenerateOnUndoRedo(group));
            AfterUndo(group);
        }

        /// <summary>
        /// Whether undo and redo rebuild the group's generated slides (and so restore the selection). True for every
        /// edit that changes which slides there are; an action that keeps the existing slide objects up to date itself
        /// can return false, so undo/redo don't replace the live slide.
        /// </summary>
        protected virtual bool RegenerateOnUndoRedo(MediaGroupItem group) => true;

        protected abstract void DoCore(MediaGroupItem group);
        protected abstract void UndoCore(MediaGroupItem group);
        protected virtual void AfterDo(MediaGroupItem group) { }
        protected virtual void AfterUndo(MediaGroupItem group) { }

        /// <summary>The live group: looked up in the playlist (it may have been rebuilt since), else the original.</summary>
        private MediaGroupItem Resolve()
        {
            if (_playlist == null) return _fallbackGroup; // not part of a playlist: nothing to look up

            return _playlist.Items.FirstOrDefault(i => i.UUID == _groupId) as MediaGroupItem
                   ?? throw new InvalidOperationException($"Group {_groupId} is no longer in the playlist");
        }

        protected static MediaGroupItem.GroupItem ItemAt(MediaGroupItem group, int index)
        {
            if (index < 0 || index >= group.Items.Count)
                throw new InvalidOperationException($"No slide at index {index} (group has {group.Items.Count})");
            return group.Items[index];
        }

        protected static IItemInstance? InstanceOf(MediaGroupItem group) => group as IItemInstance;

        /// <summary>
        /// Runs <paramref name="edit"/> and rebuilds the generated slides, keeping the group's selected slide
        /// selected (by reference - an index would drift as slides come and go).
        ///
        /// Groups that build NEW slide objects on every GenerateSlides() (PDF, PowerPoint, Google Slides, online
        /// video) can't be found again by reference, so for those the selected slide is followed through the
        /// <see cref="MediaGroupItem.GroupItem"/> behind it. If that item itself was removed, the index is kept, unless
        /// the slide that moved into it is hidden (then the nearest visible slide, see
        /// <see cref="SlideVisibility.MoveSelectionOffHiddenSlide"/>).
        /// </summary>
        private static void Apply(MediaGroupItem group, Action edit, bool regenerate)
        {
            var instance = InstanceOf(group);
            var previouslySelected = instance?.Slides.ElementAtOrDefault(instance.SelectedSlideIndex);
            var previouslySelectedItem = regenerate && instance != null && previouslySelected != null
                ? SelectedGroupItem(group, instance)
                : null;

            // PDF / PowerPoint / Google Slides groups make new slide objects when rebuilt, and for a moment the old
            // index points at another page (or past the end). If this is the live item, hold its slide meanwhile.
            var held = regenerate && previouslySelected != null && instance is ISlideHoldable { HeldSlide: null } h &&
                       ReferenceEquals(instance.ParentPlaylist?.SelectedItem, instance)
                ? h
                : null;
            if (held != null) held.HeldSlide = instance!.ActiveSlide;

            try
            {
                edit();

                if (!regenerate) return;
                Regenerate(group);

                if (instance != null && previouslySelected != null)
                {
                    var index = instance.Slides.IndexOf(previouslySelected);
                    if (index < 0 && previouslySelectedItem != null)
                        index = group.Items.IndexOf(previouslySelectedItem);
                    if (index >= 0) instance.SelectedSlideIndex = index;
                    // the selected slide itself was removed: the index is kept, but never onto a hidden slide
                    else SlideVisibility.MoveSelectionOffHiddenSlide(instance);
                }
            }
            finally
            {
                if (held != null) held.HeldSlide = null;
            }
        }

        /// <summary>
        /// The group item behind the selected slide, for groups whose slides are regenerated as new objects and map
        /// one-to-one onto <see cref="MediaGroupItem.Items"/>. Null for <see cref="MediaGroupItemInstance"/>, which
        /// reuses its slide instances (and so is found by reference), or when the mapping isn't one-to-one.
        /// </summary>
        private static MediaGroupItem.GroupItem? SelectedGroupItem(MediaGroupItem group, IItemInstance instance)
        {
            if (group is MediaGroupItemInstance) return null;
            var index = instance.SelectedSlideIndex;
            if (instance.Slides.Count != group.Items.Count || index < 0 || index >= group.Items.Count) return null;
            return group.Items[index];
        }

        internal static void Regenerate(MediaGroupItem group)
        {
            switch (group)
            {
                case MediaGroupItemInstance m: m.GenerateSlides(); break;
                case PowerPointPresentationItemInstance p: p.GenerateSlides(); break;
                case PDFSlidesGroupItemInstance d: d.GenerateSlides(); break;
                case GoogleSlidesGroupItemInstance g: g.GenerateSlides(); break;
            }
        }
    }

    /// <summary>Adds a slide to a group at an index (add, duplicate, files dropped in, move into this group).</summary>
    internal sealed class InsertGroupSlideAction : GroupSlideAction
    {
        private readonly int _requestedIndex;
        private int _index;
        private MediaGroupItem.GroupItem _item;

        public InsertGroupSlideAction(MediaGroupItem group, int index, MediaGroupItem.GroupItem item,
            string description, bool regenerate) : base(group, description, regenerate)
        {
            _requestedIndex = index;
            _item = item;
        }

        protected override void DoCore(MediaGroupItem group)
        {
            _index = Math.Clamp(_requestedIndex, 0, group.Items.Count);
            group.Items.Insert(_index, _item);
        }

        protected override void UndoCore(MediaGroupItem group)
        {
            // hold on to whatever is actually there now (the group may have been rebuilt since), for redo
            _item = ItemAt(group, _index);
            group.Items.RemoveAt(_index);
        }
    }

    /// <summary>Removes a slide from a group. Undo puts the same slide back at the same position.</summary>
    internal sealed class RemoveGroupSlideAction : GroupSlideAction
    {
        private readonly int _index;
        private MediaGroupItem.GroupItem? _removed;
        private bool _wasSelected;

        public RemoveGroupSlideAction(MediaGroupItem group, int index, string description, bool regenerate)
            : base(group, description, regenerate)
        {
            _index = index;
        }

        protected override void DoCore(MediaGroupItem group)
        {
            _removed = ItemAt(group, _index);
            _wasSelected = InstanceOf(group)?.SelectedSlideIndex == _index;
            group.Items.RemoveAt(_index);
        }

        protected override void UndoCore(MediaGroupItem group) => group.Items.Insert(_index, _removed!);

        protected override void AfterUndo(MediaGroupItem group)
        {
            // if the deleted slide was the selected one, bringing it back should bring the selection back too
            var instance = InstanceOf(group);
            if (_wasSelected && instance != null) instance.SelectedSlideIndex = _index;
        }
    }

    /// <summary>Reorders a slide within a group.</summary>
    internal sealed class MoveGroupSlideAction : GroupSlideAction
    {
        private readonly int _from;
        private readonly int _to;

        public MoveGroupSlideAction(MediaGroupItem group, int from, int to, string description, bool regenerate)
            : base(group, description, regenerate)
        {
            _from = from;
            _to = to;
        }

        protected override void DoCore(MediaGroupItem group)
        {
            ItemAt(group, _from);
            ItemAt(group, _to);
            group.Items.Move(_from, _to);
        }

        protected override void UndoCore(MediaGroupItem group) => group.Items.Move(_to, _from);
    }

    /// <summary>Points a media slide at a different file. (A file copied into the media library stays there on undo.)</summary>
    internal sealed class SetGroupSlideMediaPathAction : GroupSlideAction
    {
        private readonly int _index;
        private readonly string? _newPath;
        private string? _oldPath;

        public SetGroupSlideMediaPathAction(MediaGroupItem group, int index, string? newPath, string description,
            bool regenerate) : base(group, description, regenerate)
        {
            _index = index;
            _newPath = newPath;
        }

        private static MediaGroupItem.MediaItem MediaItemAt(MediaGroupItem group, int index) =>
            ItemAt(group, index) as MediaGroupItem.MediaItem
            ?? throw new InvalidOperationException($"Slide {index} is not a media slide");

        protected override void DoCore(MediaGroupItem group)
        {
            var item = MediaItemAt(group, _index);
            _oldPath = item.SourceMediaFilePath;
            item.SourceMediaFilePath = _newPath;
        }

        protected override void UndoCore(MediaGroupItem group) =>
            MediaItemAt(group, _index).SourceMediaFilePath = _oldPath;
    }
}

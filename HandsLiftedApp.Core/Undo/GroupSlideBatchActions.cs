using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>Pure index arithmetic shared by the batch slide actions.</summary>
    internal static class GroupSlideBatch
    {
        /// <summary>
        /// The order a group's slides end up in when the slides at <paramref name="sortedFrom"/> (ascending,
        /// distinct) are moved, as one block in their original relative order, to the insertion point
        /// <paramref name="gap"/> (0..count, in ORIGINAL index space). <c>order[newIndex] = oldIndex</c>.
        /// </summary>
        public static int[] ComputeOrder(int count, IReadOnlyList<int> sortedFrom, int gap)
        {
            var moving = new HashSet<int>(sortedFrom);
            var remaining = Enumerable.Range(0, count).Where(i => !moving.Contains(i)).ToList();
            var target = gap - sortedFrom.Count(i => i < gap);
            target = Math.Clamp(target, 0, remaining.Count);
            remaining.InsertRange(target, sortedFrom);
            return remaining.ToArray();
        }

        public static bool IsIdentity(int[] order)
        {
            for (var i = 0; i < order.Length; i++)
                if (order[i] != i) return false;
            return true;
        }

        /// <summary>The permutation that undoes <paramref name="order"/>.</summary>
        public static int[] Invert(int[] order)
        {
            var inverse = new int[order.Length];
            for (var newIndex = 0; newIndex < order.Length; newIndex++) inverse[order[newIndex]] = newIndex;
            return inverse;
        }

        /// <summary>Reorders <paramref name="items"/> in place so that position i holds what was at order[i].</summary>
        public static void ApplyOrder(IList<MediaGroupItem.GroupItem> items, int[] order)
        {
            if (order.Length != items.Count)
                throw new InvalidOperationException($"Group has {items.Count} slides, expected {order.Length}");

            var current = Enumerable.Range(0, order.Length).ToList(); // current[position] = original index
            for (var i = 0; i < order.Length; i++)
            {
                var j = current.IndexOf(order[i]);
                if (j == i) continue;
                MoveInList(items, j, i);
                var v = current[j];
                current.RemoveAt(j);
                current.Insert(i, v);
            }
        }

        private static void MoveInList(IList<MediaGroupItem.GroupItem> items, int from, int to)
        {
            if (items is System.Collections.ObjectModel.ObservableCollection<MediaGroupItem.GroupItem> oc)
            {
                oc.Move(from, to);
                return;
            }

            var item = items[from];
            items.RemoveAt(from);
            items.Insert(to, item);
        }
    }

    /// <summary>Adds several slides to a group as one contiguous block.</summary>
    internal sealed class InsertGroupSlidesAction : GroupSlideAction
    {
        private readonly int _requestedIndex;
        private int _index;
        private List<MediaGroupItem.GroupItem> _items;

        public InsertGroupSlidesAction(MediaGroupItem group, int index, IReadOnlyList<MediaGroupItem.GroupItem> items,
            string description, bool regenerate) : base(group, description, regenerate)
        {
            _requestedIndex = index;
            _items = items.ToList();
        }

        protected override void DoCore(MediaGroupItem group)
        {
            _index = Math.Clamp(_requestedIndex, 0, group.Items.Count);
            for (var i = 0; i < _items.Count; i++) group.Items.Insert(_index + i, _items[i]);
        }

        protected override void UndoCore(MediaGroupItem group)
        {
            // hold on to whatever is actually there now (the group may have been rebuilt since), for redo
            var actual = new List<MediaGroupItem.GroupItem>(_items.Count);
            for (var i = 0; i < _items.Count; i++) actual.Add(ItemAt(group, _index + i));
            _items = actual;
            for (var i = _items.Count - 1; i >= 0; i--) group.Items.RemoveAt(_index + i);
        }
    }

    /// <summary>Removes several slides from a group. Undo puts each back at its own position.</summary>
    internal sealed class RemoveGroupSlidesAction : GroupSlideAction
    {
        private readonly int[] _indices; // ascending, distinct
        private MediaGroupItem.GroupItem[] _removed = Array.Empty<MediaGroupItem.GroupItem>();
        private int _selectedBefore = -1;

        public RemoveGroupSlidesAction(MediaGroupItem group, IReadOnlyList<int> indices, string description,
            bool regenerate) : base(group, description, regenerate)
        {
            _indices = indices.Distinct().OrderBy(i => i).ToArray();
        }

        protected override void DoCore(MediaGroupItem group)
        {
            _removed = _indices.Select(i => ItemAt(group, i)).ToArray(); // validates every index before editing
            var selected = InstanceOf(group)?.SelectedSlideIndex ?? -1;
            _selectedBefore = Array.IndexOf(_indices, selected) >= 0 ? selected : -1;
            for (var k = _indices.Length - 1; k >= 0; k--) group.Items.RemoveAt(_indices[k]);
        }

        protected override void UndoCore(MediaGroupItem group)
        {
            for (var k = 0; k < _indices.Length; k++) group.Items.Insert(_indices[k], _removed[k]);
        }

        protected override void AfterUndo(MediaGroupItem group)
        {
            // if the selected slide was among those deleted, bringing it back should bring the selection back too
            var instance = InstanceOf(group);
            if (_selectedBefore >= 0 && instance != null) instance.SelectedSlideIndex = _selectedBefore;
        }
    }

    /// <summary>Moves several slides, as one block, within a group. Works from indices only, never item references.</summary>
    internal sealed class MoveGroupSlidesAction : GroupSlideAction
    {
        private readonly int[] _from; // ascending, distinct
        private readonly int _gap;
        private int[] _order = Array.Empty<int>();

        public MoveGroupSlidesAction(MediaGroupItem group, IReadOnlyList<int> sortedFrom, int gap, string description,
            bool regenerate) : base(group, description, regenerate)
        {
            _from = sortedFrom.ToArray();
            _gap = gap;
        }

        protected override void DoCore(MediaGroupItem group)
        {
            foreach (var i in _from) ItemAt(group, i);
            _order = GroupSlideBatch.ComputeOrder(group.Items.Count, _from, _gap);
            GroupSlideBatch.ApplyOrder(group.Items, _order);
        }

        protected override void UndoCore(MediaGroupItem group) =>
            GroupSlideBatch.ApplyOrder(group.Items, GroupSlideBatch.Invert(_order));
    }
}

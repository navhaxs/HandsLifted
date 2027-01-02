using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// Edits of a slide block made from a playlist item (its slide menu, hover "+"
    /// and dropped files). They change the shared block, so every
    /// playlist that uses it, and are steps of the playlist's history.
    ///
    /// The steps find slides by the object, never by position: the block can be edited elsewhere between the edit and
    /// its undo. With the block's editor window open, each change (also an undo or redo) is made through that window's
    /// own history, whose steps are position-based and would otherwise hit the wrong slide.
    /// </summary>
    public static class SlideBlockEdits
    {
        /// <param name="indices">Item indices in the block's current order, as for <see cref="GroupSlideEdits"/>.</param>
        public static void Delete(SlideBlockItemInstance item, IReadOnlyList<int> indices)
        {
            var items = ItemsAt(item, indices);
            if (items.Count == 0) return;

            // what each was after, to put it back there
            var places = indices.Distinct().OrderBy(i => i)
                .Select(i => (Item: item.Items[i], After: i > 0 ? item.Items[i - 1] : null, Index: i))
                .ToList();

            Run(item, items.Count > 1 ? "Delete Block Slides" : "Delete Block Slide",
                target => Remove(target, items, "Delete Slide"),
                target =>
                {
                    foreach (var (removed, after, index) in places)
                    {
                        if (target.Items.Contains(removed)) continue;
                        var previous = after == null ? -1 : target.Items.IndexOf(after);
                        var at = after == null ? 0 : previous >= 0 ? previous + 1 : Math.Min(index, target.Items.Count);
                        GroupSlideEdits.Insert(target, at, removed, "Restore Slide");
                    }
                });
        }

        /// <summary>Adds slides before the one now at <paramref name="index"/> (or at the end), as one step.</summary>
        public static void Insert(SlideBlockItemInstance item, int index,
            IReadOnlyList<MediaGroupItem.GroupItem> added, string description)
        {
            if (item.ResolvedBlock == null || added.Count == 0) return;

            var at = Math.Clamp(index, 0, item.Items.Count);
            var after = at > 0 ? item.Items[at - 1] : null;

            Run(item, description,
                target =>
                {
                    var previous = after == null ? -1 : target.Items.IndexOf(after);
                    var place = after == null ? 0 : previous >= 0 ? previous + 1 : Math.Min(at, target.Items.Count);
                    GroupSlideEdits.InsertRange(target, place, added.Where(a => !target.Items.Contains(a)).ToList(),
                        "Add Slide");
                },
                target => Remove(target, added, "Delete Slide"));
        }

        /// <summary>Copies of the slides, as one run right after the last of them.</summary>
        public static void Duplicate(SlideBlockItemInstance item, IReadOnlyList<int> indices)
        {
            var originals = ItemsAt(item, indices);
            if (originals.Count == 0) return;

            var copies = originals.Select(i => i.Clone()).ToList();
            var last = originals[^1];
            var lastIndex = indices.Max();

            Run(item, copies.Count > 1 ? "Duplicate Block Slides" : "Duplicate Block Slide",
                target =>
                {
                    var after = target.Items.IndexOf(last);
                    var at = after >= 0 ? after + 1 : Math.Min(lastIndex + 1, target.Items.Count);
                    GroupSlideEdits.InsertRange(target, at, copies.Where(c => !target.Items.Contains(c)).ToList(),
                        "Duplicate Slide");
                },
                target => Remove(target, copies, "Delete Slide"));
        }

        /// <summary>Hiding is not navigation: a slide that is live stays live, as in any media group.</summary>
        public static void SetHidden(SlideBlockItemInstance item, IReadOnlyList<int> indices, bool hidden)
        {
            var items = ItemsAt(item, indices).Where(i => i.IsHidden != hidden).ToList();
            if (items.Count == 0) return;

            void Set(MediaGroupItem target, bool value)
            {
                // every playlist item showing this block, as any of them may be the live one
                foreach (var other in item.ParentPlaylist.Items.OfType<SlideBlockItemInstance>())
                    if (other.SlideBlockId == item.SlideBlockId)
                        other.KeepSelectedSlideLive();

                var at = items.Select(target.Items.IndexOf).Where(i => i >= 0).ToList();
                GroupSlideEdits.SetHidden(target, at, value);
            }

            Run(item, (hidden ? "Hide Block Slide" : "Unhide Block Slide") + (items.Count > 1 ? "s" : ""),
                target => Set(target, hidden),
                target => Set(target, !hidden));
        }

        public static void SetMediaPath(SlideBlockItemInstance item, MediaGroupItem.MediaItem media, string newPath)
        {
            var oldPath = media.SourceMediaFilePath;

            // not over a later change of the file
            void Set(MediaGroupItem target, string? from, string? to)
            {
                var index = target.Items.IndexOf(media);
                if (index >= 0 && media.SourceMediaFilePath == from)
                    GroupSlideEdits.SetMediaPath(target, index, to);
            }

            Run(item, "Change Block Media",
                target => Set(target, oldPath, newPath),
                target => Set(target, newPath, oldPath));
        }

        private static List<MediaGroupItem.GroupItem> ItemsAt(SlideBlockItemInstance item, IReadOnlyList<int> indices) =>
            item.ResolvedBlock == null
                ? new List<MediaGroupItem.GroupItem>()
                : indices.Distinct().OrderBy(i => i).Select(i => item.Items[i]).ToList();

        private static void Remove(MediaGroupItem target, IReadOnlyList<MediaGroupItem.GroupItem> items,
            string description)
        {
            var indices = items.Select(target.Items.IndexOf).Where(i => i >= 0).ToList();
            GroupSlideEdits.RemoveRange(target, indices, description);
        }

        private static void Run(SlideBlockItemInstance item, string description, Action<MediaGroupItem> apply,
            Action<MediaGroupItem> revert)
        {
            var step = new BlockEditAction(item.SlideBlockId, description, apply, revert);
            item.ParentPlaylist.UndoStack.Execute(step);
        }

        private sealed class BlockEditAction : IUndoableAction
        {
            private readonly Guid _blockId;
            private readonly Action<MediaGroupItem> _apply;
            private readonly Action<MediaGroupItem> _revert;

            public BlockEditAction(Guid blockId, string description, Action<MediaGroupItem> apply,
                Action<MediaGroupItem> revert)
            {
                _blockId = blockId;
                Description = description;
                _apply = apply;
                _revert = revert;
            }

            public string Description { get; }

            public void Do() => On(_apply);
            public void Undo() => On(_revert);

            // Through the open editor window if there is one, else straight on the block. A block that has since been
            // deleted is left alone: throwing would clear the whole playlist history.
            private void On(Action<MediaGroupItem> edit)
            {
                if (Globals.Instance.SlideBlockIndex.Resolve(_blockId) is not { } block) return;

                var window = SlideBlockEditorWindow.Find(_blockId);
                var target = window?.Editing ?? (MediaGroupItem)block;
                window?.CommitTyping(); // first, so what was being typed is a step before this one

                using (GroupSlideEdits.BeginTransaction(target, Description))
                    edit(target);
            }
        }
    }
}

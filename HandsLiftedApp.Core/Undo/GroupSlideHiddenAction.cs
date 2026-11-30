using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// Hides or unhides the slides at the given indices of a group, as one undo step.
    ///
    /// Sets <see cref="MediaGroupItem.GroupItem.IsHidden"/> on each addressed item. For a sync-based group
    /// (PDF, PowerPoint, Google Slides: <see cref="ISlideKeyed"/>) it also keeps the group's
    /// <see cref="MediaGroupItem.HiddenSlideKeys"/> in step, since those groups write no items to the playlist XML
    /// and Sync re-applies the hidden state from the keys.
    ///
    /// The selected slide is never changed (hiding is not navigation); the base class keeps the selection across
    /// the regenerate.
    /// </summary>
    internal sealed class SetGroupSlidesHiddenAction : GroupSlideAction
    {
        private readonly int[] _indices;
        private readonly bool _hidden;
        private bool[] _oldFlags = Array.Empty<bool>();
        private List<string>? _oldKeys;

        public SetGroupSlidesHiddenAction(MediaGroupItem group, int[] sortedIndices, bool hidden, string description,
            bool regenerate) : base(group, description, regenerate)
        {
            _indices = sortedIndices;
            _hidden = hidden;
        }

        protected override void DoCore(MediaGroupItem group)
        {
            var items = _indices.Select(i => ItemAt(group, i)).ToArray(); // validates every index first
            _oldFlags = items.Select(i => i.IsHidden).ToArray();
            _oldKeys = group is ISlideKeyed ? group.HiddenSlideKeys.ToList() : null;

            if (_oldKeys != null)
            {
                var keys = _oldKeys.ToList();
                for (var n = 0; n < _indices.Length; n++)
                {
                    if (_oldFlags[n] == _hidden) continue; // already in the requested state: keys already agree
                    var key = SlideIdentity.KeyFor(group, _indices[n]);
                    if (key == null) continue;
                    if (_hidden) keys.Add(key);
                    else if (!keys.Remove(key)) RemoveFileHashKey(group, _indices[n], key, keys);
                }

                group.HiddenSlideKeys = keys; // a new list, so the setter fires
            }

            foreach (var item in items) item.IsHidden = _hidden;
        }

        /// <summary>
        /// Unhide when the slide's own key (<paramref name="key"/>) isn't stored: a Sync keeps a hidden key whose
        /// scheme it doesn't use (see <see cref="SlideIdentity.CarryHidden"/>), so the slide may be hidden under the
        /// hash of its file while its key is now a slide id. Remove that hash key instead, so it can't re-hide the
        /// slide at a later Sync. Still at most one occurrence in total: a stored key of another identical page must
        /// survive.
        /// </summary>
        private static void RemoveFileHashKey(MediaGroupItem group, int index, string key, List<string> keys)
        {
            if (group.Items[index] is not MediaGroupItem.MediaItem { SourceMediaFilePath: { Length: > 0 } path }) return;
            var hash = SlideIdentity.KeysFor(new[] { path }, null)[0];
            if (hash != null && hash != key) keys.Remove(hash);
        }

        protected override void UndoCore(MediaGroupItem group)
        {
            for (var n = 0; n < _indices.Length; n++)
                ItemAt(group, _indices[n]).IsHidden = _oldFlags[n];

            if (_oldKeys != null) group.HiddenSlideKeys = _oldKeys.ToList();
        }
    }
}

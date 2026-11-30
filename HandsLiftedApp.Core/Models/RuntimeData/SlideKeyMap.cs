using System.Collections.Generic;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Models.RuntimeData
{
    /// <summary>
    /// The Sync key (see <see cref="SlideIdentity"/>) of each group item, looked up by item <em>identity</em>.
    /// Keys are only computed at Sync, but slides can be moved, deleted and inserted afterwards; an index would then
    /// point at the wrong slide, whereas a moved item keeps its key, and an item added since is simply not in the map.
    /// </summary>
    internal sealed class SlideKeyMap
    {
        // Reset runs on the import worker while the UI thread may call Get: a new dictionary is built and swapped in
        // by reference, never edited in place, so a reader sees either the old map or the new one.
        private volatile Dictionary<MediaGroupItem.GroupItem, string?> _keys = new(ReferenceEqualityComparer.Instance);

        /// <summary>Replaces the map: <c>items[i]</c> has key <c>keys[i]</c>. Empty if the counts differ.</summary>
        public void Reset(IReadOnlyList<MediaGroupItem.GroupItem> items, IReadOnlyList<string?> keys)
        {
            var map = new Dictionary<MediaGroupItem.GroupItem, string?>(ReferenceEqualityComparer.Instance);
            if (items.Count == keys.Count)
                for (var i = 0; i < items.Count; i++) map[items[i]] = keys[i];
            _keys = map;
        }

        /// <summary>The item's key, or null if it has none (not from the last Sync, or not keyable).</summary>
        public string? Get(MediaGroupItem.GroupItem item) => _keys.TryGetValue(item, out var key) ? key : null;
    }
}

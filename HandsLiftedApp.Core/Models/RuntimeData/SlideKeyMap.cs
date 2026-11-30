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
        private readonly Dictionary<MediaGroupItem.GroupItem, string?> _keys = new(ReferenceEqualityComparer.Instance);

        /// <summary>Replaces the map: <c>items[i]</c> has key <c>keys[i]</c>. Cleared if the counts differ.</summary>
        public void Reset(IReadOnlyList<MediaGroupItem.GroupItem> items, IReadOnlyList<string?> keys)
        {
            _keys.Clear();
            if (items.Count != keys.Count) return;
            for (var i = 0; i < items.Count; i++) _keys[items[i]] = keys[i];
        }

        /// <summary>The item's key, or null if it has none (not from the last Sync, or not keyable).</summary>
        public string? Get(MediaGroupItem.GroupItem item) => _keys.TryGetValue(item, out var key) ? key : null;
    }
}

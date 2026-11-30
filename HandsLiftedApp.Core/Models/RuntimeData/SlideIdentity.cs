using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Models.RuntimeData
{
    /// <summary>
    /// Implemented by the groups whose slides come from a Sync (PDF, PowerPoint, Google Slides): their slides'
    /// keys (see <see cref="SlideIdentity"/>) as of the last Sync. Null before the first Sync, and entries are
    /// null for slides that can't be keyed. Being <c>ISlideKeyed</c> is also what marks a group as sync-based,
    /// i.e. one that persists its hidden slides as <see cref="HandsLiftedApp.Data.Models.Items.MediaGroupItem.HiddenSlideKeys"/>.
    /// </summary>
    public interface ISlideKeyed
    {
        IReadOnlyList<string?>? SlideKeys { get; }

        /// <summary>
        /// The Sync key of this group item, found by identity so it stays right after the slides are moved,
        /// deleted or inserted. Null for an item that wasn't produced by the last Sync.
        /// </summary>
        string? SlideKeyOf(MediaGroupItem.GroupItem item);
    }

    /// <summary>
    /// Works out which slide of a re-synced item is "the same slide" as before, so the selection can follow it.
    /// A slide's key is its source id when the source has one (PowerPoint slide id, Google Slides object id), else
    /// a hash of its exported image (PDF, legacy .ppt). Keys that can't be worked out are null and never match.
    /// </summary>
    internal static class SlideIdentity
    {
        private static readonly HashSet<string> ImageExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg" };

        /// <summary>
        /// One key per slide file: the source ids when there is exactly one per file ("id:" prefix), otherwise
        /// image hashes ("sha:" prefix; null for files that aren't images, such as videos).
        /// </summary>
        public static List<string?> KeysFor(IReadOnlyList<string> slideFiles, IReadOnlyList<string>? sourceIds)
        {
            if (sourceIds != null && sourceIds.Count == slideFiles.Count && sourceIds.All(id => !string.IsNullOrEmpty(id)))
                return sourceIds.Select(id => (string?)("id:" + id)).ToList();

            return slideFiles.Select(HashKey).ToList();
        }

        /// <summary>
        /// The key of the slide behind <c>group.Items[index]</c>: the item's Sync key (looked up by item identity,
        /// so moves/deletes/inserts since the Sync can't make it point at another slide), else (an item added since,
        /// or a group not yet synced in this session) a hash of the item's image. Null when it can't be told.
        /// </summary>
        internal static string? KeyFor(MediaGroupItem group, int index)
        {
            if (index < 0 || index >= group.Items.Count) return null;
            var item = group.Items[index];

            if (group is ISlideKeyed keyed && keyed.SlideKeyOf(item) is { } key) return key;

            return item is MediaGroupItem.MediaItem { SourceMediaFilePath: { Length: > 0 } path }
                ? KeysFor(new[] { path }, null)[0]
                : null;
        }

        /// <summary>
        /// Re-hides, after a Sync, the new slides that are "the same slide" as the ones the user hid. What was hidden
        /// is the group's persisted <see cref="MediaGroupItem.HiddenSlideKeys"/> (a Sync group has no old items to
        /// look at after a load: it saves none). Matching is one-to-one: each stored key claims the first new slide
        /// with an equal key that no earlier stored key has claimed, so identical pages can't all be hidden by one
        /// key. A stored hash key that finds no <c>id:</c>-keyed slide (the source now has slide ids that it didn't
        /// when the slide was hidden) is retried against hashes of the new slides' images, computed at most once.
        ///
        /// Afterwards the stored list is rewritten, in its own order: a claimed key is replaced by the claimed slide's
        /// new key (so keys move to the new Sync's scheme). An unclaimed key is dropped only when its scheme
        /// (<c>id:</c> / <c>sha:</c>) is used by some new key: this Sync could have found that page and didn't, so the
        /// page is really gone. Otherwise (an empty Sync, or e.g. a PowerPoint Sync that couldn't read the slide ids
        /// and so keyed every slide by hash) this Sync can't tell, and the key is kept: dropping it would silently
        /// unhide the slide for good once the playlist is saved. A kept old-scheme key re-hides its slide if a later
        /// Sync uses that scheme again; that is intended (the user hid it and never unhid it).
        /// </summary>
        internal static void CarryHidden(MediaGroupItem group, IReadOnlyList<MediaGroupItem.GroupItem> newItems,
            IReadOnlyList<string?> newKeys, IReadOnlyList<string> newFiles)
        {
            var stored = group.HiddenSlideKeys;
            if (stored.Count == 0) return;

            var newSchemes = new HashSet<string>(newKeys.Where(k => k != null).Select(k => SchemeOf(k!)));
            var claimed = new bool[newItems.Count];
            var carried = new List<string>();
            IReadOnlyList<string?>? hashKeys = null;

            foreach (var storedKey in stored)
            {
                var j = Claim(storedKey, newKeys, claimed);

                if (j < 0 && storedKey.StartsWith("sha:", StringComparison.Ordinal)
                          && !newKeys.Any(k => k != null && k.StartsWith("sha:", StringComparison.Ordinal)))
                {
                    // KeysFor's hashes are per file; they only line up with the items when there is one file each
                    hashKeys ??= KeysFor(newFiles, null);
                    j = Claim(storedKey, hashKeys, claimed);
                }

                if (j < 0 || j >= newItems.Count)
                {
                    // not claimed: keep it unless this Sync's keys use its scheme (see the summary)
                    if (!newSchemes.Contains(SchemeOf(storedKey))) carried.Add(storedKey);
                    continue;
                }

                claimed[j] = true;
                if (newItems[j] is MediaGroupItem.MediaItem mediaItem) mediaItem.IsHidden = true;
                // keep the slide's key in the new scheme (only a null newKeys[j], i.e. a slide matched through the
                // hash fallback that has no key of its own, keeps the stored hash instead)
                carried.Add(newKeys[j] ?? storedKey);
            }

            group.HiddenSlideKeys = carried; // a new list, so the setter fires
        }

        /// <summary>A key's scheme: the part up to and including the first ':' ("id:", "sha:"), else the whole key.</summary>
        private static string SchemeOf(string key)
        {
            var colon = key.IndexOf(':');
            return colon < 0 ? key : key.Substring(0, colon + 1);
        }

        private static int Claim(string storedKey, IReadOnlyList<string?> keys, bool[] claimed)
        {
            for (var j = 0; j < keys.Count && j < claimed.Length; j++)
                if (!claimed[j] && keys[j] == storedKey) return j;
            return -1;
        }

        private static string? HashKey(string path)
        {
            try
            {
                if (!ImageExtensions.Contains(Path.GetExtension(path))) return null;
                using var stream = File.OpenRead(path);
                return "sha:" + Convert.ToHexString(SHA1.HashData(stream));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Where the slide at <paramref name="oldIndex"/> of the old set is in the new set, or -1 if it can't be told.
        /// If several new slides share the key (e.g. identical blank pages) the one closest to the old position wins.
        /// </summary>
        public static int MapIndex(IReadOnlyList<string?>? oldKeys, int oldIndex, IReadOnlyList<string?> newKeys)
        {
            if (oldKeys == null || oldIndex < 0 || oldIndex >= oldKeys.Count) return -1;
            var key = oldKeys[oldIndex];
            if (key == null) return -1;

            var best = -1;
            for (var i = 0; i < newKeys.Count; i++)
            {
                if (newKeys[i] != key) continue;
                if (best == -1 || Math.Abs(i - oldIndex) < Math.Abs(best - oldIndex)) best = i;
            }

            return best;
        }
    }
}

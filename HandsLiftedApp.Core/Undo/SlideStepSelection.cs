using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>Which slide an undo or redo changed, found by comparing the slide list before and after it.</summary>
    internal static class SlideStepSelection
    {
        internal sealed record Row(MediaGroupItem.GroupItem Item, (bool Hidden, object? Content) State);

        public static IReadOnlyList<Row> Capture(IEnumerable<MediaGroupItem.GroupItem> items) =>
            items.Select(item => new Row(item, (item.IsHidden, item switch
            {
                MediaGroupItem.SlideItem s => SlideSnapshot.Of(s.SlideData),
                MediaGroupItem.MediaItem m => (object?)m.SourceMediaFilePath,
                _ => null,
            }))).ToList();

        /// <param name="shown">The index in <paramref name="before"/> of the slide being shown, or -1. It stays shown if
        /// the step changed or moved it.</param>
        /// <returns>The index in <paramref name="after"/> to show, or null to leave the selection alone.</returns>
        public static int? Changed(IReadOnlyList<Row> before, IReadOnlyList<Row> after, int shown = -1)
        {
            var old = before.Select((row, index) => (row, index))
                .ToDictionary(x => x.row.Item, x => (x.row.State, x.index));

            bool Differs(Row row) => !old.TryGetValue(row.Item, out var was) || !was.State.Equals(row.State);

            var shownNow = -1;
            if (shown >= 0 && shown < before.Count)
                for (var i = 0; i < after.Count && shownNow < 0; i++)
                    if (ReferenceEquals(after[i].Item, before[shown].Item))
                        shownNow = i;

            if (shownNow >= 0 && Differs(after[shownNow])) return shownNow;

            for (var i = 0; i < after.Count; i++)
                if (Differs(after[i]))
                    return i;

            if (before.Count > after.Count)
            {
                if (after.Count == 0) return null;
                var kept = after.Select(r => r.Item).ToHashSet();
                for (var i = 0; i < before.Count; i++)
                    if (!kept.Contains(before[i].Item))
                        return Math.Min(i, after.Count - 1);
            }

            // only the order changed: the shown slide if it moved, else the one that travelled furthest
            if (shownNow >= 0 && shownNow != shown) return shownNow;

            int? moved = null;
            var far = 0;
            for (var i = 0; i < after.Count; i++)
            {
                var distance = Math.Abs(old[after[i].Item].index - i);
                if (distance <= far) continue;
                far = distance;
                moved = i;
            }

            return moved;
        }
    }
}

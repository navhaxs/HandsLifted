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

        /// <returns>The index in <paramref name="after"/> to show, or null to leave the selection alone.</returns>
        public static int? Changed(IReadOnlyList<Row> before, IReadOnlyList<Row> after)
        {
            var old = before.Select((row, index) => (row, index))
                .ToDictionary(x => x.row.Item, x => (x.row.State, x.index));

            for (var i = 0; i < after.Count; i++)
                if (!old.TryGetValue(after[i].Item, out var was) || !was.State.Equals(after[i].State))
                    return i;

            if (before.Count > after.Count)
            {
                if (after.Count == 0) return null;
                var kept = after.Select(r => r.Item).ToHashSet();
                for (var i = 0; i < before.Count; i++)
                    if (!kept.Contains(before[i].Item))
                        return Math.Min(i, after.Count - 1);
            }

            // only the order changed: the slide that travelled furthest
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

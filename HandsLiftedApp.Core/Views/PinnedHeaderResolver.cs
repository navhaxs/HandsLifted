using System;
using System.Collections.Generic;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Views
{
    /// <summary>One realized playlist item container: its top in scroller coordinates (negative once scrolled past).</summary>
    public readonly record struct PinCandidate(double TopInViewport, bool IsPinnable);

    /// <summary>Which item is pinned, and how far (<= 0) the next item pushes the pin up.</summary>
    public readonly record struct PinPlacement(int Index, double OffsetY);

    /// <summary>
    /// Decides which playlist item's header is pinned above the scroller. Pure so it can be unit tested:
    /// <see cref="PlaylistSlidesView"/> feeds it container tops and applies the result.
    /// </summary>
    public static class PinnedHeaderResolver
    {
        /// <summary>
        /// Pins the last pinnable item whose top is at or above the viewport top (section headings etc. are skipped,
        /// keeping the real item above them). The pin is pushed up while the next pinnable item's top is inside the
        /// pin's height, so a scrolled-to item's own header is never covered. Null when nothing is pinned.
        /// <paramref name="headerInset"/> is how far the item's header sits below its container top (the card's margin and
        /// border): tops are compared as header positions, so the pin takes over exactly where the real header is.
        /// </summary>
        public static PinPlacement? Resolve(IReadOnlyList<PinCandidate> items, double pinHeight, double headerInset = 0, double epsilon = 0.5)
        {
            var k = -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].TopInViewport + headerInset <= epsilon)
                    k = i;
                else
                    break;
            }

            while (k >= 0 && !items[k].IsPinnable)
                k--;

            if (k < 0)
                return null;

            var offsetY = 0.0;
            for (var j = k + 1; j < items.Count; j++)
            {
                if (!items[j].IsPinnable)
                    continue;
                offsetY = Math.Clamp(items[j].TopInViewport + headerInset - pinHeight, -pinHeight, 0);
                break;
            }

            return new PinPlacement(k, offsetY);
        }

        /// <summary>False for the item types whose card has no header block to pin (section, comment, blank).</summary>
        public static bool IsPinnable(Item item) => item is not (SectionHeadingItem or CommentItem or BlankItem);
    }
}

using System.Collections.Generic;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.Core.Models.RuntimeData
{
    /// <summary>
    /// Index scans over a slide list that skip hidden slides (<see cref="Slide.IsHidden"/>).
    /// Every method returns -1 when there is no visible slide to land on.
    /// </summary>
    public static class SlideVisibility
    {
        /// <summary>
        /// First index after <paramref name="from"/> in direction <paramref name="step"/> (+1 / -1) whose slide is
        /// not hidden, or -1. <paramref name="from"/> may be -1 or Count (just outside the list). With
        /// <paramref name="wrap"/> the scan continues around the list and may return <paramref name="from"/> itself last.
        /// </summary>
        public static int NextVisibleIndex(IReadOnlyList<Slide> slides, int from, int step, bool wrap)
        {
            var count = slides.Count;
            if (count == 0 || step == 0) return -1;

            var i = from;
            if (wrap)
            {
                // Outside the list means "just before the first / just after the last slide": step from the far edge
                // so the first candidate is index 0 (Count, +1) or Count - 1 (-1, -1), not 1 / Count - 2.
                if (i >= count && step > 0) i = -1;
                else if (i < 0 && step < 0) i = count;
            }

            for (var scanned = 0; scanned < count + (wrap ? 0 : count); scanned++)
            {
                i += step;
                if (wrap)
                {
                    i = ((i % count) + count) % count;
                }
                else if (i < 0 || i >= count)
                {
                    return -1;
                }

                if (!slides[i].IsHidden) return i;
            }

            return -1;
        }

        public static int FirstVisibleIndex(IReadOnlyList<Slide> slides) => NextVisibleIndex(slides, -1, +1, false);

        public static int LastVisibleIndex(IReadOnlyList<Slide> slides) => NextVisibleIndex(slides, slides.Count, -1, false);

        public static bool HasVisible(IReadOnlyList<Slide> slides) => FirstVisibleIndex(slides) >= 0;

        /// <summary>
        /// For when the selected slide was just removed and another slide moved into its index: if that slide is
        /// hidden, select the next visible slide, else the previous visible one, else nothing (-1), so removing the
        /// live slide can't put a hidden slide on the projector. Leaves a visible slide, or an index outside the list,
        /// alone. Only call it when the slide at the index is NOT the previously selected one (the live slide itself
        /// may be hidden and stays live).
        /// </summary>
        public static void MoveSelectionOffHiddenSlide(IItemInstance instance)
        {
            var slides = instance.Slides;
            var index = instance.SelectedSlideIndex;
            if (index < 0 || index >= slides.Count || slides[index] is not { IsHidden: true }) return;

            var next = NextVisibleIndex(slides, index, +1, false);
            if (next < 0) next = NextVisibleIndex(slides, index, -1, false);
            instance.SelectedSlideIndex = next;
        }
    }
}

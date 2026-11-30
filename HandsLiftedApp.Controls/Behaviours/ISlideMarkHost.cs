using System.Collections.Generic;
using System.ComponentModel;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.Controls.Behaviours
{
    /// <summary>Which mark gesture a left click on a slide thumbnail is.</summary>
    public enum SlideMarkGesture { None, Ctrl, Shift }

    /// <summary>
    /// What <see cref="SlideThumbnailBehavior"/> needs from the app-wide slide marks. The marks themselves
    /// (<c>HandsLiftedApp.Core.Models.UI.SlideMarks</c>) live in HandsLiftedApp.Core, which this project cannot
    /// reference (Core references Controls), so Core registers its instance in <see cref="SlideMarkHost.Current"/>.
    /// Raises PropertyChanged whenever the marks change.
    /// </summary>
    public interface ISlideMarkHost : INotifyPropertyChanged
    {
        /// <summary>True when <paramref name="group"/> takes part in marking (a runtime media group).</summary>
        bool CanMark(Item? group);

        int Count { get; }

        /// <summary>Bumped (and raised) on every change of the marks, including one that keeps the same Count.</summary>
        int Version { get; }

        bool IsMarked(Slide slide);
        void Click(Slide slide, MediaGroupItem group, SlideMarkGesture gesture);

        /// <summary>The marked slides' ascending indices into <c>group.Items</c> if <paramref name="slide"/> is marked, else just its own.</summary>
        IReadOnlyList<int> ResolveIndices(Slide slide, MediaGroupItem group);

        void Clear();
    }

    public static class SlideMarkHost
    {
        /// <summary>Set by HandsLiftedApp.Core at startup. Null = no marking (every click behaves as before marks existed).</summary>
        public static ISlideMarkHost? Current { get; set; }
    }
}

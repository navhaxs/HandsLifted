using System;
using System.Collections.Generic;
using HandsLiftedApp.Data.Data.Models.Slides;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// Marks a slide as being changed from outside its editor: an open <see cref="CustomSlideEditRecorder"/> then
    /// does not record the change, and drops its history unless that history is shared. UI thread only.
    /// </summary>
    internal static class ExternalSlideEdit
    {
        private static readonly HashSet<CustomSlide> Slides = new();

        public static bool IsEditing(CustomSlide slide) => Slides.Contains(slide);

        public static IDisposable Begin(CustomSlide slide) => new Scope(slide);

        private sealed class Scope : IDisposable
        {
            private readonly CustomSlide _slide;
            private readonly bool _added;

            public Scope(CustomSlide slide)
            {
                _slide = slide;
                _added = Slides.Add(slide);
            }

            public void Dispose()
            {
                if (_added) Slides.Remove(_slide);
            }
        }
    }

    /// <summary>
    /// One edit of the content of some slides from outside their editors (Apply theme, Reflow). Recorded after the
    /// fact (see <see cref="Run"/>), not executed. Slides are held by reference: undoing a slide delete in a group
    /// puts the same object back.
    /// </summary>
    internal sealed class SlideEditsAction : IUndoableAction, ISlideRewrite
    {
        private sealed class Change
        {
            public CustomSlide Slide = null!;
            public SlideSnapshot Before = null!;
            public SlideSnapshot After = null!;
        }

        private readonly List<Change> _changes;

        private SlideEditsAction(List<Change> changes, string description)
        {
            _changes = changes;
            Description = description;
        }

        public string Description { get; }

        public bool Rewrites(CustomSlide slide) => _changes.Exists(c => ReferenceEquals(c.Slide, slide));

        /// <summary>
        /// Applies <paramref name="edit"/> to each slide it would change; null if there are none. A slide is left
        /// untouched (and its editor's history kept) when the edit leaves a copy of it as it was: an edit may remove
        /// and re-add equal elements, which a recorder could not tell from a change.
        /// </summary>
        public static SlideEditsAction? Run(IEnumerable<CustomSlide> slides, Action<CustomSlide> edit, string description,
            out int changed)
        {
            var changes = new List<Change>();
            foreach (var slide in slides)
            {
                var before = SlideSnapshot.Of(slide);

                var copy = new CustomSlide();
                before.WriteTo(copy);
                edit(copy);
                if (before.Equals(SlideSnapshot.Of(copy))) continue;

                using (ExternalSlideEdit.Begin(slide)) edit(slide);
                changes.Add(new Change { Slide = slide, Before = before, After = SlideSnapshot.Of(slide) });
            }

            changed = changes.Count;
            return changed == 0 ? null : new SlideEditsAction(changes, description);
        }

        // Each direction remembers what it replaces, so later edits in a slide editor come back with the other one.
        public void Do()
        {
            foreach (var c in _changes)
            {
                c.Before = SlideSnapshot.Of(c.Slide);
                Write(c.Slide, c.After);
            }
        }

        public void Undo()
        {
            foreach (var c in _changes)
            {
                c.After = SlideSnapshot.Of(c.Slide);
                Write(c.Slide, c.Before);
            }
        }

        private static void Write(CustomSlide slide, SlideSnapshot state)
        {
            using (ExternalSlideEdit.Begin(slide)) state.WriteTo(slide);
        }
    }
}

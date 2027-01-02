using System;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// The undo history a custom slide editor works against: a slide's own, or the theme's when the slide is a theme
    /// layout.
    /// </summary>
    public interface ISlideEditHistory
    {
        UndoStack Stack { get; }

        /// <summary>
        /// Everything changed inside the returned scope becomes ONE undo step, named <paramref name="description"/>,
        /// or after what changed when it is null.
        /// </summary>
        IDisposable BeginBatch(string? description);
    }
}

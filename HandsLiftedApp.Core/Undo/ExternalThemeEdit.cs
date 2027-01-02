using System;
using System.Reactive.Disposables;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>
    /// A change to the theme library made from outside the designer window (the main window's design gallery). It
    /// belongs to the caller's history, so an open designer window's <see cref="ThemeEditRecorder"/> records
    /// nothing while one of these scopes is open: it only keeps up with what the themes now look like.
    /// </summary>
    internal static class ExternalThemeEdit
    {
        [ThreadStatic] private static int _depth;

        public static bool IsActive => _depth > 0;

        public static IDisposable Begin()
        {
            _depth++;
            return Disposable.Create(() => _depth--);
        }
    }

    /// <summary>A theme step of another history: every run of it, redo and undo included, is external.</summary>
    internal sealed class ExternalThemeAction : IUndoableAction
    {
        private readonly IUndoableAction _inner;

        public ExternalThemeAction(IUndoableAction inner) => _inner = inner;

        public string Description => _inner.Description;

        public void Do()
        {
            using (ExternalThemeEdit.Begin()) _inner.Do();
        }

        public void Undo()
        {
            using (ExternalThemeEdit.Begin()) _inner.Undo();
        }
    }
}

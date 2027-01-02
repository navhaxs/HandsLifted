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
        private readonly bool _adds;
        private readonly Func<bool>? _mustStay;
        private bool _stayed;

        public ExternalThemeAction(IUndoableAction inner) => _inner = inner;

        /// <summary>
        /// For a step that adds (<paramref name="adds"/>) or removes a theme. When the step would remove one that
        /// <paramref name="mustStay"/> (it has become a default since), it is left in place, and the step back the
        /// other way then does nothing.
        /// </summary>
        public ExternalThemeAction(IUndoableAction inner, bool adds, Func<bool> mustStay) : this(inner)
        {
            _adds = adds;
            _mustStay = mustStay;
        }

        public string Description => _inner.Description;

        public void Do() => Run(_inner.Do, removes: !_adds);
        public void Undo() => Run(_inner.Undo, removes: _adds);

        private void Run(Action step, bool removes)
        {
            if (removes)
            {
                _stayed = _mustStay?.Invoke() == true;
                if (_stayed) return;
            }
            else if (_stayed)
            {
                _stayed = false;
                return;
            }

            using (ExternalThemeEdit.Begin()) step();
        }
    }
}

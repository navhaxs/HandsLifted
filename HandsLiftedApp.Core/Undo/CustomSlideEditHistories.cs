using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;

namespace HandsLiftedApp.Core.Undo
{
    /// <summary>One custom slide's undo history inside one editor window.</summary>
    public sealed class CustomSlideEditHistory : ISlideEditHistory, IDisposable
    {
        private readonly CustomSlideEditRecorder _recorder;

        /// <param name="shared">The window's own history to record on; null for a history of this slide alone.</param>
        internal CustomSlideEditHistory(CustomSlide slide, UndoStack? shared = null)
        {
            Stack = shared ?? new UndoStack();
            _recorder = new CustomSlideEditRecorder(Stack, slide, sharedStack: shared != null);
        }

        public UndoStack Stack { get; }

        public IDisposable BeginBatch(string? description) => _recorder.BeginBatch(description);

        public void Dispose() => _recorder.Dispose();
    }

    /// <summary>
    /// Keeps each custom slide's history for as long as the editor <em>window</em> that is showing it stays open.
    /// A window may instead have all its slides record on one history of its own (<see cref="UseSharedStack"/>).
    ///
    /// The slide editor control itself cannot own the histories: the media group editor rebuilds that control
    /// every time the selected thumbnail changes, so a history kept in the control would vanish when you switch to
    /// another slide and back. The window outlives those switches; closing it drops everything.
    /// </summary>
    public static class CustomSlideEditHistories
    {
        private static readonly ConditionalWeakTable<TopLevel, Dictionary<CustomSlide, CustomSlideEditHistory>> Windows = new();

        private static readonly ConditionalWeakTable<TopLevel, UndoStack> SharedStacks = new();

        /// <summary>
        /// Every slide edited in <paramref name="window"/> records on the window's own history. Call before the
        /// window's first <see cref="Get"/>: a history already made keeps its own stack.
        /// </summary>
        public static void UseSharedStack(TopLevel window, UndoStack stack) => SharedStacks.AddOrUpdate(window, stack);

        /// <summary>Writes out any inline text box open on one of <paramref name="slides"/>, in any window.</summary>
        public static void CommitInlineEdits(IReadOnlyCollection<CustomSlide> slides)
        {
            foreach (var (window, _) in Windows.ToList())
            foreach (var editor in window.GetVisualDescendants().OfType<CustomSlideEditor>())
                if (editor.DataContext is CustomSlide slide && slides.Contains(slide))
                    editor.CommitInlineEdit();
        }

        public static CustomSlideEditHistory Get(TopLevel window, CustomSlide slide)
        {
            if (!Windows.TryGetValue(window, out var perSlide))
            {
                perSlide = new Dictionary<CustomSlide, CustomSlideEditHistory>();
                Windows.Add(window, perSlide);

                var histories = perSlide;
                window.Closed += (_, _) =>
                {
                    foreach (var h in histories.Values) h.Dispose();
                    histories.Clear();
                    Windows.Remove(window);
                };
            }

            if (!perSlide.TryGetValue(slide, out var history))
            {
                SharedStacks.TryGetValue(window, out var shared);
                history = new CustomSlideEditHistory(slide, shared);
                perSlide[slide] = history;
            }

            return history;
        }
    }
}

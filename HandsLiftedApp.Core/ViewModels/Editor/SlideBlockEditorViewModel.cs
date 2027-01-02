using System;
using System.Reactive.Linq;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.ViewModels.Editor
{
    /// <summary>
    /// State of one slide block editor window: the shared <see cref="Block"/>, the <see cref="Editing"/> group the
    /// slide editor binds to, and the window's own <see cref="UndoStack"/>. Saving is not done here: the block's
    /// index writes the file through whenever the block changes (see <c>SlideBlockIndex</c>).
    /// </summary>
    public sealed class SlideBlockEditorViewModel : ReactiveObject, IDisposable
    {
        private readonly SlideBlockEditingInstance _editing;
        private readonly IDisposable _slidesReplaced;

        public SlideBlockEditorViewModel(SlideBlockItem block)
        {
            Block = block;
            UndoStack = new UndoStack();
            _editing = new SlideBlockEditingInstance(block, UndoStack);

            // Every step here is about the slides in this list. Should the list itself be replaced, undoing onto the
            // old slides would seem to do nothing. (WhenAnyValue is by reference: in-place edits do not count.)
            _slidesReplaced = _editing.WhenAnyValue(i => i.Items).Skip(1).Subscribe(_ => UndoStack.Clear());
        }

        public SlideBlockItem Block { get; }

        public MediaGroupItemInstance Editing => _editing;

        public UndoStack UndoStack { get; }

        public void Dispose()
        {
            _slidesReplaced.Dispose();
            _editing.Dispose();
            Globals.Instance.SlideBlockIndex.SaveNow(Block.UUID);
        }
    }
}

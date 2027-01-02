using System;
using System.Reactive.Disposables;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Items;
using HandsLiftedApp.Data.Models.Items;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    /// <summary>
    /// What the slide block editor window binds <c>MediaGroupItemEditor</c> to: an unattached media group that
    /// shares the block's own <c>Items</c> collection (so every edit lands in the shared block), carries the
    /// window's undo stack, and mirrors the block's title, loop flag and timer. It is never added to a playlist.
    /// </summary>
    public sealed class SlideBlockEditingInstance : MediaGroupItemInstance, IUndoScope, IDisposable
    {
        private readonly CompositeDisposable _subscriptions = new();

        public SlideBlockEditingInstance(SlideBlockItem block, UndoStack undoStack) : base(null!)
        {
            Block = block;
            UndoStack = undoStack;

            Title = block.Title;
            IsLooping = block.IsLooping;
            Items = block.Items;
            AutoAdvanceTimer = block.AutoAdvanceTimer;
            GenerateSlides();

            // Two-way, guarded against echo by RaiseAndSetIfChanged's equality check.
            _subscriptions.Add(this.WhenAnyValue(i => i.Title).Subscribe(t => block.Title = t));
            _subscriptions.Add(this.WhenAnyValue(i => i.IsLooping).Subscribe(l => block.IsLooping = l));
            _subscriptions.Add(block.WhenAnyValue(b => b.Title).Subscribe(t => Title = t));
            _subscriptions.Add(block.WhenAnyValue(b => b.IsLooping).Subscribe(l => IsLooping = l));
        }

        public SlideBlockItem Block { get; }

        public UndoStack UndoStack { get; }

        protected override bool ChangesMarkItemModified => false;

        public void Dispose()
        {
            _subscriptions.Dispose();
            // release the shared block's collection and timer (see SlideBlockItemInstance.Dispose)
            Items = new HandsLiftedApp.Data.TrulyObservableCollection<MediaGroupItem.GroupItem>();
            AutoAdvanceTimer = new ItemAutoAdvanceTimer();
        }
    }
}

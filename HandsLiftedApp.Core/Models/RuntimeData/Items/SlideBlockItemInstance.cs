using System;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Data.Models.Items;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    /// <summary>
    /// A playlist item that shows a library slide block. The content (title, loop, timer, slides) lives in
    /// the shared <see cref="SlideBlockItem"/> held by <see cref="Globals.SlideBlockIndex"/>; this instance shares
    /// that block's <c>Items</c> collection but builds its own slide objects, so thumbnails, marks and the
    /// selected slide belong to this playlist item alone. (A custom slide's data object is itself the slide, so
    /// those are shared between the instances of one block, exactly as within an ordinary media group.)
    ///
    /// Serialised as a <see cref="SlideBlockReference"/>: only the block id and per-item overrides are saved.
    /// </summary>
    public sealed class SlideBlockItemInstance : MediaGroupItemInstance, IDisposable
    {
        public const string MissingTitle = "(Missing slide block)";

        private readonly CompositeDisposable _subscriptions = new();
        private Guid _slideBlockId;

        // The block lives in a library file and saves itself there: showing it never edits the playlist.
        protected override bool ChangesMarkItemModified => false;

        public SlideBlockItemInstance(PlaylistInstance? parentPlaylist) : base(parentPlaylist!)
        {
            var index = Globals.Instance.SlideBlockIndex;
            _subscriptions.Add(
                index.Changed.Merge(index.Registered).Merge(index.Removed)
                    .Where(id => id == SlideBlockId)
                    .ObserveOn(RxSchedulers.MainThreadScheduler)
                    .Subscribe(_ => Resync()));
        }

        /// <summary>Which library block this item shows (the playlist item's own identity is <c>UUID</c>).</summary>
        public Guid SlideBlockId
        {
            get => _slideBlockId;
            set
            {
                if (_slideBlockId == value) return;
                _slideBlockId = value;
                this.RaisePropertyChanged(nameof(SlideBlockId));
                Resync();
            }
        }

        public SlideBlockItem? ResolvedBlock => Globals.Instance.SlideBlockIndex.Resolve(SlideBlockId);

        public bool IsMissing => ResolvedBlock == null;

        /// <summary>Re-reads everything from the shared block and rebuilds this instance's slides.</summary>
        private void Resync()
        {
            this.RaisePropertyChanged(nameof(ResolvedBlock));
            this.RaisePropertyChanged(nameof(IsMissing));

            var block = ResolvedBlock;
            if (block == null)
            {
                Title = MissingTitle;
                if (Items.Count > 0) Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>();
                GenerateSlides();
                SelectedSlideIndex = -1;
                return;
            }

            Title = block.Title;
            IsLooping = block.IsLooping;
            AutoAdvanceTimer = block.AutoAdvanceTimer;
            if (!ReferenceEquals(Items, block.Items)) Items = block.Items;

            var selected = Slides.ElementAtOrDefault(SelectedSlideIndex);
            GenerateSlides();

            // The same slide stays selected, wherever it is now. If it is gone, the index stays, within the list.
            var index = selected == null ? -1 : Slides.IndexOf(selected);
            if (index >= 0) SelectedSlideIndex = index;
            else if (SelectedSlideIndex >= Slides.Count) SelectedSlideIndex = Slides.Count - 1;

            // The block may have lost slides, or hidden the selected one, while it was live.
            if (index < 0 || !ReferenceEquals(selected, _keptLive))
                SlideVisibility.MoveSelectionOffHiddenSlide(this);
        }

        private Slide? _keptLive;

        /// <summary>
        /// Call before hiding from this playlist's slide menu: the slide selected now stays selected even if it is
        /// the one hidden (a change made elsewhere moves the selection off a hidden slide).
        /// </summary>
        internal void KeepSelectedSlideLive() => _keptLive = Slides.ElementAtOrDefault(SelectedSlideIndex);

        public void Dispose()
        {
            _subscriptions.Dispose();
            // The base class hooked the shared block's Items (and timer): let go, or a removed playlist item stays
            // reachable from the block (which lives as long as the index) and keeps reacting to every edit.
            Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>();
            AutoAdvanceTimer = new ItemAutoAdvanceTimer();
        }
    }
}

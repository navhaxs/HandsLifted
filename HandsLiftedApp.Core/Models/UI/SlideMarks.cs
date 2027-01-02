using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia.Threading;
using HandsLiftedApp.Controls.Behaviours;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Models.UI
{
    public enum MarkModifier { None, Ctrl, Shift }

    /// <summary>
    /// The set of slides "marked" (shift/ctrl-clicked) in one media group's thumbnail strip. Marking never changes the
    /// active slide. Marks hold <see cref="Slide"/> references (never indices), belong to exactly one group, and are
    /// pruned when their slide leaves the group (on groups that rebuild their slide objects on every regenerate -
    /// PDF, PowerPoint, Google Slides, online video - that means a regenerate drops them all). They are not undoable
    /// and undo never restores them. UI thread only (an off-thread Slides change of the owner is marshalled).
    /// </summary>
    public sealed class SlideMarks : ReactiveObject, ISlideMarkHost
    {
        /// <summary>The app-wide marks: one group at a time can have marked slides.</summary>
        public static SlideMarks Instance { get; } = new();

        private readonly List<Slide> _marks = new();
        private readonly HashSet<Slide> _markSet = new();
        private MediaGroupItem? _owner;
        private IItemInstance? _ownerInstance;
        private INotifyCollectionChanged? _ownerSlides;
        private INotifyCollectionChanged? _ownerPlaylistItems;
        private MediaGroupItem? _anchorGroup;
        private Slide? _anchor;
        private int _version;

        public SlideMarks() { }

        // Every read first checks that the owning group is still an item of a playlist and drops the marks if not. The
        // eager path (OnPlaylistItemsChanged) normally gets there first; this covers a playlist whose Items collection
        // was replaced wholesale (load), which the subscription cannot see.
        public Guid? OwnerGroupId { get { EnsureAlive(); return _owner?.UUID; } }
        public int Count { get { EnsureAlive(); return _marks.Count; } }
        public bool IsMultiple => Count > 1;

        /// <summary>True while anything is marked: the Clear bar's visibility.</summary>
        public bool HasMarks => Count > 0;

        /// <summary>The Clear bar's text ("1 slide selected" / "N slides selected").</summary>
        public string SelectionLabel => Count == 1 ? "1 slide selected" : $"{Count} slides selected";

        public string DeleteHeader => Count > 1 ? $"Delete {Count} slides" : "Delete item";
        public string DuplicateHeader => Count > 1 ? $"Duplicate {Count} slides" : "Duplicate";
        public string HideHeader => Count > 1 ? $"Hide {Count} slides" : "Hide";
        public string UnhideHeader => Count > 1 ? $"Unhide {Count} slides" : "Unhide";

        /// <summary>Bumped on every change; views listen to PropertyChanged and re-read <see cref="IsMarked"/>.</summary>
        public int Version => _version;

        public bool IsMarked(Slide slide)
        {
            EnsureAlive();
            return _markSet.Contains(slide);
        }

        public void Click(Slide slide, MediaGroupItem group, MarkModifier modifier)
        {
            EnsureAlive();
            if (group is not IItemInstance instance) return;
            var index = instance.Slides.IndexOf(slide);
            if (index < 0) return;

            switch (modifier)
            {
                case MarkModifier.None:
                    Clear();
                    _anchorGroup = group;
                    _anchor = slide;
                    break;

                case MarkModifier.Ctrl:
                    ClearIfOtherOwner(group);
                    if (!_markSet.Contains(slide))
                    {
                        SetOwner(group, instance);
                        _marks.Add(slide);
                        _markSet.Add(slide);
                    }
                    else
                    {
                        _marks.Remove(slide);
                        _markSet.Remove(slide);
                        if (_marks.Count == 0) SetOwner(null, null);
                    }

                    _anchorGroup = group;
                    _anchor = slide;
                    Changed();
                    break;

                case MarkModifier.Shift:
                    ClearIfOtherOwner(group);
                    var from = AnchorIndex(group, instance) ?? index;
                    SetOwner(group, instance);
                    _marks.Clear();
                    _markSet.Clear();
                    for (var i = Math.Min(from, index); i <= Math.Max(from, index); i++)
                    {
                        _marks.Add(instance.Slides[i]);
                        _markSet.Add(instance.Slides[i]);
                    }

                    Changed();
                    break;
            }
        }

        /// <summary>The marked slides (in <c>Slides</c> order) if <paramref name="slide"/> is marked in the group, else just it.</summary>
        public IReadOnlyList<Slide> Resolve(Slide slide, MediaGroupItem group)
        {
            EnsureAlive();
            if (_owner != group || !_markSet.Contains(slide) || group is not IItemInstance instance)
                return new[] { slide };
            return instance.Slides.Where(_markSet.Contains).ToList();
        }

        /// <summary>
        /// The <see cref="Resolve"/>d slides as ascending indices into <c>group.Items</c>. Slides that are no longer in
        /// <c>Slides</c> and indices past the end of <c>Items</c> are dropped.
        /// </summary>
        public IReadOnlyList<int> ResolveIndices(Slide slide, MediaGroupItem group)
        {
            if (group is not IItemInstance instance) return Array.Empty<int>();
            return Resolve(slide, group)
                .Select(s => instance.Slides.IndexOf(s))
                .Where(i => i >= 0 && i < group.Items.Count)
                .OrderBy(i => i)
                .ToList();
        }

        public void Clear()
        {
            var had = _marks.Count > 0 || _owner != null;
            _marks.Clear();
            _markSet.Clear();
            _anchorGroup = null;
            _anchor = null;
            SetOwner(null, null);
            if (had) Changed();
        }

        // ISlideMarkHost: the seam SlideThumbnailBehavior (HandsLiftedApp.Controls, which cannot see Core) calls through.
        bool ISlideMarkHost.CanMark(Item? group) => group is MediaGroupItem and IItemInstance;

        void ISlideMarkHost.Click(Slide slide, MediaGroupItem group, SlideMarkGesture gesture) =>
            Click(slide, group, gesture switch
            {
                SlideMarkGesture.Shift => MarkModifier.Shift,
                SlideMarkGesture.Ctrl => MarkModifier.Ctrl,
                _ => MarkModifier.None,
            });

        private void ClearIfOtherOwner(MediaGroupItem group)
        {
            if (_owner != null && _owner != group) Clear();
        }

        /// <summary>The anchor's index in the group, else the group's active slide, else null.</summary>
        private int? AnchorIndex(MediaGroupItem group, IItemInstance instance)
        {
            if (_anchorGroup == group && _anchor != null)
            {
                var i = instance.Slides.IndexOf(_anchor);
                if (i >= 0) return i;
            }

            var active = instance.SelectedSlideIndex;
            return active >= 0 && active < instance.Slides.Count ? active : null;
        }

        private void SetOwner(MediaGroupItem? group, IItemInstance? instance)
        {
            if (_owner == group) return;
            if (_ownerSlides != null) _ownerSlides.CollectionChanged -= OnSlidesChanged;
            if (_owner != null) _owner.PropertyChanged -= OnOwnerPropertyChanged;
            if (_ownerPlaylistItems != null) _ownerPlaylistItems.CollectionChanged -= OnPlaylistItemsChanged;
            _owner = group;
            _ownerInstance = instance;
            // MediaGroupItemInstance keeps one Slides collection and edits it in place: its CollectionChanged sees
            // every edit. PDF / PowerPoint / Google Slides / online-video groups return a fresh copy per read and
            // build NEW slide objects on every GenerateSlides; for those only PropertyChanged(Slides) is heard.
            _ownerSlides = instance?.Slides;
            _ownerPlaylistItems = group == null ? null : GroupSlideEdits.PlaylistOf(group)?.Items as INotifyCollectionChanged;
            if (_ownerSlides != null) _ownerSlides.CollectionChanged += OnSlidesChanged;
            if (_owner != null) _owner.PropertyChanged += OnOwnerPropertyChanged;
            if (_ownerPlaylistItems != null) _ownerPlaylistItems.CollectionChanged += OnPlaylistItemsChanged;
        }

        /// <summary>
        /// The owner says its Slides changed (raised on every Items edit and every GenerateSlides): prune against
        /// a fresh read. A re-import raises this on the import worker thread, so the prune is marshalled to the UI
        /// thread - it raises PropertyChanged that thumbnails turn into ListBoxItem class changes.
        /// </summary>
        private void OnOwnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(IItemInstance.Slides)) return;
            if (Dispatcher.UIThread.CheckAccess()) PruneFrom(sender);
            else Dispatcher.UIThread.Post(() => PruneFrom(sender));
        }

        private void PruneFrom(object? owner)
        {
            if (owner != null && ReferenceEquals(owner, _owner)) Prune();
        }

        /// <summary>Drops everything (and the subscriptions) once the owning group is no longer in a playlist.</summary>
        private void EnsureAlive()
        {
            if (_owner != null && GroupSlideEdits.PlaylistOf(_owner) == null) Clear();
        }

        private void OnPlaylistItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => EnsureAlive();

        /// <summary>Drops marks whose slide left the group (add, remove, reset); a pure move keeps them all.</summary>
        private void OnSlidesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Move) return;
            Prune();
        }

        private void Prune()
        {
            if (_owner == null || _ownerInstance == null) return;

            var gone = GroupSlideEdits.PlaylistOf(_owner) == null;
            var present = gone ? new HashSet<Slide>() : _ownerInstance.Slides.ToHashSet();
            var before = _marks.Count;
            _marks.RemoveAll(s => !present.Contains(s));
            _markSet.IntersectWith(present);
            if (_anchor != null && _anchorGroup == _owner && !present.Contains(_anchor))
            {
                // a dead anchor ranges like no anchor (AnchorIndex); drop it so it doesn't keep its slide alive
                _anchorGroup = null;
                _anchor = null;
            }

            if (_marks.Count == 0)
            {
                _anchorGroup = null;
                _anchor = null;
                SetOwner(null, null);
                Changed();
            }
            else if (_marks.Count != before)
            {
                Changed();
            }
        }

        private void Changed()
        {
            _version++;
            this.RaisePropertyChanged(nameof(OwnerGroupId));
            this.RaisePropertyChanged(nameof(Count));
            this.RaisePropertyChanged(nameof(IsMultiple));
            this.RaisePropertyChanged(nameof(HasMarks));
            this.RaisePropertyChanged(nameof(SelectionLabel));
            this.RaisePropertyChanged(nameof(DeleteHeader));
            this.RaisePropertyChanged(nameof(DuplicateHeader));
            this.RaisePropertyChanged(nameof(HideHeader));
            this.RaisePropertyChanged(nameof(UnhideHeader));
            this.RaisePropertyChanged(nameof(Version));
        }
    }
}

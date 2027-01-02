using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.ViewModels.Editor
{
    /// <summary>
    /// The rows of the Reflow view: one per slide of <see cref="Group"/>, holding what is typed until it is written.
    /// Rows follow changes to the list of slides and the undo history; after changing a slide's content or hidden flag
    /// any other way, call <see cref="Refresh"/>. UI thread only.
    /// </summary>
    public sealed class ReflowViewModel : ReactiveObject, IDisposable
    {
        private readonly UndoStack _stack;

        // the list subscribed to: closing the block's window gives the group another one
        private readonly INotifyCollectionChanged _items;

        private string _status = "";

        public ReflowViewModel(MediaGroupItem group)
        {
            Group = group;
            _stack = GroupSlideEdits.UndoStackOf(group)
                     ?? throw new ArgumentException("needs a group with an undo stack", nameof(group));
            _items = group.Items;
            _items.CollectionChanged += OnItemsChanged;
            _stack.Stepped += Refresh;
            Refresh();
        }

        public MediaGroupItem Group { get; }

        public ObservableCollection<ReflowRow> Rows { get; } = new();

        public bool IsEmpty => Rows.Count == 0;

        /// <summary>What the last Fit did. Set it after the edit: any later change clears it.</summary>
        public string Status
        {
            get => _status;
            set => this.RaiseAndSetIfChanged(ref _status, value);
        }

        /// <summary>Reads the slides again, keeping unwritten typing.</summary>
        // Incremental: this runs while a box is being typed in, and rebuilding the rows would take its focus.
        public void Refresh()
        {
            Status = "";
            var known = Rows.ToDictionary(r => r.Item);
            var wanted = Group.Items.Select(i => known.TryGetValue(i, out var r) ? r : NewRow(i)).ToList();

            for (var i = Rows.Count - 1; i >= 0; i--)
                if (!wanted.Contains(Rows[i]))
                    Rows.RemoveAt(i);

            for (var i = 0; i < wanted.Count; i++)
            {
                var at = Rows.IndexOf(wanted[i]);
                if (at < 0) Rows.Insert(i, wanted[i]);
                else if (at != i) Rows.Move(at, i);
                wanted[i].Sync(i + 1);
            }

            this.RaisePropertyChanged(nameof(IsEmpty));
        }

        /// <summary>Writes the row's typing to its slide, as one undo step. Nothing to do for a removed slide.</summary>
        public void Commit(ReflowRow row)
        {
            var index = Group.Items.IndexOf(row.Item);
            if (index < 0 || !row.IsDirty) return;
            if (SlideReflow.SetText(Group, index, row.Draft)) Status = "";
            row.Sync(index + 1);
        }

        private ReflowRow NewRow(MediaGroupItem.GroupItem item) => new(item) { Typed = () => Status = "" };

        public void CommitAll()
        {
            foreach (var row in Rows.ToList()) Commit(row);
        }

        public int IndexOf(ReflowRow row) => Rows.IndexOf(row);

        public void Dispose()
        {
            _items.CollectionChanged -= OnItemsChanged;
            _stack.Stepped -= Refresh;
        }

        private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();
    }

    /// <summary>One slide in the Reflow view.</summary>
    public sealed class ReflowRow : ReactiveObject
    {
        private int _number;
        private bool _hasText;
        private bool _isHidden;
        private string _saved = ""; // the slide's text as last read
        private string _draft = "";
        private CustomSlide? _preview;
        private string? _mediaPath;
        private string? _warning;

        internal ReflowRow(MediaGroupItem.GroupItem item) => Item = item;

        public MediaGroupItem.GroupItem Item { get; }

        public int Number
        {
            get => _number;
            private set => this.RaiseAndSetIfChanged(ref _number, value);
        }

        /// <summary>False for a locked row: media, or a custom slide with no main box.</summary>
        public bool HasText
        {
            get => _hasText;
            private set
            {
                if (_hasText == value) return;
                this.RaiseAndSetIfChanged(ref _hasText, value);
                this.RaisePropertyChanged(nameof(Label));
                this.RaisePropertyChanged(nameof(CanAddText));
            }
        }

        public bool IsHidden
        {
            get => _isHidden;
            private set
            {
                if (_isHidden == value) return;
                this.RaiseAndSetIfChanged(ref _isHidden, value);
                this.RaisePropertyChanged(nameof(HideLabel));
            }
        }

        public string HideLabel => IsHidden ? "Show" : "Hide";

        /// <summary>What the text box holds. The slide gets it on <see cref="ReflowViewModel.Commit"/>.</summary>
        /// <summary>Called when the box holds typing the slide does not have yet.</summary>
        internal Action? Typed { get; init; }

        public string Draft
        {
            get => _draft;
            set
            {
                this.RaiseAndSetIfChanged(ref _draft, value ?? "");
                if (IsDirty) Typed?.Invoke();
                UpdatePreview();
            }
        }

        /// <summary>Why the draft is too much for its box (see <see cref="ReflowFit.Warning"/>), or null.</summary>
        public string? Warning
        {
            get => _warning;
            private set
            {
                if (_warning == value) return;
                this.RaiseAndSetIfChanged(ref _warning, value);
                this.RaisePropertyChanged(nameof(HasWarning));
            }
        }

        public bool HasWarning => Warning != null;

        public bool IsDirty => HasText && SlideReflow.Normalize(_draft) != _saved;

        /// <summary>The slide to draw: with the draft in it for a text row. Null for media.</summary>
        public CustomSlide? Preview
        {
            get => _preview;
            private set => this.RaiseAndSetIfChanged(ref _preview, value);
        }

        /// <summary>Null for custom slides.</summary>
        public string? MediaPath
        {
            get => _mediaPath;
            private set
            {
                if (_mediaPath == value) return;
                this.RaiseAndSetIfChanged(ref _mediaPath, value);
                this.RaisePropertyChanged(nameof(Label));
            }
        }

        /// <summary>What a locked row is. Empty for a text row.</summary>
        public string Label => HasText ? ""
            : Item is MediaGroupItem.MediaItem ? $"Media: {Path.GetFileName(MediaPath)}"
            : "Slide without text";

        public bool CanAddText => !HasText && Item is MediaGroupItem.SlideItem;

        internal void Sync(int number)
        {
            var dirty = IsDirty; // before _saved moves on
            var box = SlideReflow.MainBox(Item);
            Number = number;
            IsHidden = Item.IsHidden;
            MediaPath = (Item as MediaGroupItem.MediaItem)?.SourceMediaFilePath;
            HasText = box != null;
            _saved = SlideReflow.Normalize(box?.Text);
            // once written, also drop any \r\n pasted into the box: cursor positions are counted in \n
            if (!dirty || SlideReflow.Normalize(_draft) == _saved) Draft = _saved;
            UpdatePreview();
        }

        // a text row previews a copy holding the draft; a locked custom slide previews itself
        private void UpdatePreview()
        {
            if (Item is not MediaGroupItem.SlideItem slide) return;
            if (!HasText)
            {
                Preview = slide.SlideData;
                Warning = null;
                return;
            }

            // one copy per row, updated in place: its thumbnail follows changes to it
            var preview = Preview == null || ReferenceEquals(Preview, slide.SlideData) ? new CustomSlide() : Preview;
            SlideSnapshot.Of(slide.SlideData).WriteTo(preview);
            SlideReflow.MainBox(preview)!.Text = SlideReflow.Normalize(_draft);
            Preview = preview;
            // the slide's own box, not the copy's: only its words differ
            Warning = ReflowFit.Warning(SlideReflow.MainBox(slide.SlideData)!, _draft);
        }
    }
}

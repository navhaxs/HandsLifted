using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Extensions;
using HandsLiftedApp.Models.PlaylistActions;
using HandsLiftedApp.Models.UI;
using HandsLiftedApp.Utils;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Models
{
    public class PlaylistInstance : Playlist, IDisposable
    {
        private List<IDisposable> _disposables = new();
        private readonly Dictionary<Guid, IDisposable> _designSubscriptions = new();
        private System.Collections.ObjectModel.ObservableCollection<BaseSlideTheme>? _hookedDesigns;

        /// <summary>
        /// Arbiter of <see cref="IsDirty"/>. The change-event paths below only set the flag
        /// optimistically; <see cref="PlaylistDirtyTracker.Refresh"/> confirms it against the saved baseline.
        /// </summary>
        public PlaylistDirtyTracker DirtyTracker { get; }

        /// <summary>
        /// Undo/redo history for edits to this playlist. Replaced implicitly when a new playlist is
        /// created; cleared when a file is loaded into this instance.
        /// </summary>
        public UndoStack UndoStack { get; } = new();

        /// <summary>
        /// Records edits to the playlist's and its items' simple properties (titles, fade durations, theme
        /// assignments, autoplay timers...) as undo steps.
        /// </summary>
        public PlaylistPropertyRecorder PropertyRecorder { get; }

        public PlaylistInstance()
        {
            DirtyTracker = new PlaylistDirtyTracker(this);
            PropertyRecorder = new PlaylistPropertyRecorder(this);

            // The Items setter hooks ItemDataModified, but the default collection assigned by the field
            // initializer never goes through it. Without this, item-data edits on a playlist that never
            // had Items replaced (a new/untitled playlist) never marked it dirty.
            _items.ItemDataModified += OnValueOnItemDataModified;

            // No .ObserveOn(RxSchedulers.MainThreadScheduler) on this chain (SelectedItem /
            // SelectedItemAsIItemInstance / ActiveSlide) -- with it present, the nested WhenAnyValue
            // (x => x.SelectedItemAsIItemInstance.ActiveSlide) tracks the first switch of the outer
            // item but permanently stops tracking further switches, leaving ActiveSlide latched on
            // the previous item. SelectedItemIndex is only ever set from the UI thread already, so
            // dropping the hop is safe.
            _selectedItem = this.WhenAnyValue(
                    x => x.SelectedItemIndex,
                    (int selectedIndex) =>
                    {
                        if (selectedIndex != -1)
                        {
                            var result = Items.ElementAtOrDefault(selectedIndex);
                            if (result != null)
                            {
                                return result;
                            }
                        }

                        return new BlankItem();
                    })
                .ToProperty(this, x => x.SelectedItem);

            this.WhenAnyValue(x => x.SelectedItem).Subscribe((item) =>
            {
                this.RaisePropertyChanged(nameof(ActiveSlide));
            });

            _selectedItemAsIItemInstance = this.WhenAnyValue(
                    x => x.SelectedItemIndex,
                    (int selectedIndex) =>
                    {
                        if (selectedIndex != -1)
                        {
                            var result = Items.ElementAtOrDefault(selectedIndex);
                            if (result is IItemInstance iItemInstance)
                            {
                                return iItemInstance;
                            }
                        }

                        return new BlankItemInstance(this);
                    })
                .ToProperty(this, x => x.SelectedItemAsIItemInstance);

            _activeSlide = this.WhenAnyValue(x => x.SelectedItemAsIItemInstance.ActiveSlide, x => x.PresentationState, x => x.QuickShowItem,
                    (Slide activeSlide, PresentationStateEnum presentationState, Slide? quickShowSlide) =>
                    {
                        switch (presentationState)
                        {
                            case PresentationStateEnum.Slides:
                                return activeSlide;
                            case PresentationStateEnum.Logo:
                                return new LogoSlide();
                            case PresentationStateEnum.Blank:
                                return new BlankSlide();
                            case PresentationStateEnum.QuickShow:
                                return quickShowSlide ?? new BlankSlide();
                        }

                        return activeSlide;
                    })
                .ToProperty(this, x => x.ActiveSlide);

            // TODO: what if the next item changes, without the active slide changing this will never get retriggered...!!
            _nextSlide = this.WhenAnyValue(x => x.ActiveSlide,
                    (Slide activeSlide) =>
                    {
                        SlideReference slideReference = GetNextSlide();
                        return slideReference.Slide;
                    })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.NextSlide);

            var playlistDefaultChanges = this.WhenAnyValue(
                    p => p.DefaultSongThemeId,
                    p => p.DefaultSongMotionThemeId,
                    p => p.DefaultScriptureThemeId)
                .Skip(1)
                .Select(_ => Unit.Default);

            // Deferred so each subscriber picks up the AppPreferences instance current at
            // subscription time (Globals.Instance.AppPreferences is replaced in tests).
            DefaultThemeAssignmentsChanged = Observable.Defer(() =>
            {
                var prefs = Globals.Instance.AppPreferences;
                if (prefs == null) return playlistDefaultChanges;
                var appDefaultChanges = prefs.WhenAnyValue(
                        p => p.DefaultSongThemeId,
                        p => p.DefaultSongMotionThemeId,
                        p => p.DefaultScriptureThemeId)
                    .Skip(1)
                    .Select(_ => Unit.Default);
                return playlistDefaultChanges.Merge(appDefaultChanges);
            });

            if (Design.IsDesignMode)
            {
                return;
            }

            _disposables.Add(MessageBus.Current.Listen<ActionMessage>()
                .Subscribe(x =>
                {
                    switch (x.Action)
                    {
                        case ActionMessage.NavigateSlideAction.NextSlide:
                            NavigateNextSlide();
                            break;
                        case ActionMessage.NavigateSlideAction.PreviousSlide:
                            NavigatePreviousSlide();
                            break;
                        case ActionMessage.NavigateSlideAction.GotoLogo:
                            IsLogo = true;
                            break;
                        case ActionMessage.NavigateSlideAction.GotoBlank:
                            IsBlank = true;
                            break;
                        case ActionMessage.NavigateSlideAction.GotoSlides:
                            PresentationState = PresentationStateEnum.Slides;
                            break;
                    }
                }));

            _disposables.Add(this.WhenAnyValue(p => p.LogoGraphicFile)
                .Throttle(TimeSpan.FromMilliseconds(200), RxSchedulers.TaskpoolScheduler)
                .Subscribe(_ =>
                {
                    if (LogoGraphicFile == "" || LogoGraphicFile == null)
                    {
                        this.RaisePropertyChanged(nameof(LogoBitmap));
                        return;
                    }

                    try
                    {
                        if (File.Exists(LogoGraphicFile) || AssetLoader.Exists(new Uri(LogoGraphicFile)))
                        {
                            this.RaisePropertyChanged(nameof(LogoBitmap));
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug("LogoGraphicFile read failed", ex);
                    }
                }));

            // try load Playlist Logo > Global Logo
            _disposables.Add(
            MessageBus.Current.Listen<AddItemByFilePathMessage>()
                .Subscribe(addItemToPlaylistMessage =>
                {
                    int insertAt = addItemToPlaylistMessage.insertIndex ?? Items.Count;
                    if (insertAt < 0) insertAt = Items.Count;

                    // All the media files of one drop share a single new group, placed where the first of
                    // them was; every other file becomes an item of its own.
                    var newItems = new List<Item>();
                    MediaGroupItem? mediaGroup = null;
                    foreach (var filePath in addItemToPlaylistMessage.filePaths)
                    {
                        string localizedFilePath;
                        try
                        {
                            localizedFilePath = PortableAssetCopier.ImportIntoMediaLibrary(
                                filePath, Globals.Instance.AppPreferences?.MediaLibraryPath);
                        }
                        catch (MediaLibraryNotConfiguredException ex)
                        {
                            Log.Warning(ex, "Cannot add {FilePath}: Media Library not configured", filePath);
                            GoogleSlidesReauthWindow.ShowError("Media Library Not Configured", ex.Message);
                            continue;
                        }

                        var newItem = CreateItem.GenerateItem(localizedFilePath);
                        if (newItem == null) continue;

                        // exact type: slide blocks, PDFs etc. derive from MediaGroupItem but stay separate
                        if (newItem.GetType() == typeof(MediaGroupItem))
                        {
                            var media = (MediaGroupItem)newItem;
                            if (mediaGroup != null)
                            {
                                foreach (var groupItem in media.Items) mediaGroup.Items.Add(groupItem);
                                mediaGroup.Title = "New media group";
                                continue;
                            }

                            mediaGroup = media;
                        }

                        newItems.Add(newItem);
                    }

                    // One drop of several files is one undo step. (Files already copied into the media
                    // library stay there on undo - undo reverts the playlist, not the file system.)
                    using var undoStep = UndoStack.BeginTransaction(newItems.Count == 1 ? "Add Item" : "Add Items");
                    for (var i = 0; i < newItems.Count; i++)
                    {
                        var newItemInstance = ItemInstanceFactory.ToItemInstance(newItems[i], this);
                        UndoStack.Execute(new InsertPlaylistItemAction(this, newItemInstance, insertAt + i));

                        if (newItemInstance is IItemSyncable instance)
                        {
                            instance.Sync();
                        }
                    }

                    MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = insertAt });

                }));

            _logoBitmap = this.WhenAnyValue(p => p.LogoGraphicFile)
                .Throttle(TimeSpan.FromMilliseconds(200), RxSchedulers.TaskpoolScheduler)
                .SelectMany(async x =>
                {
                    if (string.IsNullOrEmpty(x))
                    {
                        return null;
                    }

                    try
                    {
                        if (File.Exists(x) || AssetLoader.Exists(new Uri(x)))
                        {
                            return await BitmapLoader.LoadBitmapAsync(x);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Debug("LogoGraphicFile read failed", ex);
                    }

                    return null;
                })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.LogoBitmap);

            _stageDisplaySlideCountText = this.WhenAnyValue(s => s.SelectedItemAsIItemInstance.SelectedSlideIndex,
                    s => s.SelectedItemAsIItemInstance.Slides.Count, ((i, i1) => $"Slide {i + 1}/{i1}"))
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.StageDisplaySlideCountText);

            _disposables.Add(MessageBus.Current.Listen<NavigateToSlideReferenceAction>()
                    .Subscribe(action => NavigateToReference(action.SlideReference)));

            this.WhenAnyValue(p => p.Items)
                .Subscribe(items =>
                {
                    items.CollectionChanged -= OnItemsCollectionChanged;
                    items.CollectionChanged += OnItemsCollectionChanged;
                    PropertyRecorder.ResyncItems(items);
                });

            _disposables.Add(this.WhenAnyValue(p => p.Designs)
                .Subscribe(designs =>
                {
                    if (_hookedDesigns != null) _hookedDesigns.CollectionChanged -= OnDesignsCollectionChanged;
                    designs.CollectionChanged -= OnDesignsCollectionChanged;
                    designs.CollectionChanged += OnDesignsCollectionChanged;
                    _hookedDesigns = designs;
                    foreach (var sub in _designSubscriptions.Values) sub.Dispose();
                    _designSubscriptions.Clear();
                    foreach (var theme in designs) SubscribeToDesignChanges(theme);
                }));

            this.WhenAnyValue(
                    p => p.Title,
                    p => p.LogoGraphicFile,
                    p => p.Items,
                    p => p.DefaultSongThemeId,
                    p => p.DefaultSongMotionThemeId,
                    p => p.DefaultScriptureThemeId)
                .Skip(1) // skip initial value on subscribe: constructing a playlist is not an edit
                .Subscribe(_ =>
                {
                    IsDirty = true;
                    Log.Verbose("Playlist changed: {Title}", Title);
                    Changed?.Invoke(this, EventArgs.Empty);
                });

            this.WhenAnyValue(p => p.SlideTransitionDurationMs)
                .Skip(1) // skip initial value on subscribe
                .Subscribe(_ =>
                {
                    IsDirty = true;
                    Changed?.Invoke(this, EventArgs.Empty);
                });

            _disposables.Add(MessageBus.Current.Listen<OnTimerEnabledToggleEvent>().Subscribe(mwvm =>
            {
                var selectedItem = SelectedItem?.GetAsIItemInstance();
                if (selectedItem != null)
                {
                    Dispatcher.UIThread.InvokeAsync(() => AutoAdvanceTimer.OnSlideNavigation(selectedItem));
                }
            }));
        }

        public IObservable<Unit> DefaultThemeAssignmentsChanged { get; }

        private readonly System.Reactive.Subjects.Subject<Unit> _themeLibraryChanged = new();

        /// <summary>
        /// Emits when a theme is added to or removed from <see cref="Designs"/> (including undoing a delete, which
        /// puts back a new theme object with the old Id). Anything holding a resolved theme must look it up again:
        /// a slide still pointing at a deleted theme would keep drawing with it, and one pointing at a theme that was
        /// restored would keep the stale copy, so edits to the restored theme would never reach it.
        /// </summary>
        public IObservable<Unit> ThemeLibraryChanged => _themeLibraryChanged;

        public Guid? EffectiveDefaultSongThemeId =>
            DefaultSongThemeId ?? Globals.Instance.AppPreferences?.DefaultSongThemeId;

        public Guid? EffectiveDefaultSongMotionThemeId =>
            DefaultSongMotionThemeId ?? Globals.Instance.AppPreferences?.DefaultSongMotionThemeId;

        public Guid? EffectiveDefaultScriptureThemeId =>
            DefaultScriptureThemeId ?? Globals.Instance.AppPreferences?.DefaultScriptureThemeId;

        public BaseSlideTheme ResolveSongTheme(Guid explicitDesignId, bool hasMotionBackground)
        {
            if (explicitDesignId != Guid.Empty)
            {
                var explicitTheme = Designs.FirstOrDefault(d => d.Id == explicitDesignId);
                if (explicitTheme != null) return explicitTheme;
            }

            var defaultId = hasMotionBackground ? EffectiveDefaultSongMotionThemeId : EffectiveDefaultSongThemeId;
            var byDefault = defaultId.HasValue ? Designs.FirstOrDefault(d => d.Id == defaultId.Value) : null;
            return byDefault ?? Globals.Instance.AppPreferences?.DefaultTheme ?? new BaseSlideTheme();
        }

        public BaseSlideTheme ResolveScriptureTheme(Guid explicitDesignId)
        {
            if (explicitDesignId != Guid.Empty)
            {
                var explicitTheme = Designs.FirstOrDefault(d => d.Id == explicitDesignId);
                if (explicitTheme != null) return explicitTheme;
            }

            var defaultId = EffectiveDefaultScriptureThemeId;
            var byDefault = defaultId.HasValue ? Designs.FirstOrDefault(d => d.Id == defaultId.Value) : null;
            return byDefault ?? Globals.Instance.AppPreferences?.DefaultTheme ?? new BaseSlideTheme();
        }

        public void UpdateIndexes()
        {
            foreach (var (item, index) in Items.WithIndex())
            {
                item.Index = index;
            }
            SelectedItemIndex = SelectedItem == null ? -1 : Items.IndexOf(SelectedItem);
        }

        public void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            UpdateIndexes();
            if (e.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
                AutoAdvanceTimer.OnItemsRemoved(e.OldItems);

            // keep the undo property recorder watching exactly the items that are in the playlist
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                PropertyRecorder.ResyncItems(Items);
            }
            else
            {
                if (e.OldItems != null) foreach (Item old in e.OldItems) PropertyRecorder.DetachItem(old);
                if (e.NewItems != null) foreach (Item added in e.NewItems) PropertyRecorder.AttachItem(added);
            }
            IsDirty = true;
            Log.Verbose("Playlist items collection changed");
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void OnDesignsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Log.Verbose("Playlist designs collection changed");
            Changed?.Invoke(this, EventArgs.Empty);
            if (e.NewItems != null)
                foreach (BaseSlideTheme theme in e.NewItems)
                    SubscribeToDesignChanges(theme);
            if (e.OldItems != null)
                foreach (BaseSlideTheme theme in e.OldItems)
                    UnsubscribeFromDesignChanges(theme);

            if (e.Action != NotifyCollectionChangedAction.Move)
                _themeLibraryChanged.OnNext(Unit.Default);
        }

        private void SubscribeToDesignChanges(BaseSlideTheme theme)
        {
            if (_designSubscriptions.ContainsKey(theme.Id)) return;
            if (theme.Id == Globals.Instance.AppPreferences?.DefaultTheme?.Id) return;
            _designSubscriptions[theme.Id] = theme.Changed
                .Subscribe(_ => Changed?.Invoke(this, EventArgs.Empty));
        }

        private void UnsubscribeFromDesignChanges(BaseSlideTheme theme)
        {
            if (_designSubscriptions.TryGetValue(theme.Id, out var sub))
            {
                sub.Dispose();
                _designSubscriptions.Remove(theme.Id);
            }
        }

        private PlaylistItemInstanceCollection<Item> _items = new();

        public new PlaylistItemInstanceCollection<Item> Items
        {
            get => _items;
            set
            {
                // detach from the collection being replaced so a discarded list can't keep flagging us
                _items.ItemDataModified -= OnValueOnItemDataModified;
                value.ItemDataModified -= OnValueOnItemDataModified;
                this.RaiseAndSetIfChanged(ref _items, value);
                UpdateIndexes();
                value.ItemDataModified += OnValueOnItemDataModified;
            }
        }

        public event EventHandler? Changed;

        private void OnValueOnItemDataModified(object? sender, EventArgs args)
        {
            IsDirty = true;
            Log.Verbose("Playlist item data modified");
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public AutoAdvanceTimerController AutoAdvanceTimer { get; init; } = new();

        private DateTime? _lastSaved;

        public DateTime? LastSaved
        {
            get => _lastSaved;
            set => this.RaiseAndSetIfChanged(ref _lastSaved, value);
        }

        private string? _playlistFilePath = null;

        public string? PlaylistFilePath
        {
            get => _playlistFilePath;
            set => this.RaiseAndSetIfChanged(ref _playlistFilePath, value);
        }

        private int? _activeItemInsertIndex = null;

        /// <summary>
        /// Index of where to insert the item of the active Add Button window
        /// </summary>
        public int? ActiveItemInsertIndex
        {
            get => _activeItemInsertIndex;
            set => this.RaiseAndSetIfChanged(ref _activeItemInsertIndex, value);
        }

        private bool _isDirty = false;

        /// <summary>
        /// File dirty bit = document has pending updates that are unsaved to disk.
        /// Change events set this optimistically; <see cref="DirtyTracker"/> is the authority and
        /// the only thing that should clear it.
        /// </summary>
        public bool IsDirty
        {
            get => _isDirty;
            set => this.RaiseAndSetIfChanged(ref _isDirty, value);
        }

        private bool _isPlaylistLoading = false;

        public bool IsPlaylistLoading
        {
            get => _isPlaylistLoading;
            set => this.RaiseAndSetIfChanged(ref _isPlaylistLoading, value);
        }

        private string _playlistWorkingDirectory = @"VisionScreensUserData\";

        public string PlaylistWorkingDirectory
        {
            get => _playlistWorkingDirectory;
            set => this.RaiseAndSetIfChanged(ref _playlistWorkingDirectory, value);
        }

        private int _selectedIndex = -1;

        public int SelectedItemIndex
        {
            get => _selectedIndex;
            set => this.RaiseAndSetIfChanged(ref _selectedIndex, value);
        }

        private readonly ObservableAsPropertyHelper<Item?> _selectedItem;
        private readonly ObservableAsPropertyHelper<IItemInstance?> _selectedItemAsIItemInstance;

        public Item? SelectedItem
        {
            get => _selectedItem.Value;
        }

        public IItemInstance? SelectedItemAsIItemInstance
        {
            get => _selectedItemAsIItemInstance.Value;
        }

        public double GetEffectiveTransitionDurationMs(Item? item) =>
            item?.SlideTransitionDurationMs ?? SlideTransitionDurationMs;

        private Slide? _quickShowItem;
        public Slide? QuickShowItem
        {
            
            get => _quickShowItem;
            set => this.RaiseAndSetIfChanged(ref _quickShowItem, value);
        }

        private ObservableAsPropertyHelper<Slide> _activeSlide;

        public Slide ActiveSlide
        {
            get => _activeSlide.Value;
        }

        private ObservableAsPropertyHelper<Slide> _nextSlide;

        public Slide NextSlide
        {
            get => _nextSlide.Value;
        }

        private PresentationStateEnum _presentationState = PresentationStateEnum.Slides;

        public PresentationStateEnum PresentationState
        {
            get => _presentationState;
            set
            {
                this.RaiseAndSetIfChanged(ref _presentationState, value);
                this.RaisePropertyChanged(nameof(IsLogo));
                this.RaisePropertyChanged(nameof(IsBlank));
                this.RaisePropertyChanged(nameof(IsQuickShow));
            }
        }

        public enum PresentationStateEnum
        {
            Slides,
            Logo,
            Blank,
            QuickShow
        }

        public bool IsLogo
        {
            get => PresentationState == PresentationStateEnum.Logo;
            set
            {
                // The Logo/Blank RadioButtons bind two-way to IsLogo/IsBlank and share a group, so checking one
                // un-checks the other and writes false back here. That must not clobber the state the other just set.
                if (!value && PresentationState != PresentationStateEnum.Logo) return;
                if (value) AutoAdvanceTimer.Timer.Stop(true);
                // Through PresentationState so IsLogo/IsBlank/IsQuickShow change notifications fire: a change that
                // starts elsewhere (WebSocket, F1/F12) has to update the radio buttons too.
                PresentationState = value ? PresentationStateEnum.Logo : PresentationStateEnum.Slides;
            }
        }

        public bool IsBlank
        {
            get => PresentationState == PresentationStateEnum.Blank;
            set
            {
                // See IsLogo: ignore the write-back from a radio button that was un-checked by its sibling.
                if (!value && PresentationState != PresentationStateEnum.Blank) return;
                if (value) AutoAdvanceTimer.Timer.Stop(true);
                PresentationState = value ? PresentationStateEnum.Blank : PresentationStateEnum.Slides;
            }
        }

        public bool IsQuickShow
        {
            get => PresentationState == PresentationStateEnum.QuickShow;
            set => this.RaiseAndSetIfChanged(ref _presentationState,
                value ? PresentationStateEnum.QuickShow : PresentationStateEnum.Slides, nameof(PresentationState));
        }
        
        public void NavigateNextSlide()
        {
            if (PresentationState != PresentationStateEnum.Slides)
            {
                PresentationState = PresentationStateEnum.Slides;
                return;
            }

            SlideReference slideReference = GetNextSlide();

            // the next slide is NEVER itemIndex > -1
            // that -1 is however used for StageDisplay and Previews
            if (slideReference.ItemIndex > -1)
            {
                NavigateToReference(slideReference);
            }
        }

        public void NavigatePreviousSlide()
        {
            if (PresentationState != PresentationStateEnum.Slides)
            {
                PresentationState = PresentationStateEnum.Slides;
                return;
            }

            SlideReference slideReference = GetPreviousSlide();
            NavigateToReference(slideReference);
        }

        public void NavigateToReference(SlideReference slideReference)
        {
            if (slideReference is { ItemUUID: not null, ItemIndex: null })
            {
                var lookup = Items.FirstOrDefault(x => x.UUID == slideReference.ItemUUID)?.Index ?? null;
                if (lookup != null)
                {
                    slideReference.ItemIndex = lookup;
                }
            }
            
            var nextItemIndex = slideReference.ItemIndex ?? SelectedItemIndex;// TODO SelectedItemIndex is -1

            if (nextItemIndex < 0 || nextItemIndex >= Items.Count)
            {
                return;
            }

            var targetItemInstance = Items[nextItemIndex] as IItemInstance;

            // a hidden slide can't be navigated to (a stale click, a remote-control request, ...)
            if (slideReference.SlideIndex is { } requestedSlideIndex && targetItemInstance != null &&
                targetItemInstance.Slides.ElementAtOrDefault(requestedSlideIndex)?.IsHidden == true)
            {
                return;
            }

            // Re-clicking the already-active slide leaves SelectedItemIndex/SelectedSlideIndex
            // unchanged, so the ActiveSlide OAPH chain below would no-op (it's reference-equality
            // gated - see CLAUDE.md's "reassigning a property doesn't always trigger a re-render"
            // note). If the slide was edited since it went live, Cached is null (the same
            // "needs re-render" signal ScriptureItemInstance/SongItemInstance already use), so
            // force the live/projector canvases to re-pull the current slide state. If nothing
            // changed, do nothing.
            // After a Sync the old live slide is held (see SyncSlideHold), so even the same index is a real change.
            var targetHold = targetItemInstance as ISlideHoldable;
            var isAlreadyActiveSlide = targetHold?.HeldSlide == null
                && nextItemIndex == SelectedItemIndex
                && (slideReference.SlideIndex == null || targetItemInstance?.SelectedSlideIndex == slideReference.SlideIndex);
            if (isAlreadyActiveSlide)
            {
                if (ActiveSlide.GetAsISlideInstance() is { Cached: null })
                {
                    this.RaisePropertyChanged(nameof(ActiveSlide));
                }

                return;
            }

            var lastSelectedItemIndex = SelectedItemIndex; // TODO this can be wrong

            IItemInstance? currentItemInstance = null;
            if (slideReference.SlideIndex != null && targetItemInstance != null)
            {
                currentItemInstance = targetItemInstance;
                targetItemInstance.SelectedSlideIndex = (int)slideReference.SlideIndex;
            }

            SelectedItemIndex = nextItemIndex;

            // navigating into the item releases the slide held across a Sync (after the index is set, so the
            // item's active slide changes once, straight to the chosen slide)
            if (targetHold != null) targetHold.HeldSlide = null;

            if (lastSelectedItemIndex != nextItemIndex && lastSelectedItemIndex > -1 &&
                Items.ElementAtOrDefault(lastSelectedItemIndex) != null)
            {
                // deselect the slide within the previous item
                var lastBaseItemInstance = Items[lastSelectedItemIndex];
                if (lastBaseItemInstance is IItemInstance itemInstance)
                    itemInstance.SelectedSlideIndex = -1;
                if (lastBaseItemInstance is ISlideHoldable lastHoldable) lastHoldable.HeldSlide = null;
            }

            // lastly clear LOGO
            if (PresentationState != PresentationStateEnum.Slides)
            {
                // prevents a flicker if switching from LOGO (active) -> changing to a different slide
                Dispatcher.UIThread.InvokeAsync(() =>
                {
                    PresentationState = PresentationStateEnum.Slides;
                });
            }

            Log.Verbose("NavigateToReference {SlideReference}", slideReference);

            // MessageBus.Current.SendMessage(new ActiveSlideChangedMessage());

            AutoAdvanceTimer.OnSlideNavigation(currentItemInstance);
        }

        public SlideReference GetNextSlide(bool allowItemLookAhead = true)
        {
            // Hidden slides are skipped everywhere below (SlideVisibility). The next visible slide after the
            // current one is looked up once; it also covers a live slide that was hidden after it went live.
            var selectedSlides = SelectedItem == null || SelectedItem is BlankItem || SelectedItemAsIItemInstance == null
                ? null
                : SelectedItem.GetAsIItemInstance().Slides;
            var nextVisibleInItem = selectedSlides == null
                ? -1
                : SlideVisibility.NextVisibleIndex(selectedSlides, SelectedItemAsIItemInstance!.SelectedSlideIndex, +1, false);

            // if no selected item, attempt to select the first item
            if (SelectedItem == null || SelectedItem is BlankItem)
            {
                int nextNavigatableItemIndex = getNextNavigatableItem(SelectedItemIndex);
                if (nextNavigatableItemIndex != -1)
                {
                    // select first visible slide of this next item
                    return FirstVisibleSlideOf(nextNavigatableItemIndex);
                }
            }
            // for selected item, attempt to navigate slide forwards (unless at last visible slide of this item)
            else if (nextVisibleInItem >= 0)
            {
                return new SlideReference()
                {
                    Slide = selectedSlides![nextVisibleInItem],
                    SlideIndex = nextVisibleInItem,
                    ItemIndex = SelectedItemIndex
                };
            }
            // for selected item, if slide group that is loopable, then loop back to first visible slide of this item
            else if (SelectedItem is SlidesGroupItem &&
                     ((SlidesGroupItem)SelectedItem).IsLooping == true &&
                     selectedSlides != null &&
                     SlideVisibility.FirstVisibleIndex(selectedSlides) >= 0)
            {
                var nextSlideIndex = SlideVisibility.FirstVisibleIndex(selectedSlides);
                return new SlideReference()
                {
                    Slide = selectedSlides[nextSlideIndex],
                    SlideIndex = nextSlideIndex,
                    ItemIndex = SelectedItemIndex
                };
            }
            // else attempt to navigate to next item
            else if (allowItemLookAhead)
            {
                int nextNavigatableItemIndex = getNextNavigatableItem(SelectedItemIndex);

                if (nextNavigatableItemIndex != -1)
                {
                    // select first visible slide of this next item
                    return FirstVisibleSlideOf(nextNavigatableItemIndex);
                }
            }

            // no more next slide.
            // NOTE: do not want to navigate to "unselected" as this actually goes back to initial slide before all items!!
            return new SlideReference()
            {
                Slide = null,
                SlideIndex = null,
                ItemIndex = -1
            };
        }

        private int getNextNavigatableItem(int startIdx)
        {
            for (int idx = startIdx + 1; idx < Items.Count; idx++)
            {
                Item? item = Items[idx];
                IItemInstance? itemInstance = item.GetAsIItemInstance();
                if (itemInstance != null && SlideVisibility.HasVisible(itemInstance.Slides))
                {
                    return idx;
                }
            }

            return -1;
        }

        /// <summary>Reference to the first visible slide of the item at <paramref name="itemIndex"/> (which must have one).</summary>
        private SlideReference FirstVisibleSlideOf(int itemIndex)
        {
            var slides = Items[itemIndex].GetAsIItemInstance().Slides;
            var slideIndex = SlideVisibility.FirstVisibleIndex(slides);
            return new SlideReference()
            {
                Slide = slides.ElementAtOrDefault(slideIndex),
                SlideIndex = slideIndex,
                ItemIndex = itemIndex
            };
        }

        public SlideReference GetPreviousSlide()
        {
            // if no selected item, cannot go further back, so do nothing 
            if (SelectedItem == null || SelectedItem is BlankItem)
            {
                return new SlideReference()
                {
                    Slide = null,
                    SlideIndex = null,
                    ItemIndex = -1
                };
            }
            // Hidden slides are skipped (SlideVisibility); this also covers a live slide hidden after it went live.
            var selectedSlides = SelectedItemAsIItemInstance == null ? null : SelectedItem.GetAsIItemInstance().Slides;
            var previousVisibleInItem = selectedSlides == null
                ? -1
                : SlideVisibility.NextVisibleIndex(selectedSlides, SelectedItemAsIItemInstance!.SelectedSlideIndex, -1, false);

            // for selected item, attempt to navigate slide backwards within the item
            // (unless at first visible slide)
            if (previousVisibleInItem >= 0)
            {
                return new SlideReference()
                {
                    Slide = selectedSlides![previousVisibleInItem],
                    SlideIndex = previousVisibleInItem,
                    ItemIndex = SelectedItemIndex
                };
            }
            // for selected item, if slide group that is loopable, then loop back to last visible slide of this item
            else if (SelectedItem is SlidesGroupItem &&
                     ((SlidesGroupItem)SelectedItem).IsLooping == true &&
                     selectedSlides != null &&
                     SlideVisibility.LastVisibleIndex(selectedSlides) >= 0)
            {
                var nextSlideIndex = SlideVisibility.LastVisibleIndex(selectedSlides);
                return new SlideReference()
                {
                    Slide = selectedSlides[nextSlideIndex],
                    SlideIndex = nextSlideIndex,
                    ItemIndex = SelectedItemIndex
                };
            }

            // else attempt to navigate item backwards to last visible slide of previous item
            int previousNavigatableItemIndex = getPreviousNavigatableItem(SelectedItemIndex);
            if (previousNavigatableItemIndex != -1)
            {
                var previousSlides = Items[previousNavigatableItemIndex].GetAsIItemInstance().Slides;
                var nextSlideIndex = SlideVisibility.LastVisibleIndex(previousSlides);

                return new SlideReference()
                {
                    Slide = previousSlides.ElementAtOrDefault(nextSlideIndex),
                    SlideIndex = nextSlideIndex,
                    ItemIndex = previousNavigatableItemIndex
                };
            }

            // else no item to navigate backwards to, so deselect current item and its slide
            // i.e. puts the cursor before the first item
            return new SlideReference()
            {
                Slide = null,
                SlideIndex = null,
                ItemIndex = -1
            };
        }

        private int getPreviousNavigatableItem(int startIdx)
        {
            for (int idx = startIdx - 1; idx >= 0; idx--)
            {
                Item item = Items[idx];
                IItemInstance? itemInstance = item.GetAsIItemInstance();
                if (itemInstance != null && SlideVisibility.HasVisible(itemInstance.Slides))
                {
                    return idx;
                }
            }

            return -1;
        }

        #region CachedBitmaps

        private ObservableAsPropertyHelper<Bitmap?> _logoBitmap;
        public Bitmap? LogoBitmap => _logoBitmap.Value;

        #endregion

        private readonly ObservableAsPropertyHelper<string?> _stageDisplaySlideCountText;

        public string? StageDisplaySlideCountText
        {
            get => _stageDisplaySlideCountText.Value;
        }

        public void Dispose()
        {
            DisposeSlideRenderResources(Items);

            PropertyRecorder.Dispose();
            AutoAdvanceTimer.Dispose();
            _selectedItem.Dispose();
            _selectedItemAsIItemInstance.Dispose();
            _activeSlide.Dispose();
            _nextSlide.Dispose();
            foreach (var disposable in _disposables)
            {
                disposable.Dispose();
            }
            if (_hookedDesigns != null)
            {
                _hookedDesigns.CollectionChanged -= OnDesignsCollectionChanged;
                _hookedDesigns = null;
            }
            foreach (var sub in _designSubscriptions.Values)
            {
                sub.Dispose();
            }
            _designSubscriptions.Clear();
        }

        /// <summary>
        /// Releases the native-backed render resources (rendered slide bitmaps, mpv event
        /// subscriptions) held by a set of items before the items themselves are dropped -
        /// e.g. before replacing Playlist.Items with a fresh collection, or before discarding
        /// the whole PlaylistInstance. Without this, those resources only get reclaimed when
        /// their finalizers eventually run, so native memory lags well behind managed GC across
        /// playlist loads/switches.
        /// </summary>
        public static void DisposeSlideRenderResources(IEnumerable<Item> items)
        {
            foreach (var item in items)
            {
                var itemInstance = item.GetAsIItemInstance();
                if (itemInstance == null) continue;

                foreach (var slide in itemInstance.Slides)
                {
                    if (slide is ISlideInstance { } si)
                    {
                        // ImageSlideInstance.Cached comes from the shared, path-keyed, refcounted
                        // BitmapLoader.Cache (see ImageSlideInstance.Dispose(), invoked via the
                        // IDisposable branch below) - disposing it directly here, instead of
                        // releasing its tracked lease, would defeat that refcounting and risk an
                        // ObjectDisposedException for any other slide still referencing the same
                        // image. Thumbnail is always this slide's own private, non-shared bitmap
                        // regardless of slide type, so it's always safe to dispose directly.
                        //
                        // The views are still up at this point, so both properties are cleared first:
                        // an Image left bound to a disposed bitmap throws on its next layout pass.
                        var cached = si.Cached;
                        var thumbnail = si.Thumbnail;
                        si.Cached = null;
                        si.Thumbnail = null;
                        if (slide is not ImageSlideInstance)
                        {
                            cached?.Dispose();
                        }
                        thumbnail?.Dispose();
                    }

                    if (slide is IDisposable disposableSlide)
                    {
                        disposableSlide.Dispose();
                    }
                }

                // Dispose the item instance itself (e.g. SongItemInstance's SongChanged
                // subscription) - not just its slides' render resources. This path (whole-
                // playlist replace/discard) never raises the collection-removal events that
                // PlaylistItemInstanceCollection.UnregisterItem relies on for the same teardown,
                // so it needs to happen here too. Safe to run alongside that other path since
                // IDisposable.Dispose() is idempotent by convention.
                if (itemInstance is IDisposable disposableItem)
                {
                    disposableItem.Dispose();
                }
            }
        }
    }
}
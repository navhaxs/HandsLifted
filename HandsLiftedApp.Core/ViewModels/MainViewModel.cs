using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ByteSizeLib;
using Config.Net;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.RuntimeData.Slides;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels.AddItem;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Core.Views.Editors;
using MediaGroupItemEditor = HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor.MediaGroupItemEditor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Data.SlideTheme;
using ReactiveUI;
using Serilog;
using Item = HandsLiftedApp.Data.Models.Items.Item;

namespace HandsLiftedApp.Core.ViewModels;

public class MainViewModel : ViewModelBase
{
    private const int MAX_RECENT_PLAYLISTS = 5;
    private const int AUTOSAVE_INTERVAL_SECONDS = 30;
    private const int AUTOSAVE_CHANGE_DEBOUNCE_SECONDS = 2;
    private const int DIRTY_REFRESH_DEBOUNCE_MS = 400;

    public IMySettings settings;

    public bool AutoSaveEnabled
    {
        get => settings?.AutoSaveEnabled ?? false;
        set
        {
            if (settings == null || settings.AutoSaveEnabled == value) return;
            settings.AutoSaveEnabled = value;
            this.RaisePropertyChanged();
            if (value) AutoSaveNow("enabled");
        }
    }

    /// <summary>
    /// Saves the open playlist over its file if auto-save is on. Best effort: failures are logged,
    /// not shown, and leave <c>IsDirty</c> set so the normal unsaved-changes prompts still apply.
    /// UI thread only.
    /// </summary>
    public void AutoSaveNow(string reason)
    {
        if (!AutoSaveEnabled) return;
        try
        {
            PlaylistDocumentService.AutoSaveToFile(Playlist);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[DOC] Autosave failed ({Reason})", reason);
        }
    }

    private bool _autoSaveInFlight;

    /// <summary>
    /// Like <see cref="AutoSaveNow"/> but the disk I/O runs off the UI thread, so a slow or stalled
    /// drive can't freeze the app. Used for the periodic/change autosaves; if one is still running
    /// the call is skipped (the next tick retries). UI thread only.
    /// </summary>
    public async void AutoSaveInBackground(string reason)
    {
        if (!AutoSaveEnabled || _autoSaveInFlight) return;
        _autoSaveInFlight = true;
        try
        {
            await PlaylistDocumentService.AutoSaveToFileAsync(Playlist);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[DOC] Autosave failed ({Reason})", reason);
        }
        finally
        {
            _autoSaveInFlight = false;
        }
    }

    public LibraryViewModel LibraryViewModel { get; init; }

    public AddItemViewModel AddItemViewModel { get; init; }

    public MainViewModel()
    {
        LibraryViewModel = new LibraryViewModel();
        AddItemViewModel = new AddItemViewModel(LibraryViewModel);

        if (Design.IsDesignMode)
        {
            Playlist = new PlaylistInstance();
            Playlist.Items.Add(new SectionHeadingItem());
            Playlist.Items.Add(new LogoItemInstance(Playlist));
            Playlist.Items.Add(new SongItemInstance(Playlist));
            Playlist.Items.Add(new LogoItemInstance(Playlist));
            Playlist.Items.Add(new SectionHeadingItem());
            Playlist.Items.Add(new SongItemInstance(Playlist));
            Playlist.Items.Add(new SectionHeadingItem());
            Playlist.Items.Add(new MediaGroupItemInstance(Playlist));
            Playlist.Designs.Add(Globals.Instance.AppPreferences?.DefaultTheme ?? new BaseSlideTheme() { Name = "Default" });

            LibraryViewModel.ReloadLibraries();

            return;
        }

        settings = new ConfigurationBuilder<IMySettings>()
            .UseJsonFile(Constants.USER_CONFIG_FILEPATH)
            .Build();

        // The ShowOpenFileDialog interaction requests the UI to show the file open dialog.
        ShowOpenFileDialog = new Interaction<FilePickerOpenOptions?, IReadOnlyList<IStorageFile>?>();

        SlideSplitFromHere = ReactiveCommand.CreateFromTask<object>(async (object x) =>
        {
            if (x is ReadOnlyCollection<object> parameters)
            {
                try
                {
                    // todo edge cases: active selected index?

                    Slide slide = (Slide)parameters.ElementAt(0);
                    MediaGroupItemInstance currentItem = (MediaGroupItemInstance)parameters.ElementAt(1);

                    MediaGroupItemInstance newSlidesGroupItem = currentItem.slice(currentItem._Slides.IndexOf(slide));

                    if (newSlidesGroupItem != null)
                        Playlist.Items.Insert(Playlist.Items.IndexOf(currentItem) + 1, newSlidesGroupItem);
                }
                catch (Exception e)
                {
                    Log.Error(e.Message);
                }
            }
        });

        DeleteSlideCommand = ReactiveCommand.CreateFromTask<object>(async (object x) =>
        {
            if (x is ReadOnlyCollection<object> parameters)
            {
                try
                {
                    Slide slide = (Slide)parameters.ElementAt(0);
                    object groupItem = parameters.ElementAt(1);

                    if (groupItem is MediaGroupItem group and IItemInstance)
                    {
                        // The marked slides if this one is marked, else just this one. One undo step; rebuilds the
                        // slides and keeps the selected slide selected (unless it was among those deleted).
                        var indices = SlideMarks.Instance.ResolveIndices(slide, group);
                        if (indices.Count > 0)
                        {
                            if (group is SlideBlockItemInstance block) SlideBlockEdits.Delete(block, indices);
                            else GroupSlideEdits.RemoveRange(group, indices, indices.Count > 1 ? "Delete Slides" : "Delete Slide");
                            SlideMarks.Instance.Clear();
                        }
                    }
                }
                catch (Exception e)
                {
                    Log.Error(e.Message);
                }
            }
        });

        ToggleSlideHiddenCommand = ReactiveCommand.Create<object>(x =>
        {
            if (x is not ReadOnlyCollection<object> parameters) return;
            try
            {
                var slide = (Slide)parameters.ElementAt(0);
                if (parameters.ElementAt(1) is not MediaGroupItem group || group is not IItemInstance) return;

                // The clicked slide decides the direction for every marked slide (the menu showed "Hide" or "Unhide"
                // for it); one undo step.
                var indices = SlideMarks.Instance.ResolveIndices(slide, group);
                if (indices.Count == 0) return;
                var hide = !slide.IsHidden;
                // no rebuild: the live slide must stay the same object (hiding is done live, mid-service)
                if (group is SlideBlockItemInstance block) SlideBlockEdits.SetHidden(block, indices, hide);
                else GroupSlideEdits.SetHidden(group, indices, hide, regenerate: false);
                SlideMarks.Instance.Clear();
            }
            catch (Exception e)
            {
                Log.Error(e.Message);
            }
        });

        DeleteItemCommand = ReactiveCommand.Create<object>(x =>
        {
            if (x is Item item)
            {
                MessageBus.Current.SendMessage(new MoveItemCommand
                    { SourceItem = item, Direction = MoveItemCommand.DirectionValue.REMOVE });
            }
        });

        ChangeMediaCommand = ReactiveCommand.CreateFromTask<object>(async (object x) =>
        {
            if (x is ReadOnlyCollection<object> parameters)
            {
                try
                {
                    Slide slide = (Slide)parameters.ElementAt(0);
                    object groupItem = parameters.ElementAt(1);

                    if (groupItem is MediaGroupItem group and IItemInstance groupInstance)
                    {
                        var block = group as SlideBlockItemInstance;
                        int index = block != null ? block.ItemIndexOfSlide(slide) : groupInstance.Slides.IndexOf(slide);
                        if (index < 0 || index >= group.Items.Count) return;
                        if (group.Items[index] is not MediaGroupItem.MediaItem mediaItem) return;

                        var filePaths = await ShowOpenFileDialog.Handle(new FilePickerOpenOptions()
                        {
                            AllowMultiple = false,
                            Title = "Select Media File",
                            FileTypeFilter = new List<FilePickerFileType>()
                            {
                                new FilePickerFileType("Media File")
                                {
                                    Patterns = Constants.SUPPORTED_VIDEO.Select(ext => $"*.{ext}")
                                        .Concat(Constants.SUPPORTED_IMAGE.Select(ext => $"*.{ext}")).ToList()
                                },
                                new FilePickerFileType("All Files")
                                {
                                    Patterns = new List<string>() { "*.*" }
                                }
                            }
                        });

                        if (filePaths.Count == 0) return;

                        var localPath = filePaths[0].TryGetLocalPath();
                        if (string.IsNullOrEmpty(localPath)) return;

                        string localizedMediaPath;
                        try
                        {
                            localizedMediaPath = PortableAssetCopier.ImportIntoMediaLibrary(
                                localPath, Globals.Instance.AppPreferences?.MediaLibraryPath);
                        }
                        catch (MediaLibraryNotConfiguredException ex)
                        {
                            Log.Warning(ex, "Cannot change media: Media Library not configured");
                            GoogleSlidesReauthWindow.ShowError("Media Library Not Configured", ex.Message);
                            return;
                        }

                        if (block != null) SlideBlockEdits.SetMediaPath(block, mediaItem, localizedMediaPath);
                        else GroupSlideEdits.SetMediaPath(group, index, localizedMediaPath, "Change Media");
                    }
                }
                catch (Exception e)
                {
                    Log.Error(e.Message);
                }
            }
        });

        EditCustomSlideCommand = ReactiveCommand.CreateFromTask<object>(async (object x) =>
        {
            // "Edit..." on a slide opens the editor of the whole group it is in (the same window as the item's Edit
            // button), not a lone slide editor: the group editor has the slide strip, ordering and Insert Item.
            if (x is ReadOnlyCollection<object> parameters && parameters.Count > 1)
            {
                var target = parameters[0] as Slide;
                switch (parameters[1])
                {
                    case SlideBlockItemInstance block:
                        OpenBlockEditorInstead(block, target == null ? -1 : block.ItemIndexOfSlide(target));
                        return;
                    case MediaGroupItemInstance group:
                        var groupWindow = new GenericContentEditorWindow { DataContext = group };
                        groupWindow.Show();
                        // open on the slide that was right-clicked
                        if (target != null) MediaGroupItemEditor.SelectItemIn(groupWindow, group.ItemIndexOfSlide(target));
                        return;
                }
            }

            // not inside a group we can edit (e.g. a stand-alone custom slide): the single slide editor
            if (x is CustomSlide slide)
            {
                var window = new CustomSlideEditorWindow { DataContext = slide };
                window.Show();
            }
            else if (x is ReadOnlyCollection<object> p && p.Count > 0 && p[0] is CustomSlide single)
            {
                new CustomSlideEditorWindow { DataContext = single }.Show();
            }
        });

        DuplicateSlideCommand = ReactiveCommand.CreateFromTask<object>(async (object x) =>
        {
            if (x is ReadOnlyCollection<object> parameters)
            {
                try
                {
                    Slide slide = (Slide)parameters.ElementAt(0);
                    object groupItem = parameters.ElementAt(1);

                    if (groupItem is MediaGroupItem group and IItemInstance)
                    {
                        // Copies of the marked slides (or just this one) go in as one block right after the last of them.
                        var indices = SlideMarks.Instance.ResolveIndices(slide, group);
                        if (indices.Count == 0) return;

                        if (group is SlideBlockItemInstance block) SlideBlockEdits.Duplicate(block, indices);
                        else
                        {
                            var clones = indices.Select(i => group.Items[i].Clone()).ToList();
                            GroupSlideEdits.InsertRange(group, indices.Max() + 1, clones,
                                indices.Count > 1 ? "Duplicate Slides" : "Duplicate Slide");
                        }

                        SlideMarks.Instance.Clear();
                    }
                }
                catch (Exception e)
                {
                    Log.Error(e.Message);
                }
            }
        });

        SplitGroupFromHereCommand = ReactiveCommand.Create<object>(x =>
        {
            if (x is not ReadOnlyCollection<object> parameters) return;
            try
            {
                var slide = (Slide)parameters.ElementAt(0);
                if (parameters.ElementAt(1) is SlideBlockItemInstance block5) { OpenBlockEditorInstead(block5); return; }
                if (parameters.ElementAt(1) is not MediaGroupItem group) return;

                var index = group is MediaGroupItemInstance mgi
                    ? mgi.ItemIndexOfSlide(slide)
                    : (group as IItemInstance)?.Slides.IndexOf(slide) ?? -1;
                var playlist = GroupSlideEdits.PlaylistOf(group);
                if (playlist == null || !SplitMediaGroupAction.CanSplit(group, index)) return;

                playlist.UndoStack.Execute(new SplitMediaGroupAction(playlist, group, index));
            }
            catch (Exception e)
            {
                Log.Error(e, "Split media group failed");
            }
        });

        // Auto-save triggers. Periodic: a fixed-rate timer that deliberately does NOT depend on
        // IsDirty / Playlist.Changed, since change notification isn't complete (e.g. nested item
        // edits can be missed). AutoSaveToFile compares against disk, so idle ticks write nothing.
        Observable.Interval(TimeSpan.FromSeconds(AUTOSAVE_INTERVAL_SECONDS), RxSchedulers.MainThreadScheduler)
            .Subscribe(_ =>
            {
                // backstop for change events that were never raised; runs whether or not auto-save is on
                Playlist.DirtyTracker.Refresh();
                AutoSaveInBackground("timer");
            });

        // Marked slides belong to one group of one playlist: opening or replacing the playlist drops them.
        this.WhenAnyValue(x => x.Playlist)
            .Subscribe(_ => SlideMarks.Instance.Clear());
        // ...and so does a load, which replaces Items on the same playlist (SlideMarks.EnsureAlive is the safety net)
        this.WhenAnyValue(x => x.Playlist.Items)
            .Subscribe(_ => SlideMarks.Instance.Clear());

        // Dirty tracking: change events are hints, the tracker confirms against the saved baseline
        // (so an edit that was undone/reverted clears the indicator, and nothing depends on auto-save).
        this.WhenAnyValue(x => x.Playlist)
            .Select(playlist => Observable.FromEventPattern(
                handler => playlist.Changed += handler,
                handler => playlist.Changed -= handler))
            .Switch()
            .Throttle(TimeSpan.FromMilliseconds(DIRTY_REFRESH_DEBOUNCE_MS), RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => Playlist.DirtyTracker.Refresh());

        // On an operation (add/remove/reorder items, item data edits, design edits): shortly after
        // the playlist raises Changed. Re-subscribes when the Playlist instance is replaced (New).
        this.WhenAnyValue(x => x.Playlist)
            .Select(playlist => Observable.FromEventPattern(
                handler => playlist.Changed += handler,
                handler => playlist.Changed -= handler))
            .Switch()
            .Throttle(TimeSpan.FromSeconds(AUTOSAVE_CHANGE_DEBOUNCE_SECONDS), RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => AutoSaveInBackground("change"));

        MessageBus.Current.Listen<LoadPlaylistAction>().Subscribe(async (msg) =>
        {
            bool playlistMutatedByLoad = false;
            try
            {
                // with auto-save on, commit the outgoing playlist first; on success it is no longer
                // dirty so the unsaved-changes prompt below is skipped
                if (!msg.IsStartupLoad)
                {
                    AutoSaveNow("before load");
                    // re-derive rather than trust the flag (matters with auto-save off)
                    Playlist.DirtyTracker.Refresh();
                }

                // check for unsaved changes to current playlist
                if (!msg.IsStartupLoad && Playlist.IsDirty)
                {
                    var confirmation = new ShowUnsavedChangesConfirmationAction();
                    MessageBus.Current.SendMessage(confirmation);
                    var result = await confirmation.TaskCompletionSource.Task;
                    if (result == UnsavedChangesConfirmationWindow.DialogResult.Save)
                    {
                        PlaylistDocumentService.SaveDocument(Playlist);
                    }
                    else if (result == UnsavedChangesConfirmationWindow.DialogResult.Cancel)
                    {
                        return;
                    }
                    // else discard, proceed
                }
                
                // clean up recovery sidecars left by versions that predate auto-save-to-file
                PlaylistDocumentService.DeleteLegacyAutoSaveSidecar(msg.FilePath);
                // next autosave write re-snapshots the freshly loaded file into .bak
                PlaylistDocumentService.ResetAutoSaveState(msg.FilePath);

                Playlist.IsPlaylistLoading = true;

                var loadTimer = System.Diagnostics.Stopwatch.StartNew();
                var x = await Task.Run(() => HandsLiftedDocXmlSerializer.DeserializePlaylist(msg.FilePath));
                var parseMs = loadTimer.ElapsedMilliseconds;

                string? playlistDirectoryPath = Path.GetDirectoryName(msg.FilePath);

                if (playlistDirectoryPath == null)
                {
                    throw new Exception("Could not get directory path from file path.");
                }
                
                Playlist.SelectedItemIndex = -1;

                // do not create new PlaylistInstance
                // Map properties from PlaylistSerialized to Playlist

                Playlist.Title = x.Title;
                Playlist.SlideTransitionDurationMs = x.SlideTransitionDurationMs;
                Playlist.Meta = x.Meta;

                Playlist.LogoGraphicFile =
                    RelativeFilePathResolver.ToAbsolutePath(playlistDirectoryPath,
                        x.LogoGraphicFile);
                
                // Themes are app-wide now. Import any themes embedded in a legacy playlist into the
                // library (never overwriting an existing Id), then point the playlist at the library.
                var prefs = Globals.Instance.AppPreferences;
                var migration = SlideThemeMigration.Migrate(
                    x.Designs, playlistDirectoryPath, prefs?.MediaLibraryPath,
                    Globals.Instance.SlideThemeLibrary, prefs!,
                    x.DefaultSongThemeId, x.DefaultSongMotionThemeId, x.DefaultScriptureThemeId);
                Playlist.DefaultSongThemeId = migration.DefaultSongThemeId;
                Playlist.DefaultSongMotionThemeId = migration.DefaultSongMotionThemeId;
                Playlist.DefaultScriptureThemeId = migration.DefaultScriptureThemeId;
                if (migration.AppDefaultsChanged) Globals.Instance.SaveAppPreferences();
                if (migration.LibraryUnavailable)
                {
                    MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    {
                        Title = "Slide themes could not be stored",
                        Content = "The slide themes folder is unavailable, so this playlist's slide themes are only loaded for this session. " +
                                  "Saving the playlist will discard them until a valid folder is set in Set Up."
                    });
                }
                Playlist.Designs = Globals.Instance.SlideThemeLibrary.Themes;
                Playlist.PlaylistFilePath = msg.FilePath;
                playlistMutatedByLoad = true;
                Playlist.PlaylistWorkingDirectory = playlistDirectoryPath;
                
                Log.Debug("Playlist load: PlaylistWorkingDirectory={PlaylistWorkingDirectory}", playlistDirectoryPath);

                var buildStartMs = loadTimer.ElapsedMilliseconds;
                var builtItems = new List<Item>();
                // Per-item timing split into time spent waiting for the UI thread (Background priority
                // dispatch) and time spent inside the factory itself, so a slow load can be attributed.
                long totalQueueMs = 0, totalFactoryMs = 0, slowestFactoryMs = 0;
                string? slowestItem = null;
                foreach (var deserializedItem in x.Items)
                {
                    var queuedAt = loadTimer.ElapsedMilliseconds;
                    long factoryMs = 0;
                    builtItems.Add(await Dispatcher.UIThread.InvokeAsync(
                        () =>
                        {
                            var startedAt = loadTimer.ElapsedMilliseconds;
                            totalQueueMs += startedAt - queuedAt;
                            var built = ItemInstanceFactory.ToItemInstance(deserializedItem, Playlist);
                            factoryMs = loadTimer.ElapsedMilliseconds - startedAt;
                            return built;
                        },
                        DispatcherPriority.Background));
                    totalFactoryMs += factoryMs;
                    if (factoryMs > slowestFactoryMs)
                    {
                        slowestFactoryMs = factoryMs;
                        slowestItem = deserializedItem.GetType().Name;
                    }
                }
                var builtMs = loadTimer.ElapsedMilliseconds;
                // Assign empty collection first so ItemsControl starts with zero items,
                // then add each item at Background priority. Template creation spreads
                // across N dispatcher yields instead of one synchronous batch.
                //
                // Release the outgoing items' render resources (rendered bitmaps, mpv event
                // subscriptions) before dropping them - otherwise native memory from the old
                // playlist lingers until finalizers happen to run.
                PlaylistInstance.DisposeSlideRenderResources(Playlist.Items);
                Playlist.Items = new PlaylistItemInstanceCollection<Item>();
                foreach (var item in builtItems)
                {
                    await Dispatcher.UIThread.InvokeAsync(
                        () => Playlist.Items.Add(item),
                        DispatcherPriority.Background);
                }
                var addedMs = loadTimer.ElapsedMilliseconds;
                // The File.Exists checks can be slow (network drive, files that live on another machine),
                // so they run off the UI thread; only the Sync() calls come back to it.
                var syncChecks = builtItems
                    .Where(i => i is IItemSyncable && i is MediaGroupItem)
                    .Select(i => (Item: i, NeedsSync: SlideRegenerationCheck.NeedsSlideRegenerationAsync((MediaGroupItem)i)))
                    .ToList();
                await Task.WhenAll(syncChecks.Select(c => c.NeedsSync));
                var syncCount = 0;
                foreach (var check in syncChecks)
                {
                    if (check.NeedsSync.Result)
                    {
                        // No link set yet: nothing to sync, and the import would only pop up an
                        // "invalid link" error. Skip quietly on load.
                        if (check.Item is GoogleSlidesGroupItemInstance { SourceGooglePresentationId: var gsId }
                            && string.IsNullOrWhiteSpace(gsId))
                        {
                            Log.Debug("Playlist load: skipping Google Slides item with no link set");
                            continue;
                        }

                        ((IItemSyncable)check.Item).Sync();
                        syncCount++;
                    }
                }
                Playlist.IsPlaylistLoading = false;
                Log.Debug("Playlist load: {ItemCount} items - parse {ParseMs} ms, build {BuildMs} ms (UI-queue wait {QueueMs} ms, factory {FactoryMs} ms, slowest {SlowestType} {SlowestMs} ms), add {AddMs} ms, sync check {SyncCheckMs} ms ({SyncCount} to sync), total {TotalMs} ms",
                    builtItems.Count, parseMs, builtMs - buildStartMs, totalQueueMs, totalFactoryMs, slowestItem, slowestFactoryMs,
                    addedMs - builtMs, loadTimer.ElapsedMilliseconds - addedMs, syncCount, loadTimer.ElapsedMilliseconds);

                Playlist.LastSaved = new DateTime();
                Playlist.ActiveItemInsertIndex = null;
                Playlist.QuickShowItem = null;
                Playlist.PresentationState = PlaylistInstance.PresentationStateEnum.Slides;

                // Defer the dirty reset to Background priority so deferred OAPH initial-value
                // emissions from BaseSlideTheme (via ObserveOn(MainThreadScheduler)) fire first.
                // Also takes the baseline hash the dirty tracker compares against from here on.
                bool needsResave = migration.NeedsResave;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Playlist.DirtyTracker.MarkLoaded(needsResave);
                    // history from the previously open playlist must not be undoable into this one
                    Playlist.UndoStack.Clear();
                }, DispatcherPriority.Background);
                // update MRU list
                MessageBus.Current.SendMessage(new UpdateLastOpenedPlaylistAction() {FilePath = msg.FilePath});
            }
            catch (Exception ex)
            {
                Playlist.IsPlaylistLoading = false;
                // PlaylistFilePath is assigned before items finish building. Detach it so auto-save
                // can't overwrite the user's real file with a half-loaded playlist.
                if (playlistMutatedByLoad) Playlist.PlaylistFilePath = null;
                MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    { Title = "Playlist failed to load :(", Content = $"{ex.Message}" });
                Log.Error(ex, "[DOC] Failed to parse playlist XML");
            }
        });

        MessageBus.Current.Listen<UpdateLastOpenedPlaylistAction>().Subscribe((msg) =>
        {
            var tempList = settings.RecentPlaylistFullPathsList?.ToList() ?? new List<string>();
            
            if (tempList.Contains(msg.FilePath))
            {
                tempList.Remove(msg.FilePath);
            }
            tempList.Insert(0, msg.FilePath);
            
            settings.RecentPlaylistFullPathsList = tempList
                .Take(MAX_RECENT_PLAYLISTS)
                .ToArray();
        });

        MessageBus.Current.Listen<AddItemMessage>()
            .Subscribe(async addItemMessage =>
            {
                Item? itemToInsert = null;
                switch (addItemMessage.Type)
                {
                    case AddItemMessage.AddItemType.GoogleSlides:
                        itemToInsert = new GoogleSlidesGroupItemInstance(Playlist)
                        {
                            SourceGooglePresentationId = addItemMessage.CreateInfo
                        };
                        break;
                    case AddItemMessage.AddItemType.OnlineVideo:
                        var onlineVideoItem = new OnlineVideoItemInstance(Playlist)
                        {
                            Title = "Online Video",
                            SourceVideoUrl = addItemMessage.CreateInfo
                        };
                        onlineVideoItem.Sync();
                        itemToInsert = onlineVideoItem;
                        break;
                    case AddItemMessage.AddItemType.Presentation:
                        var filePaths = await ShowOpenFileDialog.Handle(new FilePickerOpenOptions()
                        {
                            AllowMultiple = false,
                            Title = "Select Presentation File",
                            FileTypeFilter = new List<FilePickerFileType>()
                            {
                                new FilePickerFileType("Presentation Files")
                                {
                                    Patterns = new List<string>()
                                    {
                                        "*.ppt",
                                        "*.pptx",
                                        "*.odt",
                                        "*.pdf",
                                    }
                                },
                                new FilePickerFileType("All Files")
                                {
                                    Patterns = new List<string>()
                                    {
                                        "*.*"
                                    }
                                }
                            }
                        });
                        if (filePaths.Count > 0)
                        {
                            string localizedPresentationPath;
                            try
                            {
                                localizedPresentationPath = PortableAssetCopier.ImportIntoMediaLibrary(
                                    filePaths[0].TryGetLocalPath(), Globals.Instance.AppPreferences?.MediaLibraryPath);
                            }
                            catch (MediaLibraryNotConfiguredException ex)
                            {
                                Log.Warning(ex, "Cannot add presentation file: Media Library not configured");
                                GoogleSlidesReauthWindow.ShowError("Media Library Not Configured", ex.Message);
                                break;
                            }

                            itemToInsert = CreateItem.OpenPresentationFile(localizedPresentationPath, Playlist);
                        }

                        break;
                    case AddItemMessage.AddItemType.Logo:
                        itemToInsert = new LogoItemInstance(Playlist);
                        break;
                    case AddItemMessage.AddItemType.SectionHeading:
                        itemToInsert = new SectionHeadingItem();
                        break;
                    case AddItemMessage.AddItemType.BlankGroup:
                        itemToInsert = new MediaGroupItemInstance(Playlist);
                        break;
                    case AddItemMessage.AddItemType.NewSong:
                        // var song = new SongItemInstance(Playlist);
                        // itemToInsert = song;
                        // SongEditorViewModel vm = new SongEditorViewModel(song, Playlist);
                        // SongEditorWindow seq = new SongEditorWindow() { DataContext = vm };
                        // seq.Show();
                        
                        
                        
                        break;
                    case AddItemMessage.AddItemType.MediaGroup:
                        filePaths = await ShowOpenFileDialog.Handle(new FilePickerOpenOptions()
                        {
                            AllowMultiple = false,
                            Title = "Select Media File",
                            FileTypeFilter = new List<FilePickerFileType>()
                            {
                                new FilePickerFileType("Media File")
                                {
                                    Patterns = Constants.SUPPORTED_VIDEO.Select(ext => $"*.{ext}")
                                        .Concat(Constants.SUPPORTED_IMAGE.Select(ext => $"*.{ext}")).ToList()
                                },
                                new FilePickerFileType("All Files")
                                {
                                    Patterns = new List<string>()
                                    {
                                        "*.*"
                                    }
                                }
                            }
                        });

                        if (filePaths.Count == 0)
                        {
                            return;
                        }

                        var mediaGroupLibraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
                        if (string.IsNullOrWhiteSpace(mediaGroupLibraryPath))
                        {
                            Log.Warning("Cannot add media group: Media Library not configured");
                            GoogleSlidesReauthWindow.ShowError("Media Library Not Configured",
                                "Set a Media Library folder in Setup before adding media to a playlist.");
                            return;
                        }

                        MediaGroupItemInstance mediaGroupItem = new MediaGroupItemInstance(Playlist)
                            { Title = "New media group" };

                        foreach (var filePath in filePaths)
                        {
                            // NOTE: this used to be guarded by `filePath is string`, which is always
                            // false for IStorageFile — the loop body never ran, so this add path
                            // produced an empty media group.
                            var localPath = filePath?.TryGetLocalPath();
                            if (string.IsNullOrEmpty(localPath))
                            {
                                continue;
                            }

                            var localizedMediaPath = PortableAssetCopier.ImportIntoMediaLibrary(
                                localPath, mediaGroupLibraryPath);
                            mediaGroupItem.Items.Add(new MediaGroupItem.MediaItem()
                                { SourceMediaFilePath = localizedMediaPath });
                        }

                        mediaGroupItem.GenerateSlides();

                        itemToInsert = mediaGroupItem;

                        break;
                    case AddItemMessage.AddItemType.Comment:
                        itemToInsert = new CommentItem();
                        break;
                    case AddItemMessage.AddItemType.Scripture:
                        var scriptureTitle = ScriptureTitleFormatter.Format(
                            addItemMessage.ScriptureBookName!,
                            addItemMessage.ScriptureStartChapter!.Value,
                            addItemMessage.ScriptureStartVerse!.Value,
                            addItemMessage.ScriptureEndChapter!.Value,
                            addItemMessage.ScriptureEndVerse!.Value);

                        var scripture = new ScriptureItemInstance(Playlist)
                        {
                            Translation = addItemMessage.ScriptureTranslation ?? "",
                            Book = addItemMessage.ScriptureBookCode!,
                            StartChapter = addItemMessage.ScriptureStartChapter!.Value,
                            StartVerse = addItemMessage.ScriptureStartVerse!.Value,
                            EndChapter = addItemMessage.ScriptureEndChapter!.Value,
                            EndVerse = addItemMessage.ScriptureEndVerse!.Value,
                            Title = scriptureTitle
                        };
                        _ = scripture.GenerateSlidesAsync().ContinueWith(
                            t => Log.Error(t.Exception, "Failed to generate scripture slides for {Title}", scripture.Title),
                            TaskContinuationOptions.OnlyOnFaulted);
                        itemToInsert = scripture;
                        break;
                    default:
                        Log.Warning("Unknown AddItemType: {AddItemType}", addItemMessage.Type);
                        break;
                }

                if (itemToInsert != null)
                {
                    int insertIndex;
                    if (addItemMessage.InsertIndex != null)
                    {
                        insertIndex = addItemMessage.InsertIndex.Value;
                    }
                    else if (addItemMessage.ItemToInsertAfter != null)
                    {
                        insertIndex = Playlist.Items.IndexOf(addItemMessage.ItemToInsertAfter) + 1;
                    }
                    else
                    {
                        insertIndex = Playlist.Items.Count;
                    }

                    // Selection is preserved by the action (what was selected stays selected).
                    Playlist.UndoStack.Execute(new InsertPlaylistItemAction(Playlist, itemToInsert, insertIndex, "Add Item"));

                    // A PowerPoint / PDF item has no slides until it is imported (dropping a file does the same).
                    if (addItemMessage.Type == AddItemMessage.AddItemType.Presentation
                        && itemToInsert is IItemSyncable presentation)
                    {
                        presentation.Sync();
                    }

                    // The new item may land below the visible area (e.g. appended to a long playlist): scroll to it.
                    MessageBus.Current.SendMessage(new HandsLiftedApp.Models.UI.NavigateToItemMessage
                        { Index = insertIndex, Flash = true });
                }
            });

        MessageBus.Current.Listen<MoveItemCommand>()
            .Subscribe((moveItemCommand) =>
            {
                var theSelectedIndex = Playlist.Items.IndexOf(moveItemCommand.SourceItem);

                var currentSelectedItem = Playlist.SelectedItem;

                switch (moveItemCommand.Direction)
                {
                    case MoveItemCommand.DirectionValue.UP:
                        if (theSelectedIndex > 0)
                        {
                            Playlist.UndoStack.Execute(new MovePlaylistItemAction(Playlist,
                                moveItemCommand.SourceItem, theSelectedIndex, theSelectedIndex - 1, "Move Item Up"));
                        }

                        break;
                    case MoveItemCommand.DirectionValue.DOWN:
                        if (theSelectedIndex >= 0 && theSelectedIndex + 1 < Playlist.Items.Count)
                        {
                            Playlist.UndoStack.Execute(new MovePlaylistItemAction(Playlist,
                                moveItemCommand.SourceItem, theSelectedIndex, theSelectedIndex + 1, "Move Item Down"));
                        }

                        break;
                    case MoveItemCommand.DirectionValue.REMOVE:
                        if (theSelectedIndex >= 0)
                        {
                            Playlist.UndoStack.Execute(new RemovePlaylistItemAction(Playlist,
                                Playlist.Items[theSelectedIndex], "Delete Item"));
                        }
                        break;
                    case MoveItemCommand.DirectionValue.DUPLICATE:
                        if (theSelectedIndex != -1)
                        {
                            var itemToDuplicate = Playlist.Items[theSelectedIndex];
                            var serializedItem = HandsLiftedDocXmlSerializer.SerializeItem(itemToDuplicate);
                            var clonedItem = serializedItem.Clone();
                            var newItemInstance = ItemInstanceFactory.ToItemInstance(clonedItem, Playlist);
                            Playlist.UndoStack.Execute(new InsertPlaylistItemAction(Playlist, newItemInstance,
                                theSelectedIndex + 1, "Duplicate Item"));
                        }
                        break;
                }

                if (currentSelectedItem != null)
                {
                    Playlist.SelectedItemIndex = Playlist.Items.IndexOf(currentSelectedItem);
                }
            });

        MessageBus.Current.Listen<MoveSlideCommand>()
            .Subscribe(moveSlideCommand =>
            {
                // never let a failed move escape into the drop handler or end this subscription
                try
                {
                    SlideMoveService.Execute(Playlist, moveSlideCommand);
                }
                catch (Exception e)
                {
                    Log.Error(e, "Moving slides failed - from {SourceItem} to {DestItem}",
                        moveSlideCommand.SourceItemUUID, moveSlideCommand.DestItemUUID);
                }
            });

        MessageBus.Current.Listen<AddFilesToGroupItemCommand>()
            .Subscribe(command =>
            {
                var destItem = Playlist.Items.FirstOrDefault(item => item.UUID == command.DestItemUUID);
                if (destItem is MediaGroupItemInstance destItemInstance)
                {
                    var addFilesLibraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
                    if (string.IsNullOrWhiteSpace(addFilesLibraryPath))
                    {
                        Log.Warning("Cannot add files to group: Media Library not configured");
                        GoogleSlidesReauthWindow.ShowError("Media Library Not Configured",
                            "Set a Media Library folder in Setup before adding media to a playlist.");
                        return;
                    }

                    // files dropped on a slide block belong in the block editor (shared slides, no playlist undo)
                    if (destItemInstance is SlideBlockItemInstance droppedOnBlock)
                    {
                        OpenBlockEditorInstead(droppedOnBlock);
                        return;
                    }

                    // dropping several files is one undo step
                    using (GroupSlideEdits.BeginTransaction(destItemInstance, "Add Media"))
                    {
                        foreach (var item in command.SourceFiles)
                        {
                            if (item is IStorageFile file)
                            {
                                var localizedMediaPath = PortableAssetCopier.ImportIntoMediaLibrary(
                                    file.Path.LocalPath, addFilesLibraryPath);
                                GroupSlideEdits.Insert(destItemInstance, command.DestSlideIndex,
                                    new MediaGroupItem.MediaItem { SourceMediaFilePath = localizedMediaPath },
                                    "Add Media", regenerate: false);
                            }
                            // else if (item is IStorageFolder folder)
                            // {
                            // }
                        }
                    }

                    destItemInstance.GenerateSlides();
                }
            });

        MessageBus.Current.Listen<MoveItemMessage>()
            .Subscribe((moveItemMessage) =>
            {
                var sourceIndex = moveItemMessage.SourceIndex;
                var destinationIndex = Math.Min(Playlist.Items.Count - 1, moveItemMessage.DestinationIndex);

                // dropping an item where it already is is not an edit (nothing to undo)
                if (sourceIndex != destinationIndex)
                {
                    Playlist.UndoStack.Execute(new MovePlaylistItemAction(Playlist,
                        Playlist.Items[sourceIndex], sourceIndex, destinationIndex, "Move Item"));
                }

                Log.Debug("Moving playlist item {SourceIndex} to {DestinationIndex}", moveItemMessage.SourceIndex, moveItemMessage.DestinationIndex);
            });

        _ = Update(); // calling an async function we do not want to await
    }

    public Interaction<FilePickerOpenOptions?, IReadOnlyList<IStorageFile>?> ShowOpenFileDialog { get; }
    public ReactiveCommand<object, Unit> SlideSplitFromHere { get; }
    /// <summary>The app-wide marked slides, exposed so the slide context menu (in HandsLiftedApp.Controls, which cannot see Core) can bind its headers and visibility through the window's DataContext.</summary>
    public SlideMarks SlideMarks => SlideMarks.Instance;

    /// <summary>
    /// A slide block's slides are shared by every playlist that uses it. Adding to one from a playlist (hover "+",
    /// dropped files) and splitting it open the block's editor instead. The slide menu's delete, duplicate, hide and
    /// change media act on the block directly (<see cref="SlideBlockEdits"/>).
    /// </summary>
    internal static void OpenBlockEditorInstead(SlideBlockItemInstance instance, int selectItemIndex = -1)
    {
        if (instance.ResolvedBlock is not { } block) return;
        var window = SlideBlockEditorWindow.Open(block);
        // the block editor's strip lists the block's own items, in the same order as the instance's slides
        MediaGroupItemEditor.SelectItemIn(window, selectItemIndex);
    }

    public ReactiveCommand<object, Unit> DeleteSlideCommand { get; }
    public ReactiveCommand<object, Unit> DeleteItemCommand { get; }
    public ReactiveCommand<object, Unit> ChangeMediaCommand { get; }
    public ReactiveCommand<object, Unit> EditCustomSlideCommand { get; }
    public ReactiveCommand<object, Unit> DuplicateSlideCommand { get; }

    /// <summary>Hides the slide (and every marked slide) from navigation, or unhides it if it is hidden. Parameter: (slide, group).</summary>
    public ReactiveCommand<object, Unit> ToggleSlideHiddenCommand { get; }

    /// <summary>Splits the slide's media group in two, the second starting at that slide. Parameter: (slide, group).</summary>
    public ReactiveCommand<object, Unit> SplitGroupFromHereCommand { get; }

    private PlaylistInstance _playlist = new();

    public PlaylistInstance Playlist
    {
        get => _playlist;
        set => this.RaiseAndSetIfChanged(ref _playlist, value);
    }

    public void OnNextSlideClickCommand()
    {
        Playlist.NavigateNextSlide();
        MessageBus.Current.SendMessage(new FocusSelectedItem());
    }

    public void OnPrevSlideClickCommand()
    {
        Playlist.NavigatePreviousSlide();
        MessageBus.Current.SendMessage(new FocusSelectedItem());
    }

    public void OnResetSlideTransitionDurationMsCommand()
    {
        Playlist.SlideTransitionDurationMs = 200;
    }

    private bool _IsDisplayDebugInfo = false;

    public bool IsDisplayDebugInfo
    {
        get => _IsDisplayDebugInfo;
        set => this.RaiseAndSetIfChanged(ref _IsDisplayDebugInfo, value);
    }

    private string _debugInfoText = string.Empty;

    public string DebugInfoText
    {
        get => _debugInfoText;
        set => this.RaiseAndSetIfChanged(ref _debugInfoText, value);
    }

    public DateTime CurrentTime
    {
        get => DateTime.Now;
    }

    private bool _isRunning = true;

    private async Task Update()
    {
        while (_isRunning)
        {
            await Task.Delay(100);
            if (_isRunning)
            {
                this.RaisePropertyChanged(nameof(CurrentTime));

                if (Debugger.IsAttached && IsDisplayDebugInfo)
                {
                    await Task.Delay(400);

                    // for debug stat #1
                    long memory = GC.GetTotalMemory(false);

                    // for debug stat #2
                    Process currentProc = Process.GetCurrentProcess();
                    long memoryUsed = currentProc.PrivateMemorySize64;

                    DebugInfoText =
                        $"{ByteSize.FromBytes(memory).ToString("#.#")} {ByteSize.FromBytes(memoryUsed).ToString("#.#")}";
                }
            }
        }
    }

    private ProjectorWindow? _projectorWindow;

    public ProjectorWindow? ProjectorWindow
    {
        get => _projectorWindow;
        set => this.RaiseAndSetIfChanged(ref _projectorWindow, value);
    }

    public void OnMainWindowOpened()
    {
        // Apply OnStartup* AppPreferences:
        Playlist.IsLogo = Globals.Instance.AppPreferences.OnStartupShowLogo;

        // TODO broken 
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return;

            if (ProjectorWindow == null)
            {
                ProjectorWindow = new ProjectorWindow() { DataContext = this };
            }

            if (Globals.Instance.AppPreferences.OnStartupShowOutput)
            {
                var savedOutputDisplay = Globals.Instance.AppPreferences.OutputDisplayBounds;
                if (savedOutputDisplay != null && !WindowUtils.IsDisplayConnected(ProjectorWindow, savedOutputDisplay))
                {
                    MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    {
                        Title = "Projector display not found",
                        Content =
                            $"The configured projector display \"{savedOutputDisplay.Label}\" is not connected. The projector window has not been shown."
                    });
                }
                else
                {
                    ToggleProjectorWindow(true);
                }
            }

            if (StageDisplayWindow == null)
            {
                StageDisplayWindow = new StageDisplayWindow();
                StageDisplayWindow.DataContext = this;
            }

            if (Globals.Instance.AppPreferences.OnStartupShowStage)
            {
                var savedStageDisplay = Globals.Instance.AppPreferences.StageDisplayBounds;
                if (savedStageDisplay != null && !WindowUtils.IsDisplayConnected(StageDisplayWindow, savedStageDisplay))
                {
                    MessageBus.Current.SendMessage(new MessageWindowViewModel()
                    {
                        Title = "Stage display not found",
                        Content =
                            $"The configured stage display \"{savedStageDisplay.Label}\" is not connected. The stage display window has not been shown."
                    });
                }
                else
                {
                    ToggleStageDisplayWindow(true);
                }
            }
        });
    }

    public void OnProjectorClickCommand()
    {
        ToggleProjectorWindow(null, true);
    }

    public void
        ToggleProjectorWindow(bool? shouldShow = null, bool? forceShow = null) // TODO both forceShow and designShow
    {
        shouldShow = shouldShow ?? (ProjectorWindow == null || !ProjectorWindow.IsVisible);
        if (shouldShow == true)
        {
            if (ProjectorWindow == null)
            {
                ProjectorWindow = new ProjectorWindow();
                ProjectorWindow.DataContext = this;
            }

            WindowUtils.ShowAndRestoreWindowBounds(ProjectorWindow, Globals.Instance.AppPreferences.OutputDisplayBounds,
                forceShow);
        }
        else
        {
            if (ProjectorWindow != null)
                ProjectorWindow.Hide();
        }
    }

    private StageDisplayWindow? _stageDisplayWindow;

    public StageDisplayWindow? StageDisplayWindow
    {
        get => _stageDisplayWindow;
        set => this.RaiseAndSetIfChanged(ref _stageDisplayWindow, value);
    }

    public void OnStageDisplayClickCommand()
    {
        ToggleStageDisplayWindow(null, true);
    }

    public void ToggleStageDisplayWindow(bool? shouldShow = null, bool? forceShow = null)
    {
        shouldShow = shouldShow ?? (StageDisplayWindow == null || !StageDisplayWindow.IsVisible);
        if (shouldShow == true)
        {
            StageDisplayWindow = new StageDisplayWindow() { DataContext = this };
            WindowUtils.ShowAndRestoreWindowBounds(StageDisplayWindow,
                Globals.Instance.AppPreferences.StageDisplayBounds, forceShow);
        }
        else
        {
            if (StageDisplayWindow != null)
                StageDisplayWindow.Hide();
        }
    }

    #region UI

    private int _bottomLeftPanelSelectedTabIndex = 0;

    public int BottomLeftPanelSelectedTabIndex
    {
        get => _bottomLeftPanelSelectedTabIndex;
        set => this.RaiseAndSetIfChanged(ref _bottomLeftPanelSelectedTabIndex, value);
    }

    public int ItemHeight
    {
        get => 200;
    }

    public int ItemWidth
    {
        get => 290;
    }

    #endregion
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.Editors.Song;
using HandsLiftedApp.Models.PlaylistActions;
using HandsLiftedApp.Models.UI;
using HandsLiftedApp.Utils;
using ReactiveUI.Reactive;
using Serilog;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace HandsLiftedApp.Core.ViewModels
{
    public class LibraryViewModel : ViewModelBase
    {
        public ReactiveCommand<Unit, Unit> OnAddSelectedToPlaylistCommand { get; }
        public ReactiveCommand<Unit, Unit> CreateNewSongCommand { get; }
        private ObservableAsPropertyHelper<string> _selectedItemPreview;

        public string SelectedItemPreview
        {
            get => _selectedItemPreview.Value;
        }
        
        private bool _isPreviewLoading = false;

        public bool IsPreviewLoading
        {
            get => _isPreviewLoading;
            set => this.RaiseAndSetIfChanged(ref _isPreviewLoading, value);
        }

        private Bitmap? _selectedItemImagePreview;

        public Bitmap? SelectedItemImagePreview
        {
            get => _selectedItemImagePreview;
            set => this.RaiseAndSetIfChanged(ref _selectedItemImagePreview, value);
        }

        private LibraryConfig _libraryConfig = new LibraryConfig();

        public LibraryConfig LibraryConfig
        {
            get => _libraryConfig;
            set => this.RaiseAndSetIfChanged(ref _libraryConfig, value);
        }

        private CancellationTokenSource _cancellationTokenSource;

        public void ReloadLibraries()
        {
            var lastSavedConfig = LoadConfig();
            if (lastSavedConfig == null || lastSavedConfig.LibraryItems.Count == 0)
            {
                // config is for loading...
                foreach (var def in DefaultLibraries(Constants.DATA_DIR_OVERRIDE))
                {
                    if (Constants.DATA_DIR_OVERRIDE != null) Directory.CreateDirectory(def.Directory);
                    LibraryConfig.LibraryItems.Add(def);
                }
                WriteConfig();
            }
            else
            {
                // Migration: if all entries have default Type (Media), infer Song by label
                if (lastSavedConfig.LibraryItems.All(d => d.Type == LibraryType.Media))
                {
                    foreach (var def in lastSavedConfig.LibraryItems.Where(d =>
                        d.Label.Contains("song", StringComparison.OrdinalIgnoreCase) ||
                        d.Label.Contains("lyric", StringComparison.OrdinalIgnoreCase)))
                        def.Type = LibraryType.Song;
                    WriteConfig();
                }
                LibraryConfig = lastSavedConfig;
            }

            RebuildLibraries();
        }

        /// <summary>
        /// The libraries written into a new library.yml. A redirected (test) profile gets folders of its own, so
        /// that driving it can never write into the real libraries.
        /// </summary>
        internal static List<LibraryConfig.LibraryDefinition> DefaultLibraries(string? dataDirOverride)
        {
            if (dataDirOverride != null)
            {
                LibraryConfig.LibraryDefinition Own(string label, LibraryType type = LibraryType.Media) => new()
                    { Label = label, Directory = Path.Combine(dataDirOverride, "Libraries", label), Type = type };

                return new List<LibraryConfig.LibraryDefinition>
                {
                    Own("Songs", LibraryType.Song), Own("Church News"), Own("Sermon Media"), Own("Kids Talks")
                };
            }

            return new List<LibraryConfig.LibraryDefinition>
            {
                new() { Label = "Songs", Directory = @"D:\data\VisionScreens\Song Library", Type = LibraryType.Song },
                new()
                {
                    Label = "Church News",
                    Directory = @"H:\.shortcut-targets-by-id\1VCRKC34SblCDK3hzr9hkb7b5wMjUQF5R\Service Docs\Church News"
                },
                new()
                {
                    Label = "Sermon Media",
                    Directory = @"H:\.shortcut-targets-by-id\1VCRKC34SblCDK3hzr9hkb7b5wMjUQF5R\Service Docs\Sermon Media"
                },
                new()
                {
                    Label = "Kids Talks",
                    Directory = @"H:\.shortcut-targets-by-id\1VCRKC34SblCDK3hzr9hkb7b5wMjUQF5R\Service Docs\Kids Talks"
                }
            };
        }

        // Rebuilds the runtime Libraries collection from the current in-memory LibraryConfig -
        // no disk I/O. Called after ReloadLibraries() loads/migrates config from disk, and after
        // any live edit from the Setup window's library table (see PersistLibraries).
        private void RebuildLibraries()
        {
            Libraries = new ObservableCollection<Library>();

            // Each Library's constructor does its own synchronous directory listing (often over
            // a network/cloud-synced path - see H:\...\Service Docs\* in LibraryConfig above),
            // so building them one at a time serializes N round-trips of I/O latency. Build them
            // concurrently instead. This only touches each Library's own private, not-yet-exposed
            // Items collection during construction - the shared, UI-bound Libraries collection is
            // only mutated afterward, sequentially, on this (UI) thread, so there's no cross-thread
            // binding contention.
            var libDefs = LibraryConfig.LibraryItems;
            var built = new Library?[libDefs.Count];
            Parallel.For(0, libDefs.Count, i =>
            {
                built[i] = BuildLibraryOrNull(libDefs[i]);
            });

            foreach (var lib in built)
            {
                if (lib != null)
                {
                    Libraries.Add(lib);
                }
            }

            var mediaLibraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
            if (!string.IsNullOrWhiteSpace(mediaLibraryPath))
            {
                Libraries.Add(new Library(new LibraryConfig.LibraryDefinition
                {
                    Label = "Home",
                    Directory = mediaLibraryPath,
                    Type = LibraryType.Media,
                    Icon = "Home"
                }) { IsHome = true });
            }
        }

        // Scripture-type entries are excluded (return null) rather than becoming sidebar-browsable
        // libraries - they're translation configuration (see ScriptureTranslationResolver), not
        // something the user browses file-by-file the way Media/Song libraries work.
        internal static Library? BuildLibraryOrNull(LibraryConfig.LibraryDefinition libDef) =>
            libDef.Type switch
            {
                LibraryType.Scripture => null,
                LibraryType.Song => new SongLibrary(libDef, new FileSystemSongLibrarySource(libDef.Directory)),
                LibraryType.SlideBlock => new SlideBlockLibrary(libDef),
                _ => new Library(libDef)
            };

        /// <summary>
        /// Completes once every song library has finished scanning its songs, or after <paramref name="timeout"/>
        /// (a huge or unreachable library must not hang startup). Call on the UI thread. A playlist loaded
        /// before the scan finishes resolves its songs against a half-built index and shows "(Missing Song)".
        /// </summary>
        public async Task WaitForSongIndexesAsync(TimeSpan timeout)
        {
            var pending = Libraries.OfType<SongLibrary>()
                .Select(l => l.WhenAnyValue(x => x.IsIndexReady).Where(ready => ready).Take(1).ToTask())
                .ToList();
            if (pending.Count == 0) return;

            var all = Task.WhenAll(pending);
            if (await Task.WhenAny(all, Task.Delay(timeout)) != all)
                Log.Warning("Song library scan still running after {Seconds}s - continuing startup", timeout.TotalSeconds);
        }

        public LibraryViewModel()
        {
            ReloadLibraries();

            _cancellationTokenSource = new CancellationTokenSource();

            OnAddSelectedToPlaylistCommand = ReactiveCommand.Create(() =>
            {
                // if (ActiveQuery != null)
                // {
                //     List<string> items = new List<string>() { ActiveQuery.FullFilePath };
                //     MessageBus.Current.SendMessage(new AddItemByFilePathMessage(items));
                // }
            });

            CreateNewSongCommand = ReactiveCommand.Create(() =>
            {
                // TODO remove dependency on Globals.MainViewModel.Playlist 
                MessageBus.Current.SendMessage(new MainWindowModalMessage(new SongEditorWindow(), false,
                    new SongEditorViewModel(SongItemInstance.NewDraft(Globals.Instance.MainViewModel.Playlist), Globals.Instance.MainViewModel.Playlist)));
            });

            if (Design.IsDesignMode)
            {
                SelectedLibrary = Libraries.First();
            }

            this.WhenAnyValue(t => t.SelectedLibrary).Subscribe(x =>
            {
                if (x == null)
                {
                    ActiveQuery = null;
                }
                else if (x.Config.Type == LibraryType.Media)
                {
                    ActiveQuery = new MediaLibraryQueryViewModel(x);
                }
                else
                {
                    ActiveQuery = new LibraryQueryViewModel(new List<Library>(){x});
                }
            });
        }

        private GlobalLibrarySearch? _globalSearch;

        /// <summary>Search across every library. One per app, so its media file list is shared by all hosts.</summary>
        public GlobalLibrarySearch GlobalSearch => _globalSearch ??= new GlobalLibrarySearch(() => Libraries,
            librariesReplaced: this.WhenAnyValue(x => x.Libraries).Skip(1).Select(_ => Unit.Default));

        // Called by the Setup window's library table after every live edit (add/remove/field change).
        public void PersistLibraries()
        {
            WriteConfig();
            RebuildLibraries();
        }

        private void WriteConfig()
        {
            try
            {
                if (Design.IsDesignMode) return;
                
                using (var streamWriter = new StreamWriter(Constants.LIBRARY_CONFIG_FILEPATH))
                {
                    var serializer = new SerializerBuilder()
                        // .WithNamingConvention(CamelCaseNamingConvention.Instance)
                        .Build();
                    serializer.Serialize(streamWriter, LibraryConfig);
                }
            }
            catch (Exception e)
            {
                Log.Error("Failed to write library config", e);
                throw;
            }
        }

        private LibraryConfig? LoadConfig()
        {
            try
            {
                if (Design.IsDesignMode) return null;
                
                using (var streamReader = new StreamReader(Constants.LIBRARY_CONFIG_FILEPATH))
                {
                    var deserializer = new DeserializerBuilder()
                        // .WithNamingConvention(CamelCaseNamingConvention.Instance)
                        .Build();
                    return deserializer.Deserialize<LibraryConfig>(streamReader);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Failed to load library config", ex);
                return null;
            }
        }

        private object? _activeQuery;

        public object? ActiveQuery
        {
            get => _activeQuery;
            set => this.RaiseAndSetIfChanged(ref _activeQuery, value);
        }

        private ObservableCollection<Library> _libraries;
        public ObservableCollection<Library> Libraries { get => _libraries ; set => this.RaiseAndSetIfChanged(ref _libraries, value); }

        private Library _selectedLibrary;

        public Library SelectedLibrary
        {
            get => _selectedLibrary;
            set => this.RaiseAndSetIfChanged(ref _selectedLibrary, value);
        }
    }
}
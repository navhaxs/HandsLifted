using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using HandsLiftedApp.Comparer;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Models.PlaylistActions;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library
{
    public class Library : ReactiveObject
    {
        public string Label
        {
            get => Config.Label;
        }

        public ObservableCollection<LibraryItem> Items { get; }

        public LibraryConfig.LibraryDefinition Config { get; init; }

        /// <summary>The built-in "Home" library over the whole media library folder.</summary>
        public bool IsHome { get; init; }

        private FileSystemWatcher watcher = new FileSystemWatcher();

        protected enum ConstructorMode { SkipRefresh }

        protected Library(LibraryConfig.LibraryDefinition config, ConstructorMode _)
        {
            Config = config;
            Items = new ObservableCollection<LibraryItem>();
        }

        public Library(LibraryConfig.LibraryDefinition config)
        {
            Config = config;

            if (Design.IsDesignMode)
            {
                Items = new ObservableCollection<LibraryItem>();
                return;
            }

            Items = new ObservableCollection<LibraryItem>();

            Refresh();

            // watch();
        }

        public virtual IEnumerable<LibraryItem> Search(string? term)
        {
            if (string.IsNullOrWhiteSpace(term))
                return Items.OrderBy(i => i.Title);
            return Items
                .Where(i => i.Title.Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => i.Title);
        }

        internal static readonly HashSet<string> SupportedMediaExtensions = new(
            Constants.SUPPORTED_IMAGE.Concat(Constants.SUPPORTED_VIDEO)
                .Concat(Constants.SUPPORTED_PDF).Concat(Constants.SUPPORTED_POWERPOINT),
            StringComparer.OrdinalIgnoreCase);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _warnedMissingDirectories = new();

        protected virtual void Refresh()
        {
            if (!Directory.Exists(Config.Directory))
            {
                // A missing folder is an environment problem (unmounted drive, other machine), not an app
                // fault, and Refresh runs repeatedly: warn once per library and folder, not an Error each time.
                if (_warnedMissingDirectories.TryAdd($"{Config.Label}|{Config.Directory}", 0))
                    Log.Warning("Library [{Label}] unavailable - directory [{Directory}] does not exist", Config.Label, Config.Directory);
            }
            else
            {
                var files = new DirectoryInfo(Config.Directory).GetFiles("*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden))
                    .Where(f => SupportedMediaExtensions.Contains(f.Extension.TrimStart('.')))
                    .Select(f => f.FullName)
                    // .OrderBy(x => x, new NaturalSortStringComparer(StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x, new NaturalSortStringComparer(StringComparison.Ordinal));

                Log.Information($"Refreshed library [{Config.Label}] [{Config.Directory}]");
                Items.Clear();

                // TODO: sync the Items list properly
                foreach (var f in files)
                {
                    Items.Add(new LibraryItem() { FullFilePath = f });
                }
            }
        }

        public void TriggerRefresh() => Refresh();
        // private void watch()
        // {
        //     if (!Directory.Exists(rootDirectory))
        //         return;
        //
        //     watcher = new FileSystemWatcher();
        //
        //     watcher.Path = rootDirectory;
        //     watcher.Filter = "*.*";
        //     watcher.Changed += new FileSystemEventHandler((s, e) =>
        //     {
        //         switch (e.ChangeType)
        //         {
        //             // case WatcherChangeTypes.Created: { }
        //
        //         }
        //         Refresh();
        //     });
        //     watcher.Created += new FileSystemEventHandler((s, e) =>
        //     {
        //         Refresh();
        //     });
        //     watcher.Deleted += new FileSystemEventHandler((s, e) =>
        //     {
        //         Refresh();
        //     });
        //     watcher.Renamed += new RenamedEventHandler((s, e) =>
        //     {
        //         Refresh();
        //     });
        //     watcher.EnableRaisingEvents = true;
        // }
    }

    public class LibraryItem : ReactiveObject
    {
        public LibraryItem()
        {
            _title = this.WhenAnyValue(x => x.FullFilePath)
                .Select(TitleFromPath)
                .ToProperty(this, x => x.Title, out _title);
        }

        // "Welcome.slideblock.xml" lists as "Welcome" (the block extension is two-part).
        public static string TitleFromPath(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            const string blockSuffix = ".slideblock";
            // a LibraryItem exists briefly with no path yet: keep the old null-in, null-out behaviour
            return name != null && name.EndsWith(blockSuffix, StringComparison.OrdinalIgnoreCase)
                ? name[..^blockSuffix.Length]
                : name;
        }

        private string _fullFilePath;
        public string FullFilePath { get => _fullFilePath; set => this.RaiseAndSetIfChanged(ref _fullFilePath, value); }

        private ObservableAsPropertyHelper<string> _title;
        // display title in list view
        public string Title { get => _title.Value; } 
    }
}
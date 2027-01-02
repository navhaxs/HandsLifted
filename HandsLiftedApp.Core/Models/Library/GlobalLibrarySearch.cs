using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading.Tasks;
using HandsLiftedApp.Comparer;
using HandsLiftedApp.Core.Utils;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// One search over every library. Songs and slide blocks come from the libraries themselves; media files
    /// (at any depth) from an in-memory list built by <see cref="RefreshAsync"/> and kept for the app's life.
    /// No UI types: any host can use it. Call from the thread that owns the library collections.
    /// </summary>
    public sealed class GlobalLibrarySearch
    {
        private sealed record Cache(string Signature, Dictionary<string, IReadOnlyList<MediaFile>> Files);

        private readonly Func<IReadOnlyList<Library>> _libraries;
        private readonly Func<string, string?, IReadOnlyList<MediaFile>> _scan;
        private readonly IObservable<Unit> _librariesReplaced;
        private readonly Subject<Unit> _scanned = new();
        private Cache? _cache;
        private Task? _refresh;

        public GlobalLibrarySearch(Func<IReadOnlyList<Library>> libraries,
            Func<string, string?, IReadOnlyList<MediaFile>>? scan = null,
            IObservable<Unit>? librariesReplaced = null)
        {
            _libraries = libraries;
            _scan = scan ?? MediaFileScanner.Scan;
            _librariesReplaced = librariesReplaced ?? Observable.Empty<Unit>();
        }

        public bool IsScanning { get; private set; }

        /// <summary>The cached media list was built from the media folders currently set up.</summary>
        public bool IsCurrent => _cache != null && _cache.Signature == Signature(MediaLibraries());

        /// <summary>Scans the media folders off the calling thread. A call during a scan joins it.</summary>
        public Task RefreshAsync()
        {
            if (_refresh is { IsCompleted: false }) return _refresh;
            IsScanning = true;
            return _refresh = ScanAsync();
        }

        private async Task ScanAsync()
        {
            try
            {
                // Scan again if the library setup changed while we were scanning.
                while (!await TryScanAsync())
                {
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Global search: media scan failed");
            }
            finally
            {
                IsScanning = false;
                _scanned.OnNext(Unit.Default);
            }
        }

        // Folders are scanned side by side and each is published as it finishes, so a slow or unreachable
        // drive does not hold back the others. False when the library setup changed part way through.
        private async Task<bool> TryScanAsync()
        {
            var media = MediaLibraries();
            var signature = Signature(media);
            var pending = media.GroupBy(Key).Select(g =>
            {
                var (key, directory, isHome) = (g.Key, g.First().Config.Directory, g.First().IsHome);
                return Task.Run(() => (Key: key, Files: ScanFolder(directory, isHome)));
            }).ToList();

            if (pending.Count == 0) _cache = new Cache(signature, new Dictionary<string, IReadOnlyList<MediaFile>>());

            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending);
                pending.Remove(done);
                if (signature != Signature(MediaLibraries())) return false;

                var (key, files) = await done;
                if (files == null) continue;

                // A folder still being rescanned keeps its previous list until the new one lands.
                var merged = _cache?.Signature == signature
                    ? new Dictionary<string, IReadOnlyList<MediaFile>>(_cache.Files)
                    : new Dictionary<string, IReadOnlyList<MediaFile>>();
                merged[key] = files;
                _cache = new Cache(signature, merged);
                if (pending.Count > 0) _scanned.OnNext(Unit.Default);
            }

            return signature == Signature(MediaLibraries());
        }

        private IReadOnlyList<MediaFile>? ScanFolder(string directory, bool isHome)
        {
            try
            {
                return _scan(directory, isHome ? PortableAssetCopier.PastedSubfolder : null);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Global search: could not scan [{Directory}]", directory);
                return null;
            }
        }

        /// <summary>
        /// A listed file turned out to be gone: re-reads whatever listed it (the song or slide block library,
        /// otherwise the media folders).
        /// </summary>
        public void Forget(GlobalSearchResult missing)
        {
            var owners = _libraries()
                .Where(l => l is SongLibrary or SlideBlockLibrary)
                .Where(l => l.Items.Any(i => string.Equals(i.FullFilePath, missing.FullPath,
                    StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (owners.Count == 0) _ = RefreshAsync();
            foreach (var library in owners) library.TriggerRefresh();
        }

        public IReadOnlyList<GlobalSearchResult> Search(string? term)
        {
            var tokens = (term ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return Array.Empty<GlobalSearchResult>();

            var cache = IsCurrent ? _cache : null;
            var results = new List<GlobalSearchResult>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(GlobalSearchResult result)
            {
                if (seen.Add(result.FullPath)) results.Add(result);
            }

            bool Matches(string name) => tokens.All(t => name.Contains(t, StringComparison.OrdinalIgnoreCase));

            // Home last, so a file also reachable through a more specific library is listed under that one.
            foreach (var library in _libraries().OrderBy(l => l.IsHome))
            {
                switch (library)
                {
                    case SongLibrary songs:
                        foreach (var (item, titleMatch) in songs.SearchRanked(tokens))
                            Add(new GlobalSearchResult(GlobalResultKind.Song, item.Title, item.FullFilePath,
                                library.Label, titleMatch));
                        break;
                    case SlideBlockLibrary blocks:
                        foreach (var item in blocks.Items.Where(i => Matches(i.Title)))
                            Add(new GlobalSearchResult(GlobalResultKind.SlideBlock, item.Title, item.FullFilePath,
                                library.Label, true));
                        break;
                    default:
                        if (cache == null || !cache.Files.TryGetValue(Key(library), out var files)) break;
                        foreach (var file in files.Where(f => Matches(f.Name)))
                            Add(new GlobalSearchResult(file.Kind, file.Name, file.FullPath,
                                Location(library.Label, file.RelativeFolder), true));
                        break;
                }
            }

            var natural = new NaturalSortStringComparer(StringComparison.OrdinalIgnoreCase);
            return results
                .OrderByDescending(r => r.TitleMatch)
                .ThenBy(r => r.Title, natural)
                .ThenBy(r => r.Location, natural)
                .ToList();
        }

        /// <summary>Signals when results may differ: a scan progressed, a song index became ready, a list changed.</summary>
        public IObservable<Unit> ObserveChanges() => _librariesReplaced
            .StartWith(Unit.Default)
            .Select(_ => LibraryChanges(_libraries()))
            .SwitchLatest()
            .Merge(_scanned);

        private static IObservable<Unit> LibraryChanges(IReadOnlyList<Library> libraries)
        {
            var sources = new List<IObservable<Unit>>();
            foreach (var library in libraries)
            {
                sources.Add(Observable.FromEventPattern<NotifyCollectionChangedEventHandler, NotifyCollectionChangedEventArgs>(
                        h => library.Items.CollectionChanged += h, h => library.Items.CollectionChanged -= h)
                    .Select(_ => Unit.Default));
                if (library is SongLibrary songs)
                    sources.Add(songs.WhenAnyValue(x => x.IsIndexReady).Skip(1).Select(_ => Unit.Default));
            }

            return sources.Merge();
        }

        private List<Library> MediaLibraries() => _libraries()
            .Where(l => l is not SongLibrary and not SlideBlockLibrary && !string.IsNullOrWhiteSpace(l.Config.Directory))
            .ToList();

        private static string Key(Library library) => $"{library.Config.Directory}|{library.IsHome}";

        private static string Signature(IEnumerable<Library> media) => string.Join("\n", media.Select(Key));

        private static string Location(string label, string relativeFolder) => relativeFolder.Length == 0
            ? label
            : label + " > " + string.Join(" > ",
                relativeFolder.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries));
    }
}

using System;
using System.IO;
using System.Reactive.Linq;
using System.Threading;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Rendering;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Services
{
    /// <summary>
    /// Feeds <see cref="RenderServices.CustomFonts"/> from the <c>Fonts</c> folder of the media library, and keeps it
    /// current: it reloads when the library path changes and (debounced) when a file in the folder is added, removed
    /// or replaced. The registry's <c>Changed</c> event is raised on a worker thread: marshal to the UI before touching
    /// controls.
    /// </summary>
    public static class CustomFontService
    {
        public const string FolderName = "Fonts";

        private static readonly object Gate = new();
        private static IDisposable? _prefsSubscription;
        private static FileSystemWatcher? _watcher;
        private static Timer? _debounce;

        /// <summary>The fonts folder inside <paramref name="mediaLibraryPath"/>, or null if there is no library.</summary>
        public static string? FolderFor(string? mediaLibraryPath) =>
            string.IsNullOrWhiteSpace(mediaLibraryPath) ? null : Path.Combine(mediaLibraryPath, FolderName);

        /// <summary>Starts following the media library path of <paramref name="prefs"/>. Calling it again restarts.</summary>
        public static void Start(AppPreferencesViewModel prefs)
        {
            lock (Gate)
            {
                _prefsSubscription?.Dispose();
                _prefsSubscription = prefs.WhenAnyValue(p => p.MediaLibraryPath)
                    .DistinctUntilChanged()
                    .Subscribe(path => Follow(FolderFor(path)));
            }
        }

        /// <summary>Stops watching and forgets the loaded fonts.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                _prefsSubscription?.Dispose();
                _prefsSubscription = null;
                StopWatching();
            }
            RenderServices.CustomFonts.Load(null);
        }

        /// <summary>
        /// Rescans the fonts folder of the current media library now (and restarts the folder watcher). For the
        /// "Refresh fonts" button, for when a drive was not ready at startup or the watcher missed a change.
        /// </summary>
        /// <returns>A one-line summary for the user.</returns>
        public static string Refresh()
        {
            var libraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
            Log.Information("Custom fonts: refresh requested (media library [{Library}])", libraryPath);
            var folder = FolderFor(libraryPath);
            Follow(folder);
            return Describe(folder);
        }

        /// <summary>One line on what the registry holds, e.g. "3 font families (7 faces) in V:\Media\Fonts".</summary>
        public static string Describe(string? folder)
        {
            var registry = RenderServices.CustomFonts;
            if (folder == null) return "No media library is set, so there is no Fonts folder.";
            if (!Directory.Exists(folder)) return $"Fonts folder not found: {folder}";

            var text = $"{registry.Families.Count} font families ({registry.FaceCount} faces) in {folder}";
            if (registry.SkippedFiles.Count > 0)
                text += $"; {registry.SkippedFiles.Count} file(s) skipped (see the log)";
            return text;
        }

        private static void Follow(string? folder)
        {
            Log.Information("Custom fonts: following [{Folder}]", folder);
            lock (Gate)
            {
                StopWatching();
                try
                {
                    // a visible folder tells the user where fonts go
                    if (folder != null && Directory.Exists(Path.GetDirectoryName(folder)) && !Directory.Exists(folder))
                    {
                        Directory.CreateDirectory(folder);
                        Log.Information("Custom fonts: created the fonts folder [{Folder}]", folder);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Could not create the fonts folder [{Folder}]", folder);
                }

                if (folder != null && Directory.Exists(folder))
                {
                    try
                    {
                        _watcher = new FileSystemWatcher(folder)
                        {
                            IncludeSubdirectories = true,
                            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
                                           | NotifyFilters.Size,
                        };
                        _watcher.Created += OnFolderChanged;
                        _watcher.Deleted += OnFolderChanged;
                        _watcher.Renamed += OnFolderChanged;
                        _watcher.Changed += OnFolderChanged;
                        _watcher.EnableRaisingEvents = true;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "Could not watch the fonts folder [{Folder}]", folder);
                    }
                }
            }

            Reload(folder);
        }

        private static void StopWatching()
        {
            _debounce?.Dispose();
            _debounce = null;
            if (_watcher == null) return;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }

        private static void OnFolderChanged(object? sender, FileSystemEventArgs e)
        {
            Log.Debug("Custom fonts: {Change} [{Path}], reloading shortly", e.ChangeType, e.FullPath);
            lock (Gate)
            {
                // a copy raises several events and the file may still be locked by the copier: wait for quiet
                _debounce?.Dispose();
                var folder = RenderServices.CustomFonts.Folder;
                _debounce = new Timer(_ => Reload(folder), null, TimeSpan.FromMilliseconds(800), Timeout.InfiniteTimeSpan);
            }
        }

        private static void Reload(string? folder)
        {
            try
            {
                RenderServices.CustomFonts.Load(folder); // logs what it found
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to load custom fonts from [{Folder}]", folder);
            }
        }
    }
}

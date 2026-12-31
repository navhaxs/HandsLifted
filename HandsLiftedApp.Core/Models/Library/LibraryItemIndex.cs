using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reactive.Subjects;
using System.Xml.Serialization;
using DebounceThrottle;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Utils;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// App-wide, UUID-keyed cache of library items (songs, slide blocks) shared across every
    /// configured library of that kind. Playlist item instances resolve against it instead of
    /// holding content locally, so an edit made from one playlist is immediately visible from
    /// any other playlist referencing the same item (write-through to the library file).
    ///
    /// Type-specific behaviour (how paths are stored on disk) lives in the three hooks:
    /// <see cref="OnRegistering"/>, <see cref="BeforeSave"/> and <see cref="AfterSave"/>.
    /// </summary>
    public abstract class LibraryItemIndex<T> where T : Item
    {
        protected sealed record Entry(T Item, string FilePath, string LibraryDirectory);

        private readonly ConcurrentDictionary<Guid, Entry> _byId = new();
        private readonly ConcurrentDictionary<string, Guid> _uuidByPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<Guid, DebounceDispatcher> _saveDebouncers = new();
        private readonly Subject<Guid> _changed = new();
        private readonly Subject<Guid> _removed = new();
        private readonly Subject<Guid> _registered = new();
        private readonly Subject<(Guid Id, Exception Error)> _saveFailed = new();

        /// <summary>Raised when an item's content changed (see <see cref="NotifyChanged"/>).</summary>
        public IObservable<Guid> Changed => _changed;

        /// <summary>Raised when an item was dropped from the index (see <see cref="Unregister"/>).</summary>
        public IObservable<Guid> Removed => _removed;

        /// <summary>
        /// Raised when an id enters the index (not when a known id only has its file path refreshed), so
        /// an instance showing "missing" can pick the item up again when its file reappears.
        /// </summary>
        public IObservable<Guid> Registered => _registered;

        /// <summary>
        /// Fires when a debounced write-through save to disk fails. No generic app-wide
        /// error-toast mechanism exists in this codebase: this hook lets UI code subscribe later
        /// without the index taking a UI dependency. Failures are always visible via Log.Error.
        /// </summary>
        public IObservable<(Guid Id, Exception Error)> SaveFailed => _saveFailed;

        public int Count => _byId.Count;

        /// <summary>Extension of files this index writes when it creates one (<see cref="ImportAndCache"/>).</summary>
        protected virtual string FileExtension => ".xml";

        /// <summary>Called once when an item is first registered (not on a re-register of the same UUID).</summary>
        protected abstract void OnRegistering(T item, string libraryDirectory);

        /// <summary>Called just before serialising an item to disk. The returned token is passed to <see cref="AfterSave"/>.</summary>
        protected abstract object? BeforeSave(T item, string libraryDirectory);

        /// <summary>Always called after a save attempt (success or failure) to restore in-memory state.</summary>
        protected abstract void AfterSave(T item, object? token);

        /// <summary>Called when an item leaves the index (see <see cref="Unregister"/>); detach anything attached in <see cref="OnRegistering"/>.</summary>
        protected virtual void OnUnregistered(T item) { }

        /// <summary>
        /// The object actually serialised: the item itself by default. A type whose disk form differs
        /// from its in-memory form can return a rewritten copy here instead of mutating the shared
        /// live object (mutating it would raise change notifications, and so re-trigger a save).
        /// </summary>
        protected virtual T SerializableCopy(T item, string libraryDirectory) => item;

        public T? Resolve(Guid id) => _byId.TryGetValue(id, out var entry) ? entry.Item : null;

        /// <summary>
        /// Registers an item already known to have a file at filePath (e.g. from a library scan).
        /// If this UUID already has a live cached object, the existing object identity wins and only
        /// its file/directory bookkeeping is refreshed, so in-flight edits keep pointing at the one
        /// object actually being edited/rendered rather than a content-equal re-parsed copy.
        /// </summary>
        /// <summary>The library file an item is saved to, or null if it is not registered.</summary>
        public string? FilePathOf(Guid id) => _byId.TryGetValue(id, out var entry) ? entry.FilePath : null;

        public void Register(T item, string filePath, string libraryDirectory)
        {
            if (_byId.TryGetValue(item.UUID, out var existing))
            {
                _byId[item.UUID] = existing with { FilePath = filePath, LibraryDirectory = libraryDirectory };
                return;
            }

            OnRegistering(item, libraryDirectory);
            _byId[item.UUID] = new Entry(item, filePath, libraryDirectory);
            _registered.OnNext(item.UUID);
        }

        /// <summary>
        /// Registers an item freshly parsed from a library scan, stabilizing its identity across
        /// scans. A file written before Item.UUID persisted to XML has no &lt;UUID&gt; element, so
        /// XmlSerializer leaves the constructor-assigned Guid.NewGuid() in place: a different UUID on
        /// every parse of the same file. Left uncorrected, references never survive a reload.
        ///
        /// Fix: remember the UUID first assigned to each file path. If this path was seen before with
        /// a different UUID, overwrite the freshly-parsed item's UUID with the remembered one before
        /// registering, and persist it once so future parses read the real value from the file.
        /// </summary>
        public void RegisterFromScan(T item, string filePath, string libraryDirectory)
        {
            if (_uuidByPath.TryGetValue(filePath, out var stableId))
            {
                // Already stabilized earlier this session - trust the remembered value.
                if (item.UUID != stableId)
                {
                    // Only a file with no persisted UUID needs the remembered one. A file that carries its own
                    // is the truth (it may have been replaced by another item since the last scan).
                    if (!File.Exists(filePath) || FileLacksPersistedUuid(filePath)) item.UUID = stableId;
                    else _uuidByPath[filePath] = item.UUID;
                }
                Register(item, filePath, libraryDirectory);
                return;
            }

            // First sighting of this path this session. Only stamp the file if it genuinely has no
            // persisted UUID yet - checking the in-memory map alone would treat every file as "first
            // seen" on every launch (the map starts empty), causing a rewrite sweep on every startup.
            var needsStamp = FileLacksPersistedUuid(filePath);
            _uuidByPath[filePath] = item.UUID;
            Log.Debug("{Index}: scanned {Title} Id={Id} PersistedUuid={Persisted} File={FilePath}",
                GetType().Name, item.Title, item.UUID, !needsStamp, filePath);
            Register(item, filePath, libraryDirectory);
            if (needsStamp)
            {
                NotifyChanged(item.UUID);
            }
        }

        private static bool FileLacksPersistedUuid(string filePath)
        {
            try
            {
                return !File.ReadAllText(filePath).Contains("<UUID>", StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "LibraryItemIndex: failed to check {FilePath} for a persisted UUID; assuming it has one", filePath);
                return false;
            }
        }

        /// <summary>
        /// Registers content that has no known library file yet (a brand-new item, or inline data
        /// being migrated) by writing it to a new file under libraryDirectory and registering it.
        /// </summary>
        /// <returns>The path of the file written.</returns>
        public string ImportAndCache(T item, string libraryDirectory)
        {
            var baseName = FilenameUtils.ReplaceInvalidChars(
                string.IsNullOrWhiteSpace(item.Title) ? item.UUID.ToString() : item.Title);
            var filePath = Path.Combine(libraryDirectory, baseName + FileExtension);

            // Never overwrite another item's file: two items can share a title. The item's own file is reused.
            var ownPath = _byId.TryGetValue(item.UUID, out var own) ? own.FilePath : null;
            for (var n = 2; File.Exists(filePath) && !string.Equals(filePath, ownPath, StringComparison.OrdinalIgnoreCase); n++)
                filePath = Path.Combine(libraryDirectory, $"{baseName} ({n}){FileExtension}");

            SaveToDisk(item.UUID, item, filePath, libraryDirectory);
            // Go through Register (not _byId directly) so this path also gets OnRegistering and the
            // existing-object-identity-wins behaviour.
            Register(item, filePath, libraryDirectory);
            return filePath;
        }

        /// <summary>
        /// Drops an item from the index (its library file was deleted). Raises <see cref="Removed"/>.
        /// A save still pending for it is discarded. Returns false if the id was not registered.
        /// </summary>
        public bool Unregister(Guid id)
        {
            if (!_byId.TryRemove(id, out var entry))
                return false;

            _saveDebouncers.TryRemove(id, out _);
            foreach (var path in _uuidByPath.Keys)
            {
                if (_uuidByPath.TryGetValue(path, out var mapped) && mapped == id)
                    _uuidByPath.TryRemove(path, out _);
            }

            OnUnregistered(entry.Item);
            _removed.OnNext(id);
            return true;
        }

        /// <summary>
        /// Call after mutating a resolved item's content. Notifies every instance referencing this
        /// UUID to re-render, and debounces a save of the new content to disk.
        /// </summary>
        public void NotifyChanged(Guid id)
        {
            _changed.OnNext(id);

            if (!_byId.ContainsKey(id))
                return;

            var debouncer = _saveDebouncers.GetOrAdd(id, _ => new DebounceDispatcher(500));
            debouncer.Debounce(() =>
            {
                // Re-read: the item may have been unregistered, or re-registered with a new path, meanwhile.
                if (_byId.TryGetValue(id, out var entry))
                    SaveToDisk(id, entry.Item, entry.FilePath, entry.LibraryDirectory);
            });
        }

        /// <summary>Writes the current in-memory content for `id` to disk immediately, bypassing the debounce.</summary>
        public void SaveNow(Guid id)
        {
            if (_byId.TryGetValue(id, out var entry))
                SaveToDisk(id, entry.Item, entry.FilePath, entry.LibraryDirectory);
        }

        /// <summary>
        /// Immediately writes every item that has had a debounced save scheduled this session,
        /// bypassing the debounce delay. Call on app shutdown so an edit made within the last
        /// debounce window isn't lost; the still-pending debounced call may re-write the same
        /// content afterwards, which is harmless.
        /// </summary>
        public void FlushPendingSaves()
        {
            foreach (var id in _saveDebouncers.Keys)
                SaveNow(id);
        }

        private void SaveToDisk(Guid id, T item, string filePath, string libraryDirectory)
        {
            // The restore (AfterSave) must run in a finally: if Serialize throws partway through, the
            // shared object would otherwise be left holding disk-form paths in memory for the session.
            object? token = null;
            try
            {
                token = BeforeSave(item, libraryDirectory);

                var toWrite = SerializableCopy(item, libraryDirectory);
                var serializer = new XmlSerializer(typeof(T));
                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    serializer.Serialize(stream, toWrite);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "{Index}: failed to save {FilePath}", GetType().Name, filePath);
                _saveFailed.OnNext((id, ex));
            }
            finally
            {
                AfterSave(item, token);
            }
        }
    }
}

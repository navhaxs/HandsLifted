using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Media;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Portal;
using System.IO;

namespace HandsLiftedApp.Core.PortalSync
{
    /// <summary>
    /// The desktop's side of the portal: sign in, pull the server's songs / themes / plans into the local libraries, and turn a
    /// plan into a playlist file. Pull-only for now; pushing desktop edits back is not built. Create it on the UI thread and call
    /// <see cref="PullAsync"/> from there (the apply step touches UI-thread-only collections).
    /// </summary>
    public sealed class PortalSyncService : ILivePullSource
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        private readonly string _statePath;
        private PortalClient? _client;

        // One pull or push at a time: a background pull must not interleave with a person's push or conflict resolution
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly System.Collections.Generic.List<PortalConflict> _conflicts = new();

        /// <summary>Songs and themes changed both here and on the portal that still need a decision. Shared by the Portal Sync
        /// window and the background pull, so a conflict found while the window is closed is waiting when it opens.</summary>
        public System.Collections.Generic.IReadOnlyList<PortalConflict> Conflicts => _conflicts;

        /// <summary>The plans from the latest pull.</summary>
        public System.Collections.Generic.IReadOnlyList<PlanRecord> Plans { get; private set; } = Array.Empty<PlanRecord>();

        public DateTimeOffset? LastSynced { get; private set; }

        /// <summary>Raised on the UI thread when the conflicts, the plans or the last-synced time changed.</summary>
        public event Action? Changed;

        public bool SignedIn => Session != null;

        public void SetConflicts(System.Collections.Generic.IEnumerable<PortalConflict> conflicts)
        {
            var list = conflicts.ToList();
            _conflicts.Clear();
            _conflicts.AddRange(list);
            Changed?.Invoke();
        }

        /// <summary>Keeps the list as is, minus what was settled, plus anything new the portal just reported.</summary>
        public void MergeConflicts(System.Collections.Generic.IEnumerable<PortalConflict> found)
        {
            var fresh = found.ToList();
            var kept = _conflicts.Where(c => fresh.All(f => f.Id != c.Id)).ToList();
            SetConflicts(fresh.Concat(kept));
        }

        public void RemoveConflict(Guid id) => SetConflicts(_conflicts.Where(c => c.Id != id).ToList());

        public void SetAutoPull(bool on)
        {
            State.AutoPull = on;
            Save();
        }

        public PortalSyncState State { get; }

        /// <summary>Media kept on the portal, cached on this computer (<c>Portal media</c> in the app data folder). Songs and themes pulled
        /// from the portal point at files in this cache, so they play with no network.</summary>
        public ServerMediaStore MediaStore { get; }

        public PortalSyncService(string? statePath = null, string? mediaCacheDirectory = null, string? mediaOverridesFile = null)
        {
            _statePath = statePath ?? Path.Combine(Constants.APP_DATA_DIR, "portal-sync.json");
            State = PortalSyncState.Load(_statePath);
            MediaStore = new ServerMediaStore(
                mediaCacheDirectory ?? Path.Combine(Constants.APP_DATA_DIR, "Portal media"),
                () => _client is { Session: { Token.Length: > 0 } } c ? c.DownloadMediaAsync : null,
                // next to the cache, not inside it: clearing the cache must not forget which files this computer was told to use
                mediaOverridesFile ?? (mediaCacheDirectory == null ? Path.Combine(Constants.APP_DATA_DIR, "portal-media-overrides.json") : null));
        }

        /// <summary>Makes this computer use <paramref name="path"/> for a portal file (the offline copy), then re-points the themes and
        /// songs that use it. A file that is not the portal's exact file (different checksum) is refused unless
        /// <paramref name="allowMismatch"/>. Returns the check result. Call on the UI thread.</summary>
        public async Task<MediaStatus> SetMediaOverrideAsync(MediaRef media, string path, bool allowMismatch, CancellationToken ct = default)
        {
            var status = await MediaStore.CheckFileAsync(media, path, ct);
            if (status == MediaStatus.Missing || (status == MediaStatus.ChecksumMismatch && !allowMismatch)) return status;
            MediaStore.SetOverride(media, path);
            ReconcileMedia();
            return status;
        }

        /// <summary>Goes back to the downloaded copy of a portal file. Call on the UI thread.</summary>
        public bool ClearMediaOverride(MediaRef media)
        {
            if (!MediaStore.ClearOverride(media)) return false;
            ReconcileMedia();
            return true;
        }

        /// <summary>Re-points every theme and song whose media path is a portal file at the file this computer should use now (the
        /// local override when it exists, the cache otherwise), so a changed override takes effect without a new pull.
        /// Call on the UI thread.</summary>
        public int ReconcileMedia()
        {
            var map = MediaStore.CreatePathMap();
            string? Fix(string? path)
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                var media = map.ToRef(path);
                if (media.Kind != MediaKind.Server) return null;
                var wanted = map.ToPath(media);
                return wanted != null && !string.Equals(wanted, path, StringComparison.OrdinalIgnoreCase) ? wanted : null;
            }

            return Repoint(Fix);
        }

        /// <summary>Rewrites the media path of every theme and song for which <paramref name="fix"/> returns a new path, saving what
        /// changed. Returns how many themes/songs changed. Call on the UI thread.</summary>
        private int Repoint(Func<string?, string?> fix)
        {
            string? Fix(string? path) => fix(path);
            var changed = 0;
            var themes = Globals.Instance.SlideThemeLibrary;
            foreach (var t in themes.Themes.ToList())
            {
                var touched = false;
                if (Fix(t.BackgroundGraphicFilePath) is { } bg) { t.BackgroundGraphicFilePath = bg; touched = true; }
                if (Fix(t.DefaultMotionBackgroundVideoPath) is { } mv) { t.DefaultMotionBackgroundVideoPath = mv; touched = true; }
                if (touched) { themes.SaveNow(t.Id); changed++; }
            }

            var songs = Globals.Instance.SongLibraryIndex;
            foreach (var s in songs.AllSongs().ToList())
            {
                if (Fix(s.MotionBackgroundVideoPath) is not { } v) continue;
                s.MotionBackgroundVideoPath = v;
                songs.NotifyChanged(s.UUID);
                songs.SaveNow(s.UUID);
                changed++;
            }

            return changed;
        }

        public PortalSession? Session => _client?.Session is { Token.Length: > 0 } s ? s : null;

        private PortalClient ClientFor(string url)
        {
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw new PortalException("Enter the portal address, for example https://portal.example.org");
            return new PortalClient(Http, uri);
        }

        /// <summary>Resumes the sign-in kept from last time, if the server still accepts its token.</summary>
        public async Task<bool> TryResumeAsync(CancellationToken ct = default)
        {
            if (State.Token.Length == 0 || State.ServerUrl.Length == 0) return false;
            try
            {
                var client = ClientFor(State.ServerUrl);
                if (!await client.ResumeAsync(State.Token, ct)) { State.Token = ""; Save(); return false; }
                _client = client;
                State.Token = client.Session!.Token;
                State.Email = client.Session.Email;
                Save();
                return true;
            }
            catch (PortalException)
            {
                return false; // offline or unreachable: stay signed out, keep the token for next time
            }
        }

        public async Task<PortalSession> SignInAsync(string url, string email, string password, CancellationToken ct = default)
        {
            var client = ClientFor(url);
            var session = await client.SignInAsync(email.Trim(), password, ct);
            _client = client;
            // another portal has other records and versions: what was pulled from the old one says nothing about it
            if (!string.Equals(State.ServerUrl.TrimEnd('/'), url.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) State.LastPull = null;
            State.ServerUrl = url.Trim();
            State.Email = session.Email;
            State.Token = session.Token;
            Save();
            return session;
        }

        public void SignOut()
        {
            _client?.SignOut();
            _client = null;
            State.Token = "";
            Save();
            Plans = Array.Empty<PlanRecord>();
            SetConflicts(Array.Empty<PortalConflict>());
        }

        /// <summary>How far back an incremental pull looks before the last pull's server time. Re-seeing a record is harmless
        /// (it hashes the same or is skipped), missing one is not, so this is deliberately generous.</summary>
        internal static readonly TimeSpan PullOverlap = TimeSpan.FromMinutes(2);

        /// <summary>Fetches what a pull needs. Songs and themes come since the last pull (everything when <paramref name="full"/> or
        /// when there has been no pull); plans always come whole, because the window lists them and they are few.</summary>
        internal static async Task<PullResponse> FetchAsync(
            Func<DateTimeOffset?, string[], Task<PullResponse>> fetch, PortalSyncState state, bool full)
        {
            DateTimeOffset? since = full || state.LastPull == null ? null : state.LastPull.Value - PullOverlap;
            var libraries = await fetch(since, new[] { "songs", "themes" });
            var plans = await fetch(null, new[] { "plans" });
            return libraries with { Records = libraries.Records.Concat(plans.Records).ToList() };
        }

        /// <summary>Pulls from the server and applies it: only what changed since the last pull, or everything when
        /// <paramref name="full"/> (a full pull also re-lists conflicts the incremental one no longer sees). Waits for any pull
        /// or push in progress. Call on the UI thread.</summary>
        public async Task<PullReport> PullAsync(bool full = false, CancellationToken ct = default)
        {
            await _gate.WaitAsync(ct);
            try { return (await PullCoreAsync(full, null, ct))!; }
            finally { _gate.Release(); }
        }

        /// <summary>The background pull: only what changed, and nothing at all when <paramref name="proceed"/> says no at the
        /// moment the fetched changes are about to be applied (the projector may have come on while the request was out).
        /// Null = nothing was applied (held, or another pull or push was running). The pull time is not moved on when held, so
        /// the next pull covers the same ground. Call on the UI thread.</summary>
        public async Task<PullReport?> PullWhileAsync(Func<bool> proceed, CancellationToken ct = default)
        {
            if (!await _gate.WaitAsync(0, ct)) return null;
            try { return await PullCoreAsync(false, proceed, ct); }
            finally { _gate.Release(); }
        }

        private async Task<PullReport?> PullCoreAsync(bool full, Func<bool>? proceed, CancellationToken ct)
        {
            var client = _client ?? throw new PortalException("Sign in first.");
            var wasFull = full || State.LastPull == null;
            var pull = await FetchAsync((since, collections) => client.PullAsync(since, collections, ct), State, full);
            if (proceed != null && !proceed()) return null;
            var report = Applier().Apply(pull) with { Full = wasFull };
            report = await FetchMediaAsync(report, pull, ct);
            ReconcileMedia();
            Save();
            Plans = report.Plans;
            LastSynced = DateTimeOffset.Now;
            // a full pull sees every conflict there is, so it replaces the list; a pull of changes only sees the changed ones
            if (report.Full) SetConflicts(report.Conflicts);
            else MergeConflicts(report.Conflicts);
            return report;
        }

        /// <summary>Fetches the media files the pulled songs and themes use and this computer lacks, so Sunday needs no network.
        /// Never fails the pull: what could not be fetched is reported and retried by the next pull (a full one re-checks all).</summary>
        private async Task<PullReport> FetchMediaAsync(PullReport report, PullResponse pull, CancellationToken ct)
        {
            var refs = MediaRefs.ServerRefsIn(pull.Records);
            if (refs.Count == 0) return report;
            var result = await MediaStore.PrefetchAsync(refs, null, ct);
            return report with
            {
                MediaDownloaded = result.Downloaded,
                MediaFailed = result.Failed,
                Notes = report.Notes.Concat(result.Failed.Select(f => "Media not downloaded: " + f)).ToList(),
            };
        }

        /// <summary>Sets where this computer's Google Drive folder is (empty clears it). Only a full path to an existing folder is
        /// accepted. Songs and themes already on this computer are re-pointed on the next pull that touches them.</summary>
        public void SetDriveRoot(string path)
        {
            path = path.Trim();
            if (path.Length > 0)
            {
                if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Choose the Google Drive folder by its full path.", nameof(path));
                if (!System.IO.Directory.Exists(path)) throw new DirectoryNotFoundException("That folder does not exist.");
            }

            var old = State.DriveRoot;
            State.DriveRoot = path;
            Save();

            // Drive files already on this computer follow the folder: the same path under the new one (or the "not set" marker)
            string? Move(string? p)
            {
                if (string.IsNullOrWhiteSpace(p)) return null;
                string? relative = null;
                if (p.StartsWith(DriveMountMediaStore.UnmountedPrefix, StringComparison.Ordinal)) relative = p[DriveMountMediaStore.UnmountedPrefix.Length..];
                else if (old.Length > 0 && Path.IsPathFullyQualified(p) && Utils.RelativeFilePathResolver.IsUnderDirectory(old, p))
                    relative = Path.GetRelativePath(old, p).Replace(Path.DirectorySeparatorChar, '/');
                if (relative == null) return null;
                var wanted = path.Length == 0
                    ? DriveMountMediaStore.UnmountedPrefix + relative
                    : Path.Combine(path, relative.Replace('/', Path.DirectorySeparatorChar));
                return string.Equals(wanted, p, StringComparison.Ordinal) ? null : wanted;
            }

            Repoint(Move);
        }

        /// <summary>The path map for songs and themes: portal files (cache / local override), then Google Drive files under the Drive
        /// folder, everything else as a Local ref.</summary>
        public MediaPathMap CreateMediaMap()
        {
            var server = MediaStore.CreatePathMap();
            var drive = DriveMountMediaStore.CreatePathMap(() => State.DriveRoot.Length == 0 ? null : State.DriveRoot);
            return new MediaPathMap
            {
                ToRef = path => server.ToRef(path) is { Kind: MediaKind.Server } s ? s : drive.ToRef(path),
                ToPath = media => media.Kind == MediaKind.Drive ? drive.ToPath(media) : server.ToPath(media),
            };
        }

        private PortalSyncApplier Applier() =>
            new(Globals.Instance.SongLibraryIndex, Globals.Instance.SlideThemeLibrary, SongLibraryDirectory, State, CreateMediaMap());

        private PortalSyncPusher Pusher() =>
            new(Globals.Instance.SongLibraryIndex, Globals.Instance.SlideThemeLibrary, State, CreateMediaMap());

        /// <summary>Songs and themes here that the server does not have in this form. Call on the UI thread.</summary>
        public System.Collections.Generic.IReadOnlyList<PushCandidate> FindPushCandidates()
        {
            if (Session is not { CanEditLibrary: true })
                throw new PortalException("Only an admin or editor can send songs and themes to the portal.");
            return Pusher().FindCandidates();
        }

        /// <summary>Sends the chosen records. The server refuses any that someone changed there since the last pull; those are
        /// merged with the portal's copy part by part and sent again when the parts do not clash (up to three rounds, in case the
        /// portal changes yet again), otherwise they come back as conflicts to decide.</summary>
        public async Task<PushReport> PushAsync(System.Collections.Generic.IReadOnlyList<PushCandidate> chosen, CancellationToken ct = default)
        {
            var client = _client ?? throw new PortalException("Sign in first.");
            if (Session is not { CanEditLibrary: true })
                throw new PortalException("Only an admin or editor can send songs and themes to the portal.");
            if (chosen.Count == 0) return new PushReport(0, Array.Empty<string>());

            await _gate.WaitAsync(ct);
            try
            {
                return await PushLockedAsync(client, chosen, ct);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<PushReport> PushLockedAsync(PortalClient client, System.Collections.Generic.IReadOnlyList<PushCandidate> chosen, CancellationToken ct)
        {
            var pusher = Pusher();
            var accepted = 0;
            var notes = new System.Collections.Generic.List<string>();
            var merges = new System.Collections.Generic.List<string>();
            var conflicts = new System.Collections.Generic.List<PortalConflict>();
            var pending = chosen;
            for (var round = 0; round < 3 && pending.Count > 0; round++)
            {
                var result = await client.PushAsync(pusher.Build(pending), ct);
                var report = pusher.Record(pending, result, Applier());
                accepted += report.Accepted;
                notes.AddRange(report.Notes);
                merges.AddRange(report.Merges);
                conflicts.AddRange(report.Conflicts);
                pending = report.Retry;
            }

            foreach (var left in pending)
                notes.Add($"\"{left.Name}\" was not sent: the portal copy kept changing while merging; send it again.");
            Save();
            return new PushReport(accepted, notes, conflicts) { Merges = merges };
        }

        /// <summary>Settles a conflict part by part: the person's choice for each part both sides changed (mine where not given)
        /// is merged into this computer's copy, then sent to the portal when this user can edit the library. This computer's
        /// previous copy is saved to <c>Portal conflict backups</c> first.</summary>
        public async Task<PushReport> ResolvePartsAsync(
            PortalConflict conflict, System.Collections.Generic.IReadOnlyDictionary<string, MergeSide> choices, CancellationToken ct = default)
        {
            string? backup = null;
            if (!Applier().ApplyMerge(conflict.Kind, conflict.Id, conflict.Server, choices, json => backup = WriteBackup(conflict.LocalName, json)))
                throw new PortalException("That item is no longer on this computer, or has nothing to merge against: keep one whole copy instead.");
            Save();
            var saved = backup == null ? Array.Empty<string>() : new[] { $"Your previous copy is saved at {backup}" };
            var candidate = new PushCandidate(conflict.Kind, conflict.Id, conflict.LocalName, false);
            if (Session is not { CanEditLibrary: true } || !Pusher().FindCandidates().Any(c => c.Id == conflict.Id))
                return new PushReport(0, Array.Empty<string>()) { Merges = saved }; // nothing differs from the portal now, or this user cannot send: kept here
            var sent = await PushAsync(new[] { candidate }, ct);
            return new PushReport(sent.Accepted, sent.Notes, sent.Conflicts) { Merges = saved.Concat(sent.Merges).ToList() };
        }

        /// <summary>"Keep mine": replaces the portal's copy with this computer's. Call on the UI thread. Fails (and says so) if the
        /// portal copy changed again in the meantime; the returned report then carries the newer conflict.</summary>
        public async Task<PushReport> KeepMineAsync(PortalConflict conflict, CancellationToken ct = default)
        {
            var client = _client ?? throw new PortalException("Sign in first.");
            if (Session is not { CanEditLibrary: true })
                throw new PortalException("Only an admin or editor can send songs and themes to the portal.");
            await _gate.WaitAsync(ct);
            try
            {
                var pusher = Pusher();
                var envelope = pusher.BuildOverwrite(conflict) ?? throw new PortalException("That item is no longer on this computer.");
                var sent = new[] { new PushCandidate(conflict.Kind, conflict.Id, conflict.LocalName, false) };
                var report = pusher.Record(sent, await client.PushAsync(new[] { envelope }, ct));
                Save();
                return report;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>"Keep the portal's": replaces this computer's copy with the portal's. The replaced copy is first written to
        /// <c>Portal conflict backups</c> in the app data folder. Returns the backup file's path (null if nothing was replaced).</summary>
        public string? KeepPortalsCopy(PortalConflict conflict)
        {
            string? path = null;
            var replaced = Applier().Overwrite(conflict, json => path = WriteBackup(conflict.LocalName, json));
            if (replaced) Save();
            return replaced ? path : null;
        }

        /// <summary>Writes this computer's copy to <c>Portal conflict backups</c> in the app data folder; throws (changing nothing)
        /// when it cannot, so a caller that backs up first never replaces anything unsaved.</summary>
        private static string WriteBackup(string name, string json)
        {
            var folder = Path.Combine(Constants.APP_DATA_DIR, "Portal conflict backups");
            Directory.CreateDirectory(folder);
            var invalid = Path.GetInvalidFileNameChars();
            var safeName = string.Concat(name.Select(c => invalid.Contains(c) ? '_' : c));
            var path = Path.Combine(folder, $"{safeName} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json");
            File.WriteAllText(path, json);
            return path;
        }

        public PlanPlaylistResult BuildPlaylist(PlanRecord plan) =>
            PlanPlaylistWriter.Write(plan, Path.Combine(Constants.APP_DATA_DIR, "Portal plans"), ScriptureTranslation,
                id => Globals.Instance.SongLibraryIndex.Resolve(id) != null, CreateMediaMap());

        private static string? SongLibraryDirectory() => LibraryDefinitions().FirstOrDefault(d => d.Type == LibraryType.Song)?.Directory;

        private static string ScriptureTranslation =>
            LibraryDefinitions().FirstOrDefault(d => d.Type == LibraryType.Scripture && !string.IsNullOrWhiteSpace(d.TranslationCode))?.TranslationCode ?? "";

        private static System.Collections.Generic.IEnumerable<LibraryConfig.LibraryDefinition> LibraryDefinitions() =>
            Globals.Instance.MainViewModel?.LibraryViewModel?.LibraryConfig?.LibraryItems
            ?? Enumerable.Empty<LibraryConfig.LibraryDefinition>();

        private void Save()
        {
            try { State.Save(_statePath); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "PortalSync: could not save {Path}", _statePath); }
        }
    }
}

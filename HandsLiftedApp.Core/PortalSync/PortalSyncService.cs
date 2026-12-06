using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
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
    public sealed class PortalSyncService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        private readonly string _statePath;
        private PortalClient? _client;

        public PortalSyncState State { get; }

        public PortalSyncService(string? statePath = null)
        {
            _statePath = statePath ?? Path.Combine(Constants.APP_DATA_DIR, "portal-sync.json");
            State = PortalSyncState.Load(_statePath);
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
        }

        /// <summary>Pulls everything from the server and applies it. Call on the UI thread.</summary>
        public async Task<PullReport> PullAsync(CancellationToken ct = default)
        {
            var client = _client ?? throw new PortalException("Sign in first.");
            var pull = await client.PullAsync(null, new[] { "songs", "themes", "plans" }, ct);
            var report = new PortalSyncApplier(Globals.Instance.SongLibraryIndex, Globals.Instance.SlideThemeLibrary, SongLibraryDirectory, State)
                .Apply(pull);
            Save();
            return report;
        }

        private PortalSyncPusher Pusher() => new(Globals.Instance.SongLibraryIndex, Globals.Instance.SlideThemeLibrary, State);

        /// <summary>Songs and themes here that the server does not have in this form. Call on the UI thread.</summary>
        public System.Collections.Generic.IReadOnlyList<PushCandidate> FindPushCandidates()
        {
            if (Session is not { CanEditLibrary: true })
                throw new PortalException("Only an admin or editor can send songs and themes to the portal.");
            return Pusher().FindCandidates();
        }

        /// <summary>Sends the chosen records. The server refuses any that someone changed there since the last pull.</summary>
        public async Task<PushReport> PushAsync(System.Collections.Generic.IReadOnlyList<PushCandidate> chosen, CancellationToken ct = default)
        {
            var client = _client ?? throw new PortalException("Sign in first.");
            if (Session is not { CanEditLibrary: true })
                throw new PortalException("Only an admin or editor can send songs and themes to the portal.");
            if (chosen.Count == 0) return new PushReport(0, Array.Empty<string>());
            var pusher = Pusher();
            var result = await client.PushAsync(pusher.Build(chosen), ct);
            var report = pusher.Record(chosen, result);
            Save();
            return report;
        }

        public PlanPlaylistResult BuildPlaylist(PlanRecord plan) =>
            PlanPlaylistWriter.Write(plan, Path.Combine(Constants.APP_DATA_DIR, "Portal plans"), ScriptureTranslation,
                id => Globals.Instance.SongLibraryIndex.Resolve(id) != null);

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

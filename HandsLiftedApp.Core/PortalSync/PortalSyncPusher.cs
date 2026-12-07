using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.PortalSync
{
    public enum PushKind { Song, Theme }

    /// <summary>A song or theme on this computer that the server does not have in this form. <see cref="IsNew"/>: never synced
    /// (it came from here), otherwise it was pulled or pushed before and has been edited since.</summary>
    public sealed record PushCandidate(PushKind Kind, Guid Id, string Name, bool IsNew)
    {
        public string Label => $"{(Kind == PushKind.Song ? "Song" : "Theme")}: {Name}  ({(IsNew ? "new here" : "edited here")})";

        public override string ToString() => Label;
    }

    /// <summary>What a push did, in words a person can read.</summary>
    public sealed record PushReport(int Accepted, IReadOnlyList<string> Notes, IReadOnlyList<PortalConflict>? Conflicts = null)
    {
        /// <summary>Records the portal refused because its copy changed: the person can now keep either side.</summary>
        public IReadOnlyList<PortalConflict> Conflicts { get; init; } = Conflicts ?? Array.Empty<PortalConflict>();

        /// <summary>Records that were refused but merged cleanly with the portal's newer copy: send these again.</summary>
        public IReadOnlyList<PushCandidate> Retry { get; init; } = Array.Empty<PushCandidate>();

        /// <summary>Plain-words lines about records merged with the portal's changes on the way.</summary>
        public IReadOnlyList<string> Merges { get; init; } = Array.Empty<string>();

        public string Summary => Notes.Count == 0 ? $"Sent {Accepted}." : $"Sent {Accepted}; {Notes.Count} not sent (see below).";
    }

    /// <summary>
    /// Sends songs and themes from this computer to the portal. Pushing is always an explicit choice of records (never "all"):
    /// <see cref="FindCandidates"/> lists what differs, the person ticks, <see cref="Build"/> + the client's push + <see cref="Record"/>
    /// finish it. A push carries the version last seen (0 = new), so the server refuses it when someone else has changed that
    /// record since: nothing on the server is ever overwritten silently. UI thread only (reads live library objects).
    /// </summary>
    public sealed class PortalSyncPusher
    {
        private readonly SongLibraryIndex _songs;
        private readonly SlideThemeLibrary _themes;
        private readonly PortalSyncState _state;
        private readonly MediaPathMap _media;

        public PortalSyncPusher(SongLibraryIndex songs, SlideThemeLibrary themes, PortalSyncState state, MediaPathMap? media = null)
        {
            _songs = songs;
            _themes = themes;
            _state = state;
            _media = media ?? MediaPathMap.Default;
        }

        private string SongHash(SongItem s) =>
            PortalSyncApplier.Hash(SongMapper.ToRecord(s, 0, DateTimeOffset.UnixEpoch, false, _media));

        private string ThemeHash(BaseSlideTheme t) =>
            PortalSyncApplier.Hash(ThemeMapper.ToRecord(t, 0, DateTimeOffset.UnixEpoch, false, _media));

        /// <summary>Edited-here records first, then never-synced ones, each group by name.</summary>
        public IReadOnlyList<PushCandidate> FindCandidates()
        {
            var found = new List<PushCandidate>();
            foreach (var t in _themes.Themes)
            {
                if (!_state.Applied.TryGetValue(t.Id, out var applied)) found.Add(new PushCandidate(PushKind.Theme, t.Id, ThemeName(t.Name), true));
                else if (applied.Hash != ThemeHash(t)) found.Add(new PushCandidate(PushKind.Theme, t.Id, ThemeName(t.Name), false));
            }

            foreach (var s in _songs.AllSongs())
            {
                if (!_state.Applied.TryGetValue(s.UUID, out var applied)) found.Add(new PushCandidate(PushKind.Song, s.UUID, SongName(s.Title), true));
                else if (applied.Hash != SongHash(s)) found.Add(new PushCandidate(PushKind.Song, s.UUID, SongName(s.Title), false));
            }

            return found.OrderBy(c => c.IsNew).ThenBy(c => c.Kind).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The envelopes to send for the chosen records (themes first, so a song never lands before its theme).</summary>
        public IReadOnlyList<RecordEnvelope> Build(IEnumerable<PushCandidate> chosen)
        {
            var now = DateTimeOffset.UtcNow;
            var envelopes = new List<RecordEnvelope>();
            foreach (var c in chosen.OrderBy(c => c.Kind == PushKind.Theme ? 0 : 1))
            {
                var version = _state.Applied.TryGetValue(c.Id, out var applied) ? applied.Version : 0;
                if (c.Kind == PushKind.Theme)
                {
                    var theme = _themes.Themes.FirstOrDefault(t => t.Id == c.Id);
                    if (theme != null) envelopes.Add(Envelope("themes", c.Id, version, now, ThemeMapper.ToRecord(theme, version, now, false, _media)));
                }
                else if (_songs.Resolve(c.Id) is { } song)
                {
                    envelopes.Add(Envelope("songs", c.Id, version, now, SongMapper.ToRecord(song, version, now, false, _media)));
                }
            }

            return envelopes;
        }

        /// <summary>Notes what the server answered: accepted records count as applied (so they stop showing as edited);
        /// rejected ones stay as they are and are explained.</summary>
        public PushReport Record(IReadOnlyList<PushCandidate> sent, PushResult result, PortalSyncApplier? merger = null)
        {
            var retry = new List<PushCandidate>();
            var merges = new List<string>();
            var notes = new List<string>();
            var accepted = 0;
            var conflicts = new List<PortalConflict>();
            foreach (var r in result.Results)
            {
                var candidate = sent.FirstOrDefault(c => c.Id == r.Id);
                var name = candidate?.Name ?? r.Id.ToString();
                if (r.Outcome == PushOutcome.Accepted && r.NewVersion is { } version && candidate != null)
                {
                    string? hash = null, json = null;
                    if (candidate.Kind == PushKind.Theme)
                    {
                        if (_themes.Themes.FirstOrDefault(t => t.Id == r.Id) is { } t)
                        {
                            hash = ThemeHash(t);
                            json = PortalJson.Serialize(ThemeMapper.ToRecord(t, version, DateTimeOffset.UnixEpoch, false, _media));
                        }
                    }
                    else if (_songs.Resolve(r.Id) is { } s)
                    {
                        hash = SongHash(s);
                        json = PortalJson.Serialize(SongMapper.ToRecord(s, version, DateTimeOffset.UnixEpoch, false, _media));
                    }

                    if (hash != null) _state.Applied[r.Id] = new AppliedRecord { Version = version, Hash = hash, Base = json };
                    accepted++;
                }
                else
                {
                    if (r.ServerCopy != null && candidate != null && merger != null)
                    {
                        // someone changed it on the portal meanwhile: merge their changes into ours if the parts do not clash
                        var preview = merger.PreviewMerge(candidate.Kind, r.Id, r.ServerCopy);
                        if (preview is { Conflicts.Count: 0 } && merger.ApplyMerge(candidate.Kind, r.Id, r.ServerCopy, null, null))
                        {
                            retry.Add(candidate);
                            merges.Add($"\"{name}\" had changed on the portal too; merged ({preview.Description}) and sent again.");
                            continue;
                        }
                    }

                    var why = r.ServerCopy != null
                        ? "it was changed on the server since you last pulled; choose which version to keep under Conflicts"
                        : (string.IsNullOrWhiteSpace(r.Message) ? "the server refused it" : r.Message);
                    notes.Add($"\"{name}\" was not sent: {why}.");
                    if (r.ServerCopy != null && candidate != null)
                    {
                        var parts = merger?.PreviewMerge(candidate.Kind, r.Id, r.ServerCopy)?.Conflicts ?? Array.Empty<PartConflict>();
                        conflicts.Add(ConflictFrom(candidate, r.ServerCopy) with { Parts = parts });
                    }
                }
            }

            return new PushReport(accepted, notes, conflicts) { Retry = retry, Merges = merges };
        }

        private PortalConflict ConflictFrom(PushCandidate candidate, RecordEnvelope server)
        {
            string serverName;
            try
            {
                serverName = candidate.Kind == PushKind.Theme
                    ? ThemeName(PortalJson.Deserialize<ThemeRecord>(server.Data.GetRawText())?.Name)
                    : SongName(PortalJson.Deserialize<SongRecord>(server.Data.GetRawText())?.Title);
            }
            catch (JsonException)
            {
                serverName = candidate.Name;
            }

            return new PortalConflict(candidate.Kind, candidate.Id, candidate.Name, serverName, server);
        }

        /// <summary>"Keep mine": this computer's copy, carrying the portal's current version so the portal accepts it.</summary>
        public RecordEnvelope? BuildOverwrite(PortalConflict conflict)
        {
            var version = conflict.Server.Meta.Version;
            var now = DateTimeOffset.UtcNow;
            if (conflict.Kind == PushKind.Theme)
                return _themes.Themes.FirstOrDefault(t => t.Id == conflict.Id) is { } theme
                    ? Envelope("themes", conflict.Id, version, now, ThemeMapper.ToRecord(theme, version, now, false, _media)) : null;
            return _songs.Resolve(conflict.Id) is { } song
                ? Envelope("songs", conflict.Id, version, now, SongMapper.ToRecord(song, version, now, false, _media)) : null;
        }

        private static RecordEnvelope Envelope<T>(string collection, Guid id, int version, DateTimeOffset now, T record)
        {
            using var doc = JsonDocument.Parse(PortalJson.Serialize(record));
            return new RecordEnvelope(collection, new RecordMeta(id, version, now), doc.RootElement.Clone());
        }

        private static string ThemeName(string? n) => string.IsNullOrWhiteSpace(n) ? "(unnamed theme)" : n;
        private static string SongName(string? n) => string.IsNullOrWhiteSpace(n) ? "(untitled song)" : n;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.PortalSync
{
    /// <summary>A song or theme changed both here and on the server. <see cref="Server"/> is the portal's current copy, so the
    /// person can keep either: theirs replaces this computer's copy, or this computer's replaces theirs on the portal.</summary>
    public sealed record PortalConflict(PushKind Kind, Guid Id, string LocalName, string ServerName, RecordEnvelope Server)
    {
        public string Label => $"{(Kind == PushKind.Song ? "Song" : "Theme")}: {LocalName}" +
                               (string.Equals(LocalName, ServerName, StringComparison.Ordinal) ? "" : $"  (portal calls it \"{ServerName}\")") +
                               $"  (portal version {Server.Meta.Version})";

        public override string ToString() => Label;
    }

    /// <summary>What a pull changed on this computer, in words a person can read on Saturday.</summary>
    public sealed record PullReport(
        int SongsAdded, int SongsUpdated, int ThemesAdded, int ThemesUpdated,
        IReadOnlyList<string> Notes, IReadOnlyList<PlanRecord> Plans,
        IReadOnlyList<PortalConflict>? Conflicts = null)
    {
        public IReadOnlyList<PortalConflict> Conflicts { get; init; } = Conflicts ?? Array.Empty<PortalConflict>();

        /// <summary>True when this pull looked at everything (so <see cref="Conflicts"/> is the complete list), false when it
        /// only looked at what changed since the last pull.</summary>
        public bool Full { get; init; } = true;

        public string Summary =>
            $"{(Full ? "Pulled everything" : "Pulled changes")}. Songs: {SongsAdded} new, {SongsUpdated} updated. Themes: {ThemesAdded} new, {ThemesUpdated} updated. Plans: {Plans.Count}.";
    }

    /// <summary>
    /// Applies a <see cref="PullResponse"/> to the desktop's song index and theme library. UI thread only (it adds to the
    /// theme library's observable collection).
    ///
    /// The rule that protects local work: a record is only replaced when the copy here is untouched since it was last applied
    /// (its hash still matches <see cref="AppliedRecord.Hash"/>). A song or theme edited here AND changed on the server is left
    /// alone and reported, never overwritten. Server deletions are reported, not applied.
    /// </summary>
    public sealed class PortalSyncApplier
    {
        private readonly SongLibraryIndex _songs;
        private readonly SlideThemeLibrary _themes;
        private readonly Func<string?> _songDirectory;
        private readonly PortalSyncState _state;
        private readonly MediaPathMap _media;

        public PortalSyncApplier(SongLibraryIndex songs, SlideThemeLibrary themes, Func<string?> songDirectory,
            PortalSyncState state, MediaPathMap? media = null)
        {
            _songs = songs;
            _themes = themes;
            _songDirectory = songDirectory;
            _state = state;
            _media = media ?? MediaPathMap.Default;
        }

        public PullReport Apply(PullResponse pull)
        {
            var notes = new List<string>();
            int songsAdded = 0, songsUpdated = 0, themesAdded = 0, themesUpdated = 0;
            var plans = new List<PlanRecord>();
            var conflicts = new List<PortalConflict>();
            var incomplete = false;

            // themes first: songs refer to them
            foreach (var e in pull.Records.Where(r => r.Collection == "themes"))
            {
                var record = PortalJson.Deserialize<ThemeRecord>(e.Data.GetRawText());
                if (record == null) continue;
                var name = string.IsNullOrWhiteSpace(record.Name) ? "(unnamed theme)" : record.Name;
                if (e.Meta.Deleted)
                {
                    if (_themes.Contains(e.Meta.Id)) notes.Add($"Theme \"{name}\" was deleted on the server; it is still here.");
                    continue;
                }

                var incoming = ThemeMapper.ToTheme(record, _media);
                var local = _themes.Themes.FirstOrDefault(t => t.Id == e.Meta.Id);
                var incomingHash = Hash(ThemeMapper.ToRecord(incoming, 0, DateTimeOffset.UnixEpoch, false, _media));
                switch (Decide(e.Meta, local == null ? null : Hash(ThemeMapper.ToRecord(local, 0, DateTimeOffset.UnixEpoch, false, _media)), incomingHash))
                {
                    case Action.Add:
                        _themes.Themes.Add(incoming);
                        themesAdded++;
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Update:
                        local!.CopyFrom(incoming);
                        _themes.SaveNow(local.Id);
                        themesUpdated++;
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Same:
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Conflict:
                        notes.Add($"Theme \"{name}\" was changed here and on the server; kept this computer's version.");
                        conflicts.Add(new PortalConflict(PushKind.Theme, e.Meta.Id, string.IsNullOrWhiteSpace(local!.Name) ? name : local.Name, name, e));
                        break;
                }
            }

            foreach (var e in pull.Records.Where(r => r.Collection == "songs"))
            {
                var record = PortalJson.Deserialize<SongRecord>(e.Data.GetRawText());
                if (record == null) continue;
                var name = string.IsNullOrWhiteSpace(record.Title) ? "(untitled song)" : record.Title;
                if (e.Meta.Deleted)
                {
                    if (_songs.Resolve(e.Meta.Id) != null) notes.Add($"Song \"{name}\" was deleted on the server; it is still here.");
                    continue;
                }

                var incoming = SongMapper.ToSong(record, _media);
                var local = _songs.Resolve(e.Meta.Id);
                var incomingHash = Hash(SongMapper.ToRecord(incoming, 0, DateTimeOffset.UnixEpoch, false, _media));
                switch (Decide(e.Meta, local == null ? null : Hash(SongMapper.ToRecord(local, 0, DateTimeOffset.UnixEpoch, false, _media)), incomingHash))
                {
                    case Action.Add:
                        var directory = _songDirectory();
                        if (string.IsNullOrWhiteSpace(directory))
                        {
                            notes.Add($"Song \"{name}\" was not added: no song library folder is set up (Setup > Song libraries).");
                            incomplete = true;
                            break;
                        }

                        System.IO.Directory.CreateDirectory(directory);
                        _songs.ImportAndCache(incoming, directory);
                        songsAdded++;
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Update:
                        CopyInto(local!, incoming);
                        _songs.NotifyChanged(local!.UUID);
                        _songs.SaveNow(local.UUID);
                        songsUpdated++;
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Same:
                        MarkApplied(e.Meta, incomingHash);
                        break;
                    case Action.Conflict:
                        notes.Add($"Song \"{name}\" was changed here and on the server; kept this computer's version.");
                        conflicts.Add(new PortalConflict(PushKind.Song, e.Meta.Id, string.IsNullOrWhiteSpace(local!.Title) ? name : local.Title, name, e));
                        break;
                }
            }

            foreach (var e in pull.Records.Where(r => r.Collection == "plans" && !r.Meta.Deleted))
            {
                var plan = PortalJson.Deserialize<PlanRecord>(e.Data.GetRawText());
                if (plan != null) plans.Add(plan with { Meta = e.Meta });
            }

            // A song that could not be added must come again next time, and an incremental pull would not bring it back:
            // leave the pull time where it was so the next pull covers the same ground.
            if (!incomplete) _state.LastPull = pull.ServerTime;
            return new PullReport(songsAdded, songsUpdated, themesAdded, themesUpdated, notes,
                plans.OrderByDescending(p => p.Date).ToList(), conflicts);
        }

        /// <summary>"Keep the portal's": replaces this computer's copy with the conflict's server copy and records it as applied.
        /// The replaced local copy is handed to <paramref name="saveBackup"/> (as JSON) before anything changes. UI thread only.</summary>
        public bool Overwrite(PortalConflict conflict, Action<string> saveBackup)
        {
            var e = conflict.Server;
            if (conflict.Kind == PushKind.Theme)
            {
                var record = PortalJson.Deserialize<ThemeRecord>(e.Data.GetRawText());
                var local = _themes.Themes.FirstOrDefault(t => t.Id == conflict.Id);
                if (record == null || local == null) return false;
                var backup = PortalJson.Serialize(ThemeMapper.ToRecord(local, 0, DateTimeOffset.UnixEpoch, false, _media));
                saveBackup(backup);
                var incoming = ThemeMapper.ToTheme(record, _media);
                local.CopyFrom(incoming);
                _themes.SaveNow(local.Id);
                MarkApplied(e.Meta, Hash(ThemeMapper.ToRecord(incoming, 0, DateTimeOffset.UnixEpoch, false, _media)));
                return true;
            }
            else
            {
                var record = PortalJson.Deserialize<SongRecord>(e.Data.GetRawText());
                var local = _songs.Resolve(conflict.Id);
                if (record == null || local == null) return false;
                var backup = PortalJson.Serialize(SongMapper.ToRecord(local, 0, DateTimeOffset.UnixEpoch, false, _media));
                saveBackup(backup);
                var incoming = SongMapper.ToSong(record, _media);
                CopyInto(local, incoming);
                _songs.NotifyChanged(local.UUID);
                _songs.SaveNow(local.UUID);
                MarkApplied(e.Meta, Hash(SongMapper.ToRecord(incoming, 0, DateTimeOffset.UnixEpoch, false, _media)));
                return true;
            }
        }

        private enum Action { Add, Update, Same, Conflict, Skip }

        // localHash: null = not present here. The server record wins only when this computer's copy is untouched.
        private Action Decide(RecordMeta meta, string? localHash, string incomingHash)
        {
            _state.Applied.TryGetValue(meta.Id, out var applied);
            if (localHash == null) return Action.Add;
            if (localHash == incomingHash) return Action.Same;
            var localUntouched = applied != null && applied.Hash == localHash;
            if (applied != null && applied.Version == meta.Version) return Action.Skip; // same server version, edited here: a later push's job
            return localUntouched ? Action.Update : Action.Conflict;
        }

        private void MarkApplied(RecordMeta meta, string hash) =>
            _state.Applied[meta.Id] = new AppliedRecord { Version = meta.Version, Hash = hash };

        internal static string Hash<T>(T record) where T : notnull =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PortalJson.Serialize(record))));

        private static void CopyInto(SongItem target, SongItem source)
        {
            target.Title = source.Title;
            target.Copyright = source.Copyright;
            target.Design = source.Design;
            target.Stanzas = source.Stanzas;
            target.Arrangements = source.Arrangements;
            target.SelectedArrangementId = source.SelectedArrangementId;
            target.Arrangement = source.Arrangement;
            target.StartOnTitleSlide = source.StartOnTitleSlide;
            target.EndOnBlankSlide = source.EndOnBlankSlide;
            target.SlideTransitionDurationMs = source.SlideTransitionDurationMs;
            // MotionBackgroundVideoPath stays as it is: the library keeps it absolute and the contract has no web editing of it yet
        }
    }
}

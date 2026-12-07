using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.PortalSync;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests;

[TestClass]
public class PortalSyncTests
{
    private string _root = null!;
    private string _songDir = null!;
    private SongLibraryIndex _songs = null!;
    private SlideThemeLibrary _themes = null!;
    private PortalSyncState _state = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "PortalSyncTests_" + Guid.NewGuid().ToString("N"));
        _songDir = Path.Combine(_root, "songs");
        Directory.CreateDirectory(_songDir);
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        _songs = new SongLibraryIndex();
        _themes = new SlideThemeLibrary(() => Path.Combine(_root, "media"), a => a());
        _themes.Initialize(Path.Combine(_root, "themes"), null);
        _state = new PortalSyncState();
    }

    [TestCleanup]
    public void Teardown()
    {
        _themes.Dispose();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { /* debounced saves */ }
    }

    private PortalSyncApplier Applier(string? songDir = "default") =>
        new(_songs, _themes, () => songDir == "default" ? _songDir : songDir, _state);

    private static RecordEnvelope Envelope(string collection, RecordMeta meta, object record)
    {
        var json = record switch
        {
            SongRecord s => PortalJson.Serialize(s),
            ThemeRecord t => PortalJson.Serialize(t),
            PlanRecord p => PortalJson.Serialize(p),
            _ => throw new ArgumentException("unsupported"),
        };
        return new RecordEnvelope(collection, meta, JsonDocument.Parse(json).RootElement.Clone());
    }

    private static PullResponse Pull(params RecordEnvelope[] records) => new(DateTimeOffset.UtcNow, records);

    private static SongItem Song(Guid id, string title, params string[] lyrics)
    {
        var song = new SongItem { UUID = id, Title = title, Copyright = "PD" };
        foreach (var l in lyrics)
        {
            var stanza = new SongStanza(Guid.NewGuid(), "Verse", l);
            song.Stanzas.Add(stanza);
            song.Arrangement.Add(stanza.Id);
        }
        return song;
    }

    private static RecordEnvelope SongEnvelope(SongItem song, int version, bool deleted = false)
    {
        var meta = new RecordMeta(song.UUID, version, DateTimeOffset.UtcNow, deleted);
        return Envelope("songs", meta, SongMapper.ToRecord(song, version, meta.UpdatedAt, deleted));
    }

    private static RecordEnvelope ThemeEnvelope(BaseSlideTheme theme, int version)
    {
        var meta = new RecordMeta(theme.Id, version, DateTimeOffset.UtcNow);
        return Envelope("themes", meta, ThemeMapper.ToRecord(theme, version, meta.UpdatedAt));
    }

    [TestMethod]
    public void A_pull_adds_new_songs_and_themes_here()
    {
        var theme = new BaseSlideTheme { Name = "Sunday blue", FontSize = 66 };
        var song = Song(Guid.NewGuid(), "Amazing Grace", "Amazing grace", "How sweet");

        var report = Applier().Apply(Pull(ThemeEnvelope(theme, 1), SongEnvelope(song, 1)));

        Assert.AreEqual(1, report.ThemesAdded);
        Assert.AreEqual(1, report.SongsAdded);
        Assert.AreEqual(66, _themes.Themes.Single(t => t.Id == theme.Id).FontSize);
        var local = _songs.Resolve(song.UUID);
        Assert.IsNotNull(local);
        Assert.AreEqual(2, local!.Stanzas.Count);
        Assert.AreEqual(1, Directory.GetFiles(_songDir, "*.xml").Length, "the song is written to the song library folder");
        Assert.AreEqual(1, _state.Applied[song.UUID].Version);
        Assert.AreEqual(0, report.Notes.Count);
    }

    [TestMethod]
    public void Pulling_the_same_versions_again_changes_nothing()
    {
        var song = Song(Guid.NewGuid(), "Again", "one");
        var pull = Pull(SongEnvelope(song, 1));
        Applier().Apply(pull);

        var second = Applier().Apply(pull);

        Assert.AreEqual(0, second.SongsAdded + second.SongsUpdated);
        Assert.AreEqual(0, second.Notes.Count);
    }

    [TestMethod]
    public void A_newer_server_version_replaces_an_untouched_local_copy()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Old title", "one"), 1)));

        var report = Applier().Apply(Pull(SongEnvelope(Song(id, "New title", "one", "two"), 2)));

        Assert.AreEqual(1, report.SongsUpdated);
        var local = _songs.Resolve(id)!;
        Assert.AreEqual("New title", local.Title);
        Assert.AreEqual(2, local.Stanzas.Count);
        Assert.AreEqual(2, _state.Applied[id].Version);
    }

    [TestMethod]
    public void A_song_edited_here_is_never_overwritten_by_a_newer_server_version()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Edited on the desktop";

        var report = Applier().Apply(Pull(SongEnvelope(Song(id, "Edited on the web", "one"), 2)));

        Assert.AreEqual(0, report.SongsUpdated);
        Assert.AreEqual("Edited on the desktop", _songs.Resolve(id)!.Title);
        Assert.AreEqual(1, report.Notes.Count);
        StringAssert.Contains(report.Notes[0], "changed here and on the server");
        Assert.AreEqual(1, _state.Applied[id].Version, "still version 1 applied, so the conflict shows again next pull");
    }

    [TestMethod]
    public void A_local_edit_with_no_server_change_is_left_for_a_later_push()
    {
        var id = Guid.NewGuid();
        var pull = Pull(SongEnvelope(Song(id, "Original", "one"), 1));
        Applier().Apply(pull);
        _songs.Resolve(id)!.Title = "Edited on the desktop";

        var report = Applier().Apply(pull);

        Assert.AreEqual("Edited on the desktop", _songs.Resolve(id)!.Title);
        Assert.AreEqual(0, report.Notes.Count);
    }

    [TestMethod]
    public void A_server_deletion_is_reported_but_not_applied()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Doomed", "one"), 1)));

        var report = Applier().Apply(Pull(SongEnvelope(Song(id, "Doomed", "one"), 2, deleted: true)));

        Assert.IsNotNull(_songs.Resolve(id));
        StringAssert.Contains(report.Notes.Single(), "deleted on the server");
    }

    private static (List<(DateTimeOffset? Since, string Collections)> Calls, Func<DateTimeOffset?, string[], Task<PullResponse>> Fetch) RecordingFetch()
    {
        var calls = new List<(DateTimeOffset?, string)>();
        return (calls, (since, collections) =>
        {
            calls.Add((since, string.Join(",", collections)));
            return Task.FromResult(new PullResponse(DateTimeOffset.UtcNow, Array.Empty<RecordEnvelope>()));
        });
    }

    [TestMethod]
    public async Task The_first_pull_asks_for_everything()
    {
        var (calls, fetch) = RecordingFetch();

        await PortalSyncService.FetchAsync(fetch, _state, full: false);

        Assert.IsNull(calls[0].Since);
        Assert.AreEqual("songs,themes", calls[0].Collections);
    }

    [TestMethod]
    public async Task A_later_pull_asks_only_for_changes_since_the_last_one_with_some_overlap()
    {
        var last = new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
        _state.LastPull = last;
        var (calls, fetch) = RecordingFetch();

        await PortalSyncService.FetchAsync(fetch, _state, full: false);

        Assert.AreEqual(last - PortalSyncService.PullOverlap, calls[0].Since);
        Assert.IsTrue(PortalSyncService.PullOverlap > TimeSpan.Zero);
    }

    [TestMethod]
    public async Task Pull_everything_ignores_the_last_pull_and_plans_always_come_whole()
    {
        _state.LastPull = DateTimeOffset.UtcNow;
        var (calls, fetch) = RecordingFetch();

        await PortalSyncService.FetchAsync(fetch, _state, full: true);
        await PortalSyncService.FetchAsync(fetch, _state, full: false);

        Assert.IsNull(calls[0].Since);
        Assert.IsNull(calls[1].Since, "plans are fetched without a since, so the plan list is always complete");
        Assert.AreEqual("plans", calls[1].Collections);
        Assert.AreEqual("plans", calls[3].Collections);
        Assert.IsNull(calls[3].Since);
        Assert.IsNotNull(calls[2].Since);
    }

    [TestMethod]
    public void A_song_that_could_not_be_added_keeps_the_pull_time_back_so_it_comes_again()
    {
        var before = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        _state.LastPull = before;

        Applier(songDir: null).Apply(Pull(SongEnvelope(Song(Guid.NewGuid(), "Homeless", "one"), 1)));

        Assert.AreEqual(before, _state.LastPull);
    }

    [TestMethod]
    public void A_complete_pull_moves_the_pull_time_forward()
    {
        var response = Pull(SongEnvelope(Song(Guid.NewGuid(), "Home", "one"), 1));

        Applier().Apply(response);

        Assert.AreEqual(response.ServerTime, _state.LastPull);
    }

    [TestMethod]
    public void Without_a_song_library_folder_songs_are_reported_not_lost()
    {
        var song = Song(Guid.NewGuid(), "Homeless", "one");

        var report = Applier(songDir: null).Apply(Pull(SongEnvelope(song, 1)));

        Assert.AreEqual(0, report.SongsAdded);
        Assert.IsNull(_songs.Resolve(song.UUID));
        StringAssert.Contains(report.Notes.Single(), "no song library folder");
    }

    [TestMethod]
    public void Plans_are_listed_newest_first_and_skip_deleted_ones()
    {
        PlanRecord Plan(string date, string name, bool deleted = false)
        {
            var meta = new RecordMeta(Guid.NewGuid(), 1, DateTimeOffset.UtcNow, deleted);
            return new PlanRecord(meta, DateOnly.Parse(date), name, Array.Empty<SlotRecord>());
        }

        var a = Plan("2026-12-06", "Older"); var b = Plan("2026-12-13", "Newer"); var c = Plan("2026-12-20", "Gone", deleted: true);
        var report = Applier().Apply(Pull(
            Envelope("plans", a.Meta, a), Envelope("plans", b.Meta, b), Envelope("plans", c.Meta, c)));

        CollectionAssert.AreEqual(new[] { "Newer", "Older" }, report.Plans.Select(p => p.Name).ToArray());
    }

    [TestMethod]
    public void A_plan_becomes_a_playlist_file_the_desktop_can_load()
    {
        var known = Song(Guid.NewGuid(), "Known", "one");
        _songs.ImportAndCache(known, _songDir);
        var unknownId = Guid.NewGuid();
        PlanRecord plan = new(new RecordMeta(Guid.NewGuid(), 1, DateTimeOffset.UtcNow), new DateOnly(2026, 12, 13), "Advent 3", new[]
        {
            new SlotRecord(Guid.NewGuid(), SlotType.Heading, 0, "Welcome"),
            new SlotRecord(Guid.NewGuid(), SlotType.Song, 1, "Known", SongId: known.UUID),
            new SlotRecord(Guid.NewGuid(), SlotType.Song, 2, "Missing", SongId: unknownId),
            new SlotRecord(Guid.NewGuid(), SlotType.Scripture, 3, "Reading", Content: "John 3:16-21"),
            new SlotRecord(Guid.NewGuid(), SlotType.Talk, 4, "Sermon"),
        });
        var folder = Path.Combine(_root, "plans");

        var result = PlanPlaylistWriter.Write(plan, folder, "NIV", id => _songs.Resolve(id) != null);

        Assert.AreEqual(3, result.ItemCount);
        Assert.AreEqual(2, result.Issues.Count, string.Join("; ", result.Issues.Select(i => i.Reason)));
        var loaded = HandsLiftedDocXmlSerializer.DeserializePlaylist(result.FilePath);
        Assert.AreEqual("2026-12-13 Advent 3", loaded.Title);
        CollectionAssert.AreEqual(
            new[] { typeof(SectionHeadingItem), typeof(SongItemReference), typeof(ScriptureItem) },
            loaded.Items.Select(i => i.GetType()).ToArray());
        Assert.AreEqual(known.UUID, ((SongItemReference)loaded.Items[1]).SongId);

        var second = PlanPlaylistWriter.Write(plan, folder, "NIV", id => _songs.Resolve(id) != null);
        Assert.AreNotEqual(result.FilePath, second.FilePath, "an earlier, possibly edited playlist is never overwritten");
        Assert.IsTrue(File.Exists(result.FilePath));
    }

    // --- merging: both sides changed the same record, in different places or the same ones ---

    private static RecordEnvelope Edited(RecordEnvelope from, int version, Func<SongRecord, SongRecord> edit)
    {
        var record = edit(PortalJson.Deserialize<SongRecord>(from.Data.GetRawText())!);
        var meta = new RecordMeta(from.Meta.Id, version, DateTimeOffset.UtcNow);
        return Envelope("songs", meta, record with { Meta = meta });
    }

    private static SongRecord WithLyrics(SongRecord s, int stanza, string lyrics) =>
        s with { Stanzas = s.Stanzas.Select((x, i) => i == stanza ? x with { Lyrics = lyrics } : x).ToList() };

    private (Guid Id, RecordEnvelope First) PulledSong()
    {
        var id = Guid.NewGuid();
        var first = SongEnvelope(Song(id, "Original", "one", "two"), 1);
        Applier().Apply(Pull(first));
        return (id, first);
    }

    [TestMethod]
    public void A_pull_merges_changes_made_in_different_parts_here_and_on_the_portal()
    {
        var (id, first) = PulledSong();
        _songs.Resolve(id)!.Stanzas[0].Lyrics = "one (edited here)";
        var theirs = Edited(first, 2, s => WithLyrics(s, 1, "two (edited on the portal)"));

        var report = Applier().Apply(Pull(theirs));

        Assert.AreEqual(0, report.Conflicts.Count);
        Assert.AreEqual(1, report.Merged);
        var local = _songs.Resolve(id)!;
        Assert.AreEqual("one (edited here)", local.Stanzas[0].Lyrics);
        Assert.AreEqual("two (edited on the portal)", local.Stanzas[1].Lyrics);
        Assert.AreEqual(2, _state.Applied[id].Version, "agreed with the portal's version, so the next push carries it");
        Assert.IsTrue(Pusher().FindCandidates().Any(c => c.Id == id), "the merge differs from the portal until it is sent");
    }

    [TestMethod]
    public void A_pull_where_both_sides_changed_the_same_part_keeps_mine_and_lists_just_that_part()
    {
        var (id, first) = PulledSong();
        _songs.Resolve(id)!.Title = "Mine";
        _songs.Resolve(id)!.Stanzas[0].Lyrics = "one (mine)";
        var theirs = Edited(first, 2, s => WithLyrics(s, 1, "two (theirs)") with { Title = "Theirs" });

        var report = Applier().Apply(Pull(theirs));

        var conflict = report.Conflicts.Single();
        Assert.AreEqual("title", conflict.Parts.Single().Key);
        Assert.AreEqual("Mine", _songs.Resolve(id)!.Title, "nothing is changed until the person decides");
        Assert.AreEqual("two", _songs.Resolve(id)!.Stanzas[1].Lyrics);
    }

    [TestMethod]
    public void Settling_parts_merges_the_choice_after_a_backup_and_marks_it_applied()
    {
        var (id, first) = PulledSong();
        _songs.Resolve(id)!.Title = "Mine";
        _songs.Resolve(id)!.Stanzas[0].Lyrics = "one (mine)";
        var theirs = Edited(first, 2, s => WithLyrics(s, 1, "two (theirs)") with { Title = "Theirs" });
        var conflict = Applier().Apply(Pull(theirs)).Conflicts.Single();
        string? backup = null;

        var ok = Applier().ApplyMerge(PushKind.Song, id, conflict.Server,
            new Dictionary<string, MergeSide> { ["title"] = MergeSide.Theirs }, json => backup = json);

        Assert.IsTrue(ok);
        var local = _songs.Resolve(id)!;
        Assert.AreEqual("Theirs", local.Title);
        Assert.AreEqual("one (mine)", local.Stanzas[0].Lyrics);
        Assert.AreEqual("two (theirs)", local.Stanzas[1].Lyrics);
        Assert.AreEqual("Mine", PortalJson.Deserialize<SongRecord>(backup!)!.Title, "my copy was saved before the choice discarded my title");
        Assert.AreEqual(2, _state.Applied[id].Version);
    }

    [TestMethod]
    public void A_record_synced_before_merging_existed_can_only_conflict_as_a_whole()
    {
        var (id, first) = PulledSong();
        _state.Applied[id].Base = null;
        _songs.Resolve(id)!.Stanzas[0].Lyrics = "one (mine)";
        var theirs = Edited(first, 2, s => WithLyrics(s, 1, "two (theirs)"));

        var conflict = Applier().Apply(Pull(theirs)).Conflicts.Single();

        Assert.AreEqual(0, conflict.Parts.Count);
        Assert.IsNull(Applier().PreviewMerge(PushKind.Song, id, theirs));
    }

    [TestMethod]
    public void A_refused_push_that_merges_cleanly_is_merged_and_offered_again_with_the_portals_version()
    {
        var (id, first) = PulledSong();
        _songs.Resolve(id)!.Stanzas[0].Lyrics = "one (mine)";
        var candidates = Pusher().FindCandidates();
        var serverCopy = Edited(first, 2, s => WithLyrics(s, 1, "two (theirs)"));

        var report = Pusher().Record(candidates, new PushResult(new[] { new PushItemResult(id, PushOutcome.Rejected, null, serverCopy) }), Applier());

        Assert.AreEqual(0, report.Conflicts.Count);
        Assert.AreEqual(0, report.Notes.Count);
        Assert.AreEqual(id, report.Retry.Single().Id);
        StringAssert.Contains(report.Merges.Single(), "merged");
        Assert.AreEqual("two (theirs)", _songs.Resolve(id)!.Stanzas[1].Lyrics);
        var again = Pusher().Build(report.Retry).Single();
        Assert.AreEqual(2, again.Meta.Version, "sent again carrying the portal's version");
        var sent = PortalJson.Deserialize<SongRecord>(again.Data.GetRawText())!;
        Assert.AreEqual("one (mine)", sent.Stanzas[0].Lyrics);
        Assert.AreEqual("two (theirs)", sent.Stanzas[1].Lyrics);
    }

    [TestMethod]
    public void A_refused_push_that_clashes_comes_back_as_a_conflict_with_its_parts_and_changes_nothing()
    {
        var (id, first) = PulledSong();
        _songs.Resolve(id)!.Title = "Mine";
        var candidates = Pusher().FindCandidates();
        var serverCopy = Edited(first, 2, s => s with { Title = "Theirs" });

        var report = Pusher().Record(candidates, new PushResult(new[] { new PushItemResult(id, PushOutcome.Rejected, null, serverCopy) }), Applier());

        Assert.AreEqual(0, report.Retry.Count);
        Assert.AreEqual("title", report.Conflicts.Single().Parts.Single().Key);
        Assert.AreEqual("Mine", _songs.Resolve(id)!.Title);
        Assert.AreEqual(1, _state.Applied[id].Version);
    }

    [TestMethod]
    public void An_accepted_push_stores_what_was_sent_as_the_new_common_starting_point()
    {
        var (id, _) = PulledSong();
        _songs.Resolve(id)!.Title = "Edited";
        var candidates = Pusher().FindCandidates();

        Pusher().Record(candidates, Accepted(id, 2));

        Assert.AreEqual("Edited", PortalJson.Deserialize<SongRecord>(_state.Applied[id].Base!)!.Title);
    }

    private PortalSyncPusher Pusher() => new(_songs, _themes, _state);

    private static PushResult Accepted(Guid id, int version) =>
        new(new[] { new PushItemResult(id, PushOutcome.Accepted, version) });

    [TestMethod]
    public void A_song_pulled_and_untouched_is_not_offered_for_push()
    {
        Applier().Apply(Pull(SongEnvelope(Song(Guid.NewGuid(), "Same", "one"), 1)));

        Assert.AreEqual(0, Pusher().FindCandidates().Count);
    }

    [TestMethod]
    public void A_song_edited_here_is_offered_as_edited_and_pushed_with_the_version_last_seen()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 3)));
        _songs.Resolve(id)!.Title = "Edited on the desktop";

        var candidate = Pusher().FindCandidates().Single();
        var envelope = Pusher().Build(new[] { candidate }).Single();

        Assert.IsFalse(candidate.IsNew);
        Assert.AreEqual("songs", envelope.Collection);
        Assert.AreEqual(3, envelope.Meta.Version, "carries the version last seen so the server can refuse a stale push");
        Assert.AreEqual("Edited on the desktop", PortalJson.Deserialize<SongRecord>(envelope.Data.GetRawText())!.Title);
    }

    [TestMethod]
    public void A_song_never_synced_is_offered_as_new_with_version_zero()
    {
        var song = Song(Guid.NewGuid(), "Written here", "one");
        _songs.ImportAndCache(song, _songDir);

        var candidate = Pusher().FindCandidates().Single(c => c.Kind == PushKind.Song);
        var envelope = Pusher().Build(new[] { candidate }).Single();

        Assert.IsTrue(candidate.IsNew);
        Assert.AreEqual(0, envelope.Meta.Version);
    }

    [TestMethod]
    public void An_accepted_push_stops_the_record_showing_as_edited()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Edited";
        var candidates = Pusher().FindCandidates();

        var report = Pusher().Record(candidates, Accepted(id, 2));

        Assert.AreEqual(1, report.Accepted);
        Assert.AreEqual(2, _state.Applied[id].Version);
        Assert.AreEqual(0, Pusher().FindCandidates().Count);
    }

    [TestMethod]
    public void A_rejected_push_keeps_the_record_offered_and_explains_why()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Edited";
        var candidates = Pusher().FindCandidates();
        var serverCopy = SongEnvelope(Song(id, "Changed by someone else", "one"), 2);

        var report = Pusher().Record(candidates, new PushResult(new[] { new PushItemResult(id, PushOutcome.Rejected, null, serverCopy) }));

        Assert.AreEqual(0, report.Accepted);
        Assert.AreEqual(1, report.Notes.Count);
        StringAssert.Contains(report.Notes[0], "changed on the server");
        Assert.AreEqual(1, _state.Applied[id].Version);
        Assert.AreEqual(1, Pusher().FindCandidates().Count);
    }

    [TestMethod]
    public void A_theme_edited_here_is_pushed_before_songs()
    {
        var theme = new BaseSlideTheme { Name = "Blue", FontSize = 60 };
        Applier().Apply(Pull(ThemeEnvelope(theme, 1)));
        var local = _themes.Themes.Single(t => t.Id == theme.Id);
        local.FontSize = 72;
        var songId = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(songId, "S", "one"), 1)));
        _songs.Resolve(songId)!.Title = "S edited";

        var envelopes = Pusher().Build(Pusher().FindCandidates());

        CollectionAssert.AreEqual(new[] { "themes", "songs" }, envelopes.Select(e => e.Collection).ToArray());
        Assert.AreEqual(72, PortalJson.Deserialize<ThemeRecord>(envelopes[0].Data.GetRawText())!.FontSize);
    }

    [TestMethod]
    public void A_pull_conflict_is_reported_with_the_portals_copy()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Mine";

        var report = Applier().Apply(Pull(SongEnvelope(Song(id, "Theirs", "one"), 2)));

        var conflict = report.Conflicts.Single();
        Assert.AreEqual("Mine", conflict.LocalName);
        Assert.AreEqual("Theirs", conflict.ServerName);
        Assert.AreEqual(2, conflict.Server.Meta.Version);
    }

    [TestMethod]
    public void Keeping_the_portals_copy_replaces_mine_after_writing_a_backup_and_ends_the_conflict()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Mine";
        var conflict = Applier().Apply(Pull(SongEnvelope(Song(id, "Theirs", "one"), 2))).Conflicts.Single();
        string? backup = null;

        Assert.IsTrue(Applier().Overwrite(conflict, json => backup = json));

        Assert.AreEqual("Theirs", _songs.Resolve(id)!.Title);
        Assert.AreEqual("Mine", PortalJson.Deserialize<SongRecord>(backup!)!.Title, "the replaced copy was handed over first");
        Assert.AreEqual(2, _state.Applied[id].Version);
        Assert.AreEqual(0, Pusher().FindCandidates().Count, "no longer edited here");
        Assert.AreEqual(0, Applier().Apply(Pull(SongEnvelope(Song(id, "Theirs", "one"), 2))).Conflicts.Count);
    }

    [TestMethod]
    public void Keeping_mine_pushes_my_copy_with_the_portals_current_version()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Mine";
        var conflict = Applier().Apply(Pull(SongEnvelope(Song(id, "Theirs", "one"), 5))).Conflicts.Single();

        var envelope = Pusher().BuildOverwrite(conflict)!;
        var report = Pusher().Record(
            new[] { new PushCandidate(PushKind.Song, id, "Mine", false) }, Accepted(id, 6));

        Assert.AreEqual(5, envelope.Meta.Version, "the portal accepts a push that carries its current version");
        Assert.AreEqual("Mine", PortalJson.Deserialize<SongRecord>(envelope.Data.GetRawText())!.Title);
        Assert.AreEqual(1, report.Accepted);
        Assert.AreEqual(6, _state.Applied[id].Version);
        Assert.AreEqual(0, Pusher().FindCandidates().Count);
    }

    [TestMethod]
    public void A_rejected_push_becomes_a_conflict_to_resolve()
    {
        var id = Guid.NewGuid();
        Applier().Apply(Pull(SongEnvelope(Song(id, "Original", "one"), 1)));
        _songs.Resolve(id)!.Title = "Mine";
        var candidates = Pusher().FindCandidates();

        var report = Pusher().Record(candidates, new PushResult(new[]
            { new PushItemResult(id, PushOutcome.Rejected, null, SongEnvelope(Song(id, "Theirs", "one"), 2)) }));

        var conflict = report.Conflicts.Single();
        Assert.AreEqual("Theirs", conflict.ServerName);
        Assert.AreEqual(2, conflict.Server.Meta.Version);
    }

    [TestMethod]
    public void A_theme_conflict_can_be_resolved_either_way()
    {
        var theme = new BaseSlideTheme { Name = "Blue", FontSize = 60 };
        Applier().Apply(Pull(ThemeEnvelope(theme, 1)));
        _themes.Themes.Single(t => t.Id == theme.Id).FontSize = 80;
        var theirs = new BaseSlideTheme { Id = theme.Id, Name = "Blue", FontSize = 90 };
        var conflict = Applier().Apply(Pull(ThemeEnvelope(theirs, 2))).Conflicts.Single();

        var mine = Pusher().BuildOverwrite(conflict)!;
        Assert.AreEqual(80, PortalJson.Deserialize<ThemeRecord>(mine.Data.GetRawText())!.FontSize);
        Assert.AreEqual(2, mine.Meta.Version);

        Assert.IsTrue(Applier().Overwrite(conflict, _ => { }));
        Assert.AreEqual(90, _themes.Themes.Single(t => t.Id == theme.Id).FontSize);
    }

    [TestMethod]
    public void Sync_state_survives_a_restart()
    {
        var id = Guid.NewGuid();
        var state = new PortalSyncState { ServerUrl = "http://x/", Email = "a@b.test", Token = "t", LastPull = DateTimeOffset.UnixEpoch };
        state.Applied[id] = new AppliedRecord { Version = 3, Hash = "H" };
        var path = Path.Combine(_root, "state", "portal.json");

        state.Save(path);
        var loaded = PortalSyncState.Load(path);

        Assert.AreEqual("a@b.test", loaded.Email);
        Assert.AreEqual(3, loaded.Applied[id].Version);
        Assert.AreEqual("H", loaded.Applied[id].Hash);
        Assert.AreEqual(0, PortalSyncState.Load(Path.Combine(_root, "missing.json")).Applied.Count);
    }
}

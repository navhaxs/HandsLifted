using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class PlanBuilderTests
{
    private static PlanRecord Plan(params SlotRecord[] slots) =>
        new(new RecordMeta(Guid.NewGuid(), 1, DateTimeOffset.UtcNow), new DateOnly(2026, 12, 6), "Sunday", slots);

    private static readonly Guid SongA = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [TestMethod]
    public void Builds_items_in_slot_order_with_the_slot_id_as_item_uuid()
    {
        var s1 = new SlotRecord(Guid.NewGuid(), SlotType.Heading, 3, "Worship");
        var s2 = new SlotRecord(Guid.NewGuid(), SlotType.Song, 1, "Opening", SongId: SongA);
        var s3 = new SlotRecord(Guid.NewGuid(), SlotType.Scripture, 2, "Reading", Content: "John 3:16-18", ThemeId: Guid.Parse("22222222-2222-2222-2222-222222222222"));

        var result = PlanBuilder.Build(Plan(s1, s2, s3), "NIV");

        Assert.AreEqual(0, result.Issues.Count);
        CollectionAssert.AreEqual(new[] { s2.Id, s3.Id, s1.Id }, result.Items.Select(i => i.UUID).ToArray());
        var song = (SongItemReference)result.Items[0];
        Assert.AreEqual(SongA, song.SongId);
        Assert.AreEqual("Opening", song.Title);
        var scripture = (ScriptureItem)result.Items[1];
        Assert.AreEqual(("NIV", "John", 3, 16, 3, 18), (scripture.Translation, scripture.Book, scripture.StartChapter, scripture.StartVerse, scripture.EndChapter, scripture.EndVerse));
        Assert.AreEqual(s3.ThemeId, scripture.Design);
        Assert.IsInstanceOfType<SectionHeadingItem>(result.Items[2]);
    }

    [TestMethod]
    public void Rebuilding_a_changed_plan_keeps_item_identity()
    {
        var slot = new SlotRecord(Guid.NewGuid(), SlotType.Song, 1, "Opening", SongId: SongA);
        var first = PlanBuilder.Build(Plan(slot)).Items[0].UUID;
        var second = PlanBuilder.Build(Plan(slot with { SongId = Guid.NewGuid(), Title = "Renamed" })).Items[0].UUID;
        Assert.AreEqual(first, second);
    }

    [TestMethod]
    public void Slots_that_cannot_be_built_are_reported_not_dropped_silently()
    {
        var noSong = new SlotRecord(Guid.NewGuid(), SlotType.Song, 1, "Opening");
        var badRef = new SlotRecord(Guid.NewGuid(), SlotType.Scripture, 2, "Reading", Content: "the one about the sower");
        var noRef = new SlotRecord(Guid.NewGuid(), SlotType.Scripture, 3, "Reading 2");
        var talk = new SlotRecord(Guid.NewGuid(), SlotType.Talk, 4, "Sermon");
        var emptyGroup = new SlotRecord(Guid.NewGuid(), SlotType.Announcement, 5, "Announcements");

        var result = PlanBuilder.Build(Plan(noSong, badRef, noRef, talk, emptyGroup));

        Assert.AreEqual(0, result.Items.Count);
        CollectionAssert.AreEqual(new[] { noSong.Id, badRef.Id, noRef.Id, talk.Id, emptyGroup.Id }, result.Issues.Select(i => i.SlotId).ToArray());
        StringAssert.Contains(result.Issues[4].Reason, "No pictures or videos");
        StringAssert.Contains(result.Issues[1].Reason, "the one about the sower");
    }

    [DataTestMethod]
    [DataRow("John 3:16", "John", 3, 16, 3, 16)]
    [DataRow("John 3:16-18", "John", 3, 16, 3, 18)]
    [DataRow("1 John 3:16-18", "1 John", 3, 16, 3, 18)]
    [DataRow("1John 3:16", "1John", 3, 16, 3, 16)]
    [DataRow("Song of Songs 2:4", "Song of Songs", 2, 4, 2, 4)]
    [DataRow("Psalm 23", "Psalm", 23, 1, 23, 999)]
    [DataRow("Psalm 23-24", "Psalm", 23, 1, 24, 999)]
    [DataRow("Romans 8:1-9:2", "Romans", 8, 1, 9, 2)]
    [DataRow("  John   1:1 – 14 ", "John", 1, 1, 1, 14)]
    public void Parses_scripture_references(string text, string book, int c1, int v1, int c2, int v2)
    {
        Assert.IsTrue(ScriptureReference.TryParse(text, out var r), text);
        Assert.AreEqual(new ScriptureReference(book, c1, v1, c2, v2), r);
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("John")]
    [DataRow("3:16")]
    [DataRow("John 0:1")]
    [DataRow("John 3:18-16")]
    [DataRow("Psalm 24-23")]
    [DataRow("John 3:16 and more")]
    public void Rejects_unreadable_scripture_references(string text) =>
        Assert.IsFalse(ScriptureReference.TryParse(text, out _), text);

    [TestMethod]
    public void Builds_the_sample_plan()
    {
        var plan = PortalJson.Deserialize<PlanRecord>(File.ReadAllText(Path.Combine("Samples", "plan.json")))!;
        var result = PlanBuilder.Build(plan);
        Assert.AreEqual(3, result.Items.Count);
        Assert.AreEqual(0, result.Issues.Count);
        var group = (MediaGroupItem)result.Items[2]; // the older single-file "media" form is a one-entry group
        Assert.AreEqual("Announcements video", group.Title);
        Assert.AreEqual(1, group.Items.Count);
    }

    // ---- announcement / media slots become one MediaGroupItem with an item per picture or video

    private static SlotMediaItem Entry(string name, string? caption = null, string? serverId = null) =>
        new(Guid.NewGuid(), serverId == null ? new MediaRef(MediaKind.Drive, name, DriveRelativePath: "Media/" + name) : new MediaRef(MediaKind.Server, name, ServerFileId: serverId), caption);

    [DataTestMethod]
    [DataRow(SlotType.Announcement)]
    [DataRow(SlotType.Media)]
    public void An_announcement_or_media_slot_becomes_a_media_group_with_an_item_per_entry_in_order(SlotType type)
    {
        var slot = new SlotRecord(Guid.NewGuid(), type, 1, "Church announcements",
            MediaItems: [Entry("camp.png", "Church camp"), Entry("christmas.mp4"), Entry("mission.png", "  ")], Loop: true, AutoAdvanceSeconds: 7.5);

        var result = PlanBuilder.Build(Plan(slot));

        Assert.AreEqual(0, result.Issues.Count);
        var group = (MediaGroupItem)result.Items.Single();
        Assert.AreEqual(slot.Id, group.UUID);
        Assert.AreEqual("Church announcements", group.Title);
        Assert.IsTrue(group.IsLooping);
        Assert.IsTrue(group.AutoAdvanceTimer.IsEnabled);
        Assert.AreEqual(7500, group.AutoAdvanceTimer.IntervalMs);
        var items = group.Items.Cast<MediaGroupItem.MediaItem>().ToList();
        CollectionAssert.AreEqual(new[] { "camp.png", "christmas.mp4", "mission.png" }, items.Select(i => i.SourceMediaFilePath).ToArray());
        CollectionAssert.AreEqual(new string?[] { "Church camp", null, null }, items.Select(i => i.Meta?.Text).ToArray());
    }

    [TestMethod]
    public void A_group_without_loop_or_interval_keeps_the_desktop_defaults_and_a_blank_title_is_named_by_type()
    {
        var slot = new SlotRecord(Guid.NewGuid(), SlotType.Announcement, 1, "", MediaItems: [Entry("a.png")]);

        var group = (MediaGroupItem)PlanBuilder.Build(Plan(slot)).Items.Single();

        Assert.IsFalse(group.IsLooping);
        Assert.IsFalse(group.AutoAdvanceTimer.IsEnabled);
        Assert.AreEqual("Announcement", group.Title);
    }

    [TestMethod]
    public void Entry_files_are_found_through_the_media_path_map()
    {
        var map = new MediaPathMap
        {
            ToRef = p => new MediaRef(MediaKind.Local, p),
            ToPath = m => m.Kind == MediaKind.Server ? $@"C:\cache\{m.ServerFileId}.png" : null, // a Drive entry has no file here
        };
        var slot = new SlotRecord(Guid.NewGuid(), SlotType.Announcement, 1, "Notices",
            MediaItems: [Entry("one.png", serverId: "abc"), Entry("two.png")]);

        var result = PlanBuilder.Build(Plan(slot), media: map);

        var group = (MediaGroupItem)result.Items.Single();
        Assert.AreEqual(@"C:\cache\abc.png", ((MediaGroupItem.MediaItem)group.Items.Single()).SourceMediaFilePath);
        Assert.AreEqual(1, result.Issues.Count);
        StringAssert.Contains(result.Issues[0].Reason, "two.png");
    }

    [TestMethod]
    public void The_web_pages_media_items_json_round_trips_and_builds()
    {
        const string json = """
            { "meta": { "id": "7d1e9c34-0b7f-4c1a-8f52-3a4b5c6d7e20", "version": 2, "updatedAt": "2026-12-08T01:00:00+00:00" },
              "date": "2026-12-13", "name": "Sunday",
              "slots": [ { "id": "00000000-0000-0000-0000-0000000000a1", "type": "Announcement", "order": 0, "title": "Church announcements", "status": "Ready",
                           "mediaItems": [ { "id": "00000000-0000-0000-0000-0000000000b1", "caption": "Church camp",
                                             "media": { "kind": "Server", "name": "camp.png", "md5": "abc", "serverFileId": "11111111-1111-1111-1111-111111111111" } } ],
                           "loop": true, "autoAdvanceSeconds": 5 } ],
              "schemaVersion": 1 }
            """;

        var plan = PortalJson.Deserialize<PlanRecord>(json)!;

        var slot = plan.Slots.Single();
        Assert.AreEqual("Church camp", slot.MediaItems!.Single().Caption);
        Assert.IsTrue(slot.Loop);
        Assert.AreEqual(5.0, slot.AutoAdvanceSeconds);
        StringAssert.DoesNotMatch(PortalJson.Serialize(plan), new System.Text.RegularExpressions.Regex("entries", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        Assert.AreEqual(1, PlanBuilder.Build(plan).Items.Count);
    }

    // web-plan.json was written by the web page's plan editor (plans.js) and read back from the PocketBase server.
    [TestMethod]
    public void A_plan_written_by_the_web_page_builds_into_items()
    {
        var plan = PortalJson.Deserialize<PlanRecord>(File.ReadAllText(Path.Combine("Samples", "web-plan.json")))!;
        Assert.AreEqual(3, plan.Slots.Count);
        Assert.AreEqual(SlotStatus.Ready, plan.Slots[1].Status);
        var result = PlanBuilder.Build(plan);
        Assert.AreEqual(0, result.Issues.Count, string.Join("; ", result.Issues.Select(i => i.Reason)));
        Assert.AreEqual(3, result.Items.Count);
        CollectionAssert.AreEqual(plan.Slots.Select(s => s.Id).ToArray(), result.Items.Select(i => i.UUID).ToArray());
    }
}

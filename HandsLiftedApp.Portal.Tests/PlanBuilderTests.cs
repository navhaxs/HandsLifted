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
        var media = new SlotRecord(Guid.NewGuid(), SlotType.Media, 5, "Video", Media: new MediaRef(MediaKind.Drive, "a.mp4"));

        var result = PlanBuilder.Build(Plan(noSong, badRef, noRef, talk, media));

        Assert.AreEqual(0, result.Items.Count);
        CollectionAssert.AreEqual(new[] { noSong.Id, badRef.Id, noRef.Id, talk.Id, media.Id }, result.Issues.Select(i => i.SlotId).ToArray());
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
        Assert.AreEqual(2, result.Items.Count);
        Assert.AreEqual(1, result.Issues.Count);
        Assert.AreEqual(SlotType.Media.ToString(), result.Issues[0].Reason.Split(' ')[0]);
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

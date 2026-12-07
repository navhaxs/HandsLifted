using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class RecordMergeTests
{
    private static readonly Guid SongId = Guid.NewGuid();
    private static readonly Guid V1 = Guid.NewGuid(), V2 = Guid.NewGuid(), Chorus = Guid.NewGuid();

    private static RecordMeta Meta(int version) => new(SongId, version, DateTimeOffset.UnixEpoch);

    private static SongRecord Song(int version = 1, string title = "Amazing Grace", params StanzaRecord[] stanzas)
    {
        if (stanzas.Length == 0)
            stanzas = new[]
            {
                new StanzaRecord(V1, "Verse 1", "Amazing grace", Guid.Empty, "#ff000000"),
                new StanzaRecord(V2, "Verse 2", "Twas grace", Guid.Empty, "#ff000000"),
            };
        var arrangement = stanzas.Select(s => s.Id).ToList();
        return new SongRecord(Meta(version), title, "PD", Guid.Empty, stanzas,
            new Dictionary<string, IReadOnlyList<Guid>>(), null, arrangement, true, false, null, null);
    }

    private static StanzaRecord Stanza(Guid id, string lyrics, string colour = "#ff000000", string name = "Verse") =>
        new(id, name, lyrics, Guid.Empty, colour);

    [TestMethod]
    public void Different_stanzas_edited_on_each_side_merge_without_a_conflict()
    {
        var b = Song();
        var mine = Song(1, "Amazing Grace", Stanza(V1, "Amazing grace (mine)"), b.Stanzas[1]);
        var theirs = Song(2, "Amazing Grace", b.Stanzas[0], Stanza(V2, "Twas grace (theirs)"));

        var r = RecordMerge.Song(b, mine, theirs);

        Assert.AreEqual(0, r.Conflicts.Count);
        Assert.AreEqual("Amazing grace (mine)", r.Merged.Stanzas[0].Lyrics);
        Assert.AreEqual("Twas grace (theirs)", r.Merged.Stanzas[1].Lyrics);
        Assert.AreEqual(2, r.Merged.Meta.Version, "carries the portal's meta");
    }

    [TestMethod]
    public void The_same_stanza_edited_differently_is_a_conflict_on_that_part_only()
    {
        var b = Song();
        var mine = Song(1, "Mine title", Stanza(V1, "mine lyrics"), b.Stanzas[1]);
        var theirs = Song(2, "Amazing Grace", Stanza(V1, "their lyrics"), b.Stanzas[1]);

        var r = RecordMerge.Song(b, mine, theirs);

        var conflict = r.Conflicts.Single();
        Assert.AreEqual("stanza:" + V1 + ":lyrics", conflict.Key);
        Assert.AreEqual("mine lyrics", conflict.Mine);
        Assert.AreEqual("their lyrics", conflict.Theirs);
        Assert.AreEqual("mine lyrics", r.Merged.Stanzas[0].Lyrics, "mine unless told otherwise");
        Assert.AreEqual("Mine title", r.Merged.Title, "the title changed on one side only, so it merged");
    }

    [TestMethod]
    public void A_choice_for_a_part_takes_the_portals_side_for_that_part()
    {
        var b = Song();
        var mine = Song(1, "Amazing Grace", Stanza(V1, "mine lyrics"), b.Stanzas[1]);
        var theirs = Song(2, "Amazing Grace", Stanza(V1, "their lyrics"), b.Stanzas[1]);
        var key = RecordMerge.Song(b, mine, theirs).Conflicts.Single().Key;

        var r = RecordMerge.Song(b, mine, theirs, new Dictionary<string, MergeSide> { [key] = MergeSide.Theirs });

        Assert.AreEqual("their lyrics", r.Merged.Stanzas[0].Lyrics);
    }

    [TestMethod]
    public void Lyrics_edited_here_and_colour_changed_there_on_one_stanza_both_survive()
    {
        var b = Song();
        var mine = Song(1, "Amazing Grace", Stanza(V1, "new lyrics"), b.Stanzas[1]);
        var theirs = Song(2, "Amazing Grace", Stanza(V1, "Amazing grace", "#ffff0000"), b.Stanzas[1]);

        var r = RecordMerge.Song(b, mine, theirs);

        Assert.AreEqual(0, r.Conflicts.Count);
        Assert.AreEqual("new lyrics", r.Merged.Stanzas[0].Lyrics);
        Assert.AreEqual("#ffff0000", r.Merged.Stanzas[0].Colour);
    }

    [TestMethod]
    public void The_same_change_on_both_sides_is_not_a_conflict()
    {
        var b = Song();
        var both = Song(1, "Same new title");

        var r = RecordMerge.Song(b, both, Song(2, "Same new title"));

        Assert.AreEqual(0, r.Conflicts.Count);
        Assert.AreEqual("Same new title", r.Merged.Title);
    }

    [TestMethod]
    public void A_stanza_deleted_on_the_portal_and_untouched_here_is_deleted_and_leaves_the_arrangement()
    {
        var b = Song();
        var theirs = Song(2, "Amazing Grace", b.Stanzas[0]);

        var r = RecordMerge.Song(b, b, theirs);

        Assert.AreEqual(0, r.Conflicts.Count);
        Assert.AreEqual(1, r.Merged.Stanzas.Count);
        CollectionAssert.AreEqual(new[] { V1 }, r.Merged.Arrangement.ToArray(), "no arrangement entry points at a deleted stanza");
    }

    [TestMethod]
    public void A_stanza_deleted_on_the_portal_but_edited_here_is_a_conflict()
    {
        var b = Song();
        var mine = Song(1, "Amazing Grace", b.Stanzas[0], Stanza(V2, "edited here"));
        var theirs = Song(2, "Amazing Grace", b.Stanzas[0]);

        var r = RecordMerge.Song(b, mine, theirs);

        var conflict = r.Conflicts.Single();
        Assert.AreEqual("stanza:" + V2, conflict.Key);
        Assert.AreEqual("(deleted)", conflict.Theirs);
        Assert.AreEqual(2, r.Merged.Stanzas.Count, "mine kept by default");
    }

    [TestMethod]
    public void Stanzas_added_on_both_sides_are_both_kept_in_a_sensible_place()
    {
        var b = Song();
        var mineChorus = Stanza(Chorus, "chorus from here", name: "Chorus");
        var theirV3 = Stanza(Guid.NewGuid(), "verse three from the portal");
        var mine = Song(1, "Amazing Grace", b.Stanzas[0], mineChorus, b.Stanzas[1]);
        var theirs = Song(2, "Amazing Grace", b.Stanzas[0], b.Stanzas[1], theirV3);

        var r = RecordMerge.Song(b, mine, theirs);

        // the stanza order merges; the song's own arrangement was extended differently on each side, which is a real clash
        Assert.AreEqual("arrangement", r.Conflicts.Single().Key);
        CollectionAssert.AreEqual(new[] { V1, Chorus, V2, theirV3.Id }, r.Merged.Stanzas.Select(s => s.Id).ToArray());
    }

    [TestMethod]
    public void Merging_is_symmetric_for_one_sided_changes()
    {
        var b = Song();
        var changed = Song(1, "New title", Stanza(V1, "changed"), b.Stanzas[1]);

        var takeTheirs = RecordMerge.Song(b, b, changed);
        var keepMine = RecordMerge.Song(b, changed, b);

        Assert.AreEqual("New title", takeTheirs.Merged.Title);
        Assert.AreEqual("New title", keepMine.Merged.Title);
        Assert.AreEqual("changed", takeTheirs.Merged.Stanzas[0].Lyrics);
        Assert.AreEqual("changed", keepMine.Merged.Stanzas[0].Lyrics);
    }

    private static ThemeRecord Theme(int fontSize = 60, string colour = "#ffffffff", string name = "Blue") => new(
        new RecordMeta(Guid.NewGuid(), 1, DateTimeOffset.UnixEpoch), name, default, default, "Arial", 400, default, colour,
        default, default, default, default, "#ff000000", fontSize, 40, 20, 1.2m, true, 0.5m, 0.8m, null, 100, 1.0, null,
        false, 0, 0, 0, "#ff000000");

    [TestMethod]
    public void Different_theme_properties_changed_on_each_side_merge()
    {
        var b = Theme();

        var r = RecordMerge.Theme(b, Theme(fontSize: 72), Theme(colour: "#ffff0000"));

        Assert.AreEqual(0, r.Conflicts.Count);
        Assert.AreEqual(72, r.Merged.FontSize);
        Assert.AreEqual("#ffff0000", r.Merged.TextColour);
        CollectionAssert.AreEquivalent(new[] { "Text colour" }, r.TookTheirs.ToArray());
        CollectionAssert.AreEquivalent(new[] { "Font size" }, r.KeptMine.ToArray());
    }

    [TestMethod]
    public void The_same_theme_property_changed_differently_is_a_conflict()
    {
        var r = RecordMerge.Theme(Theme(), Theme(fontSize: 72), Theme(fontSize: 80));

        var conflict = r.Conflicts.Single();
        Assert.AreEqual("fontSize", conflict.Key);
        Assert.AreEqual("72", conflict.Mine);
        Assert.AreEqual("80", conflict.Theirs);
        var chosen = RecordMerge.Theme(Theme(), Theme(fontSize: 72), Theme(fontSize: 80),
            new Dictionary<string, MergeSide> { ["fontSize"] = MergeSide.Theirs });
        Assert.AreEqual(80, chosen.Merged.FontSize);
    }
}

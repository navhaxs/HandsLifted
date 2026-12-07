using System.Text.Json;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class RecordMergeJsonTests
{
    private static string Sample(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));

    private static string WithTitle(string title) => PortalJson.Serialize(PortalJson.Deserialize<SongRecord>(Sample("song.json"))! with { Title = title });

    private static string WithLyrics(int stanza, string lyrics)
    {
        var s = PortalJson.Deserialize<SongRecord>(Sample("song.json"))!;
        return PortalJson.Serialize(s with { Stanzas = s.Stanzas.Select((x, i) => i == stanza ? x with { Lyrics = lyrics } : x).ToList() });
    }

    [TestMethod]
    public void A_clean_song_merge_returns_the_merged_record_and_what_each_side_contributed()
    {
        var result = JsonDocument.Parse(RecordMergeJson.Song(Sample("song.json"), WithTitle("Mine"), WithLyrics(1, "their chorus"), null)).RootElement;

        Assert.AreEqual(0, result.GetProperty("conflicts").GetArrayLength());
        var merged = result.GetProperty("merged");
        Assert.AreEqual("Mine", merged.GetProperty("title").GetString());
        Assert.AreEqual("their chorus", merged.GetProperty("stanzas")[1].GetProperty("lyrics").GetString());
        Assert.AreEqual("Title", result.GetProperty("keptMine")[0].GetString());
        StringAssert.Contains(result.GetProperty("tookTheirs")[0].GetString()!, "lyrics");
    }

    [TestMethod]
    public void A_clash_lists_the_part_and_a_choice_settles_it()
    {
        var clash = JsonDocument.Parse(RecordMergeJson.Song(Sample("song.json"), WithTitle("Mine"), WithTitle("Theirs"), null)).RootElement;
        var conflict = clash.GetProperty("conflicts")[0];
        Assert.AreEqual("title", conflict.GetProperty("key").GetString());
        Assert.AreEqual("Mine", conflict.GetProperty("mine").GetString());
        Assert.AreEqual("Theirs", conflict.GetProperty("theirs").GetString());
        Assert.AreEqual("Mine", clash.GetProperty("merged").GetProperty("title").GetString());

        var settled = JsonDocument.Parse(RecordMergeJson.Song(Sample("song.json"), WithTitle("Mine"), WithTitle("Theirs"), "{\"title\":\"theirs\"}")).RootElement;

        Assert.AreEqual("Theirs", settled.GetProperty("merged").GetProperty("title").GetString());
    }

    [TestMethod]
    public void Themes_merge_the_same_way()
    {
        var b = PortalJson.Deserialize<ThemeRecord>(Sample("theme.json"))!;
        var mine = PortalJson.Serialize(b with { FontSize = b.FontSize + 10 });
        var theirs = PortalJson.Serialize(b with { Name = "Renamed" });

        var result = JsonDocument.Parse(RecordMergeJson.Theme(PortalJson.Serialize(b), mine, theirs, "")).RootElement;

        Assert.AreEqual(0, result.GetProperty("conflicts").GetArrayLength());
        Assert.AreEqual("Renamed", result.GetProperty("merged").GetProperty("name").GetString());
        Assert.AreEqual(b.FontSize + 10, result.GetProperty("merged").GetProperty("fontSize").GetInt32());
    }

    [TestMethod]
    public void Text_that_is_not_a_record_is_refused()
    {
        Assert.ThrowsException<ArgumentException>(() => RecordMergeJson.Song("null", "null", "null", null));
    }
}

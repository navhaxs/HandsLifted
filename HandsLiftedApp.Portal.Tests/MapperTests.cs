using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.Serialization;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Portal.Tests;

[TestClass]
public class MapperTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    [AssemblyInitialize]
    public static void InitReactive(TestContext _) => HeadlessReactiveUI.Init();

    private static string Sample(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));

    // ---------- builders of non-default models ----------

    private static BaseSlideTheme FullTheme() => new()
    {
        Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Name = "Sunday blue",
        Type = SlideThemeType.SongTheme,
        BackgroundMode = ThemeBackgroundMode.MotionBackground,
        FontFamilyAsText = "Playfair Display",
        FontWeight = (XmlFontWeight)SlideFontWeight.SemiBold,
        FontStyle = SlideFontStyle.Italic,
        TextArgb = ArgbColor.Parse("#ffeeddcc"),
        TextAlignment = SlideTextAlignment.Left,
        TitleTextAlignment = SlideTextAlignment.Right,
        CopyrightTextAlignment = SlideTextAlignment.Justify,
        TitleVerticalAlignment = SlideVerticalAlignment.Bottom,
        BackgroundArgb = ArgbColor.Parse("#80102030"),
        FontSize = 88,
        TitleFontSize = 111,
        CopyrightFontSize = 33,
        LineHeightEm = 1.35M,
        AutofitEnabled = false,
        AutofitMinFontSizeRatio = 0.65M,
        ScriptureMaxShrinkRatio = 0.25M,
        BackgroundGraphicFilePath = "Media/Images/bg.png",
        BackgroundOpacity = 40,
        MotionBackgroundSpeed = 0.5,
        DefaultMotionBackgroundVideoPath = "Media/Motion/loop.mp4",
        DropShadowEnabled = false,
        DropShadowOffsetX = 2.5M,
        DropShadowOffsetY = 4M,
        DropShadowBlurRadius = 7.5M,
        DropShadowArgb = ArgbColor.Parse("#40ff0000"),
    };

    private static SongItem FullSong()
    {
        var verse = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var chorus = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
        var song = new SongItem
        {
            UUID = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Title = "Amazing Grace",
            Copyright = "Public domain",
            Design = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            SelectedArrangementId = "Special",
            StartOnTitleSlide = false,
            EndOnBlankSlide = false,
            MotionBackgroundVideoPath = "Media/Motion/grace.mp4",
            SlideTransitionDurationMs = 750,
        };
        song.Stanzas.Add(new SongStanza(verse, "Verse 1", "Amazing grace\nHow sweet the sound") { Colour = "#ff112233" });
        song.Stanzas.Add(new SongStanza(chorus, "Chorus", "My chains are gone") { Design = Guid.Parse("33333333-3333-3333-3333-333333333333") });
        song.Arrangements["Standard"] = new List<Guid> { verse, chorus, verse };
        song.Arrangements["Special"] = new List<Guid> { verse, chorus };
        song.Arrangement = new ObservableCollection<Guid>(new[] { verse, chorus });
        return song;
    }

    // ---------- comparison helpers ----------

    /// <summary>Plain comparable form of a persisted theme value (the Xml* wrappers compare by reference otherwise).</summary>
    private static object? Norm(object? v) => v switch
    {
        XmlColor c => ((ArgbColor)c).ToUInt32(),
        XmlFontFamily f => (string)f,
        XmlFontWeight w => (int)(SlideFontWeight)w,
        _ => v,
    };

    private static IEnumerable<(string Name, object? Value)> PersistedThemeValues(BaseSlideTheme t)
    {
        foreach (var p in typeof(BaseSlideTheme).GetProperties().Where(p => p.GetCustomAttribute<DataMemberAttribute>() != null))
            yield return (p.Name, Norm(p.GetValue(t)));
        foreach (var f in typeof(BaseSlideTheme).GetFields().Where(f => f.GetCustomAttribute<DataMemberAttribute>() != null))
            yield return (f.Name, Norm(f.GetValue(t)));
    }

    private static IEnumerable<string> PersistedSongMembers() =>
        typeof(SongItem).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<XmlIgnoreAttribute>() == null)
            .Select(p => p.Name);

    private static T JsonRoundTrip<T>(T value) where T : notnull => PortalJson.Deserialize<T>(PortalJson.Serialize(value))!;

    // ---------- themes ----------

    [TestMethod]
    public void Theme_RoundTrips_EveryPersistedValue_ThroughJson()
    {
        var original = FullTheme();
        var record = JsonRoundTrip(ThemeMapper.ToRecord(original, 3, T));
        var back = ThemeMapper.ToTheme(record);

        var a = PersistedThemeValues(original).ToDictionary(x => x.Name, x => x.Value);
        var b = PersistedThemeValues(back).ToDictionary(x => x.Name, x => x.Value);
        CollectionAssert.AreEquivalent(a.Keys.ToList(), b.Keys.ToList());
        foreach (var name in a.Keys)
            Assert.AreEqual(a[name], b[name], $"theme member {name}");
        Assert.AreEqual(3, record.Meta.Version);
        Assert.AreEqual(original.Id, record.Meta.Id);
    }

    [TestMethod]
    public void Theme_DefaultTheme_RoundTrips()
    {
        var original = new BaseSlideTheme();
        var back = ThemeMapper.ToTheme(JsonRoundTrip(ThemeMapper.ToRecord(original, 1, T)));
        foreach (var (name, value) in PersistedThemeValues(original))
            Assert.AreEqual(value, PersistedThemeValues(back).First(x => x.Name == name).Value, name);
    }

    [TestMethod]
    public void Theme_Colours_AreAlwaysHex_NeverNames()
    {
        var t = new BaseSlideTheme { TextArgb = ArgbColor.Parse("White"), BackgroundArgb = ArgbColor.Parse("Black") };
        var r = ThemeMapper.ToRecord(t, 1, T);
        Assert.AreEqual("#ffffffff", r.TextColour);
        Assert.AreEqual("#ff000000", r.BackgroundColour);
    }

    [TestMethod]
    public void Theme_FontWeight_IsNumeric_SoSharedNamesDoNotMatter()
    {
        var t = new BaseSlideTheme { FontWeight = (XmlFontWeight)SlideFontWeight.DemiBold };
        var r = ThemeMapper.ToRecord(t, 1, T);
        Assert.AreEqual(600, r.FontWeight);
        Assert.AreEqual(600, (int)(SlideFontWeight)ThemeMapper.ToTheme(r).FontWeight);
    }

    [TestMethod]
    public void Theme_EveryPersistedMember_IsCoveredByTheMapper()
    {
        var persisted = PersistedThemeValues(new BaseSlideTheme()).Select(x => x.Name).ToHashSet();
        var missing = persisted.Except(ThemeMapper.MappedMembers).ToList();
        Assert.AreEqual(0, missing.Count,
            "BaseSlideTheme has persisted members not in the contract: " + string.Join(", ", missing) +
            ". Add them to ThemeRecord, ThemeMapper and ThemeMapper.MappedMembers.");
        var stale = ThemeMapper.MappedMembers.Except(persisted).ToList();
        Assert.AreEqual(0, stale.Count, "MappedMembers lists members the model no longer persists: " + string.Join(", ", stale));
    }

    /// <summary>One mutation per mapped member: proves the mapper actually reads that member (a member listed in
    /// MappedMembers but never mapped would leave the record unchanged).</summary>
    private static readonly Dictionary<string, Action<BaseSlideTheme>> ThemeMutations = new()
    {
        [nameof(BaseSlideTheme.Id)] = t => t.Id = Guid.NewGuid(),
        [nameof(BaseSlideTheme.Name)] = t => t.Name = "other",
        [nameof(BaseSlideTheme.Type)] = t => t.Type = SlideThemeType.ScriptureTheme,
        [nameof(BaseSlideTheme.BackgroundMode)] = t => t.BackgroundMode = ThemeBackgroundMode.MotionBackground,
        [nameof(BaseSlideTheme.FontFamily)] = t => t.FontFamilyAsText = "Garamond",
        [nameof(BaseSlideTheme.FontWeight)] = t => t.FontWeight = (XmlFontWeight)SlideFontWeight.Light,
        [nameof(BaseSlideTheme.FontStyle)] = t => t.FontStyle = SlideFontStyle.Oblique,
        [nameof(BaseSlideTheme.TextColour)] = t => t.TextArgb = ArgbColor.Parse("#ff010203"),
        [nameof(BaseSlideTheme.TextAlignment)] = t => t.TextAlignment = SlideTextAlignment.Right,
        [nameof(BaseSlideTheme.TitleTextAlignment)] = t => t.TitleTextAlignment = SlideTextAlignment.Left,
        [nameof(BaseSlideTheme.CopyrightTextAlignment)] = t => t.CopyrightTextAlignment = SlideTextAlignment.Left,
        [nameof(BaseSlideTheme.TitleVerticalAlignment)] = t => t.TitleVerticalAlignment = SlideVerticalAlignment.Top,
        [nameof(BaseSlideTheme.BackgroundColour)] = t => t.BackgroundArgb = ArgbColor.Parse("#ff0a0b0c"),
        [nameof(BaseSlideTheme.FontSize)] = t => t.FontSize = 77,
        [nameof(BaseSlideTheme.TitleFontSize)] = t => t.TitleFontSize = 77,
        [nameof(BaseSlideTheme.CopyrightFontSize)] = t => t.CopyrightFontSize = 77,
        [nameof(BaseSlideTheme.LineHeightEm)] = t => t.LineHeightEm = 1.7M,
        [nameof(BaseSlideTheme.AutofitEnabled)] = t => t.AutofitEnabled = false,
        [nameof(BaseSlideTheme.AutofitMinFontSizeRatio)] = t => t.AutofitMinFontSizeRatio = 0.3M,
        [nameof(BaseSlideTheme.ScriptureMaxShrinkRatio)] = t => t.ScriptureMaxShrinkRatio = 0.4M,
        [nameof(BaseSlideTheme.BackgroundGraphicFilePath)] = t => t.BackgroundGraphicFilePath = "x.png",
        [nameof(BaseSlideTheme.BackgroundOpacity)] = t => t.BackgroundOpacity = 10,
        [nameof(BaseSlideTheme.MotionBackgroundSpeed)] = t => t.MotionBackgroundSpeed = 2.0,
        [nameof(BaseSlideTheme.DefaultMotionBackgroundVideoPath)] = t => t.DefaultMotionBackgroundVideoPath = "x.mp4",
        [nameof(BaseSlideTheme.DropShadowEnabled)] = t => t.DropShadowEnabled = false,
        [nameof(BaseSlideTheme.DropShadowOffsetX)] = t => t.DropShadowOffsetX = 9M,
        [nameof(BaseSlideTheme.DropShadowOffsetY)] = t => t.DropShadowOffsetY = 9M,
        [nameof(BaseSlideTheme.DropShadowBlurRadius)] = t => t.DropShadowBlurRadius = 9M,
        [nameof(BaseSlideTheme.DropShadowColour)] = t => t.DropShadowArgb = ArgbColor.Parse("#ff0d0e0f"),
    };

    [TestMethod]
    public void Theme_EachMappedMember_ChangesTheRecord()
    {
        CollectionAssert.AreEquivalent(ThemeMapper.MappedMembers.ToList(), ThemeMutations.Keys.ToList(),
            "every mapped member needs a mutation in ThemeMutations");
        foreach (var (member, mutate) in ThemeMutations)
        {
            var baseline = new BaseSlideTheme { Id = Guid.Parse("22222222-2222-2222-2222-222222222222") };
            var changed = new BaseSlideTheme { Id = baseline.Id };
            mutate(changed);
            Assert.AreNotEqual(ThemeMapper.ToRecord(baseline, 1, T), ThemeMapper.ToRecord(changed, 1, T),
                $"changing {member} did not change the ThemeRecord");
        }
    }

    // ---------- songs ----------

    [TestMethod]
    public void Song_RoundTrips_ThroughJson()
    {
        var original = FullSong();
        var record = JsonRoundTrip(SongMapper.ToRecord(original, 2, T));
        var back = SongMapper.ToSong(record);

        Assert.AreEqual(original.UUID, back.UUID);
        Assert.AreEqual(original.Title, back.Title);
        Assert.AreEqual(original.Copyright, back.Copyright);
        Assert.AreEqual(original.Design, back.Design);
        Assert.AreEqual(original.SelectedArrangementId, back.SelectedArrangementId);
        Assert.AreEqual(original.StartOnTitleSlide, back.StartOnTitleSlide);
        Assert.AreEqual(original.EndOnBlankSlide, back.EndOnBlankSlide);
        Assert.AreEqual(original.MotionBackgroundVideoPath, back.MotionBackgroundVideoPath);
        Assert.AreEqual(original.SlideTransitionDurationMs, back.SlideTransitionDurationMs);
        CollectionAssert.AreEqual(original.Arrangement.ToList(), back.Arrangement.ToList());

        Assert.AreEqual(original.Stanzas.Count, back.Stanzas.Count);
        for (var i = 0; i < original.Stanzas.Count; i++)
        {
            Assert.AreEqual(original.Stanzas[i].Id, back.Stanzas[i].Id);
            Assert.AreEqual(original.Stanzas[i].Name, back.Stanzas[i].Name);
            Assert.AreEqual(original.Stanzas[i].Lyrics, back.Stanzas[i].Lyrics);
            Assert.AreEqual(original.Stanzas[i].Design, back.Stanzas[i].Design);
            Assert.AreEqual(original.Stanzas[i].Colour, back.Stanzas[i].Colour);
        }

        CollectionAssert.AreEquivalent(original.Arrangements.Keys.ToList(), back.Arrangements.Keys.ToList());
        foreach (var key in original.Arrangements.Keys)
            CollectionAssert.AreEqual(original.Arrangements[key], back.Arrangements[key], key);
        Assert.AreEqual(2, record.Meta.Version);
    }

    [TestMethod]
    public void Song_EveryPersistedMember_IsCoveredByTheMapper()
    {
        var persisted = PersistedSongMembers().ToHashSet();
        var missing = persisted.Except(SongMapper.MappedMembers).ToList();
        Assert.AreEqual(0, missing.Count,
            "SongItem has persisted members not in the contract: " + string.Join(", ", missing) +
            ". Add them to SongRecord, SongMapper and SongMapper.MappedMembers.");
        var stale = SongMapper.MappedMembers.Except(persisted).ToList();
        Assert.AreEqual(0, stale.Count, "MappedMembers lists members the model no longer persists: " + string.Join(", ", stale));
    }

    [TestMethod]
    public void Song_DefaultStanzaColour_IsWrittenExplicitly()
    {
        var song = new SongItem();
        song.Stanzas.Add(new SongStanza(Guid.NewGuid(), "Chorus", "x"));
        var r = SongMapper.ToRecord(song, 1, T);
        Assert.AreEqual(song.Stanzas[0].Colour, r.Stanzas[0].Colour);
        Assert.IsTrue(r.Stanzas[0].Colour.StartsWith('#'));
    }

    [TestMethod]
    public void Song_MediaPathMap_TranslatesPathsToRefsAndBack()
    {
        var map = new MediaPathMap
        {
            ToRef = p => new MediaRef(MediaKind.Drive, System.IO.Path.GetFileName(p), DriveRelativePath: p),
            ToPath = m => m.DriveRelativePath,
        };
        var song = FullSong();
        var r = SongMapper.ToRecord(song, 1, T, media: map);
        Assert.AreEqual(MediaKind.Drive, r.MotionBackground!.Kind);
        Assert.AreEqual("grace.mp4", r.MotionBackground.Name);
        Assert.AreEqual(song.MotionBackgroundVideoPath, SongMapper.ToSong(r, map).MotionBackgroundVideoPath);

        var theme = ThemeMapper.ToRecord(FullTheme(), 1, T, media: map);
        Assert.AreEqual("loop.mp4", theme.DefaultMotionBackground!.Name);
    }

    [TestMethod]
    public void Song_NoMotionBackground_IsNullOnTheWire()
    {
        var r = SongMapper.ToRecord(new SongItem(), 1, T);
        Assert.IsNull(r.MotionBackground);
        Assert.IsFalse(PortalJson.Serialize(r).Contains("motionBackground"));
        Assert.IsNull(SongMapper.ToSong(r).MotionBackgroundVideoPath);
    }

    // ---------- committed samples ----------

    [TestMethod]
    public void Sample_Song_Parses_AndBuildsASong()
    {
        var record = PortalJson.Deserialize<SongRecord>(Sample("song.json"))!;
        Assert.AreEqual("Amazing Grace", record.Title);
        Assert.AreEqual(2, record.Stanzas.Count);
        var song = SongMapper.ToSong(record);
        Assert.AreEqual(Guid.Parse("11111111-1111-1111-1111-111111111111"), song.UUID);
        Assert.AreEqual("Chorus", song.Stanzas[1].Name);
        Assert.AreEqual(3, song.Arrangements["Standard"].Count);
        Assert.AreEqual("Media/Motion/grace.mp4", song.MotionBackgroundVideoPath);
    }

    [TestMethod]
    public void Sample_Theme_Parses_AndBuildsATheme()
    {
        var record = PortalJson.Deserialize<ThemeRecord>(Sample("theme.json"))!;
        var theme = ThemeMapper.ToTheme(record);
        Assert.AreEqual("Sunday blue", theme.Name);
        Assert.AreEqual(SlideThemeType.SongTheme, theme.Type);
        Assert.AreEqual(88, theme.FontSize);
        Assert.AreEqual(ArgbColor.Parse("#80102030"), theme.BackgroundArgb);
        Assert.AreEqual(1.35M, theme.LineHeightEm);
        Assert.AreEqual(600, (int)(SlideFontWeight)theme.FontWeight);
    }

    // web-song.json / web-theme.json were produced by the web page (song-mapping.js, the theme editor) and read back from the
    // PocketBase server: they prove records written by the browser are valid for the .NET contract and the Data models.
    [TestMethod]
    public void Records_Written_By_The_Web_Page_Map_To_The_Data_Models()
    {
        var songRecord = PortalJson.Deserialize<SongRecord>(Sample("web-song.json"))!;
        var song = SongMapper.ToSong(songRecord);
        Assert.AreEqual("Amazing Grace", song.Title);
        Assert.AreEqual(2, song.Stanzas.Count);
        Assert.AreEqual(songRecord.Meta.Id, song.UUID);
        CollectionAssert.AreEqual(song.Stanzas.Select(s => s.Id).ToArray(), song.Arrangements["Standard"].ToArray());

        var themeRecord = PortalJson.Deserialize<ThemeRecord>(Sample("web-theme.json"))!;
        var theme = ThemeMapper.ToTheme(themeRecord);
        Assert.AreEqual("Sunday blue", theme.Name);
        Assert.AreEqual("Georgia", theme.FontFamilyAsText);
        Assert.AreEqual(700, (int)(SlideFontWeight)theme.FontWeight);
        Assert.AreEqual(ArgbColor.Parse("#ff1e3a8a"), theme.BackgroundArgb);
    }
}

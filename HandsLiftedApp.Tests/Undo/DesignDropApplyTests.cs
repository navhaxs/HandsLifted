using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Importer.Scripture;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class DesignDropApplyTests
{
    private string _dir = "";

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "DesignDropApplyTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // a debounced write-through save can land after the test body returns
        }
    }

    private static Task Run(Action body) => DispatcherTestThread.Run(() =>
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        body();
        return Task.CompletedTask;
    });

    private static BaseSlideTheme Theme(PlaylistInstance playlist, SlideThemeType type, string name = "Blue")
    {
        var theme = new BaseSlideTheme { Name = name, Type = type };
        if (type == SlideThemeType.General)
        {
            var layout = new CustomSlide();
            layout.SlideElements.Add(new TextElement
                { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 });
            theme.SetLayouts(layout, null, null, null, null);
        }

        playlist.Designs.Add(theme);
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static CustomSlide TextSlide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = text, X = 10, Y = 20, Width = 400, Height = 200, FontSize = 40 });
        return slide;
    }

    private static CustomSlide[] SlidesOf(PlaylistInstance playlist, Guid itemId) =>
        ((MediaGroupItemInstance)playlist.Items.Single(i => i.UUID == itemId)).Items
        .OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToArray();

    private static SlideSnapshot[] Snapshots(CustomSlide[] slides) => slides.Select(SlideSnapshot.Of).ToArray();

    private static bool Drop(PlaylistInstance playlist, Item item, BaseSlideTheme theme)
    {
        var plan = DesignDrop.Plan(theme, item);
        Assert.IsNotNull(plan);
        return DesignDropApply.Execute(playlist, item, theme, plan);
    }

    private SongItemInstance Song(PlaylistInstance playlist)
    {
        var song = new SongItem { Title = "Song" };
        Globals.Instance.SongLibraryIndex.Register(song, Path.Combine(_dir, "song.xml"), _dir);
        var item = new SongItemInstance(playlist) { SongId = song.UUID };
        playlist.Items.Add(item);
        return item;
    }

    private static MediaGroupItemInstance Group(PlaylistInstance playlist)
    {
        var group = new MediaGroupItemInstance(playlist) { Title = "Group" };
        group.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("one") });
        group.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("two") });
        group.GenerateSlides();
        playlist.Items.Add(group);
        return group;
    }

    private (SlideBlockItem Block, SlideBlockItemInstance Item) Block(PlaylistInstance playlist)
    {
        var block = new SlideBlockItem { Title = "Block" };
        block.Items.Add(new MediaGroupItem.SlideItem { SlideData = TextSlide("one") });
        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, "Block.slideblock.xml"), _dir);
        var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
        playlist.Items.Add(item);
        return (block, item);
    }

    private static TextElement Body(CustomSlide slide) =>
        slide.SlideElements.OfType<TextElement>().Single(t => t.Role == TextRole.Body);

    [TestMethod]
    public Task Group_SlideEditedSinceTheDrop_IsLeftAlone() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var group = Group(playlist);
        var slides = SlidesOf(playlist, group.UUID);
        playlist.UndoStack.Clear();
        var before = Snapshots(slides);
        Drop(playlist, group, theme);
        var themed = Snapshots(slides);

        Body(slides[0]).Text = "typo fixed";
        Assert.IsTrue(playlist.UndoStack.Undo());

        Assert.AreEqual("typo fixed", Body(slides[0]).Text);
        Assert.AreEqual(before[1], SlideSnapshot.Of(slides[1]));

        Assert.IsTrue(playlist.UndoStack.Redo());
        Assert.AreEqual("typo fixed", Body(slides[0]).Text);
        Assert.AreEqual(themed[1], SlideSnapshot.Of(slides[1]));
    });

    [TestMethod]
    public Task Block_SlideEditedSinceTheDrop_IsLeftAlone() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var (block, item) = Block(playlist);
        var slide = ((MediaGroupItem.SlideItem)block.Items[0]).SlideData;
        playlist.UndoStack.Clear();
        Drop(playlist, item, theme);

        Body(slide).Text = "typo fixed";
        var edited = SlideSnapshot.Of(slide);

        Assert.IsTrue(playlist.UndoStack.Undo());
        Assert.AreEqual(edited, SlideSnapshot.Of(slide));
        Assert.IsTrue(playlist.UndoStack.Redo());
        Assert.AreEqual(edited, SlideSnapshot.Of(slide));
    });

    [TestMethod]
    public Task Group_RebuiltWithMultiLineText_IsStillUndone() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var group = Group(playlist);
        var id = group.UUID;
        ((TextElement)SlidesOf(playlist, id)[0].SlideElements[0]).Text = "one\r\ntwo";
        playlist.UndoStack.Clear();
        Drop(playlist, group, theme);

        playlist.UndoStack.Execute(new RemovePlaylistItemAction(playlist, group));
        playlist.UndoStack.Undo();
        Assert.IsTrue(playlist.UndoStack.Undo());

        var restored = (TextElement)SlidesOf(playlist, id)[0].SlideElements.Single();
        Assert.AreEqual(40, restored.FontSize);
        Assert.AreEqual(TextRole.None, restored.Role);
    });

    [TestMethod]
    public Task Group_SameDesignAgain_ChangesAndRecordsNothing() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var group = Group(playlist);
        Drop(playlist, group, theme);
        playlist.UndoStack.Clear();

        Assert.IsFalse(Drop(playlist, group, theme));
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task Link_SetsSongDesign_AsOneStep() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.SongTheme);
        var item = Song(playlist);
        var before = item.Design;
        playlist.UndoStack.Clear();

        Assert.IsTrue(Drop(playlist, item, theme));

        Assert.AreEqual(theme.Id, item.Design);
        Assert.AreEqual("Change Theme", playlist.UndoStack.UndoDescription);
        Assert.IsTrue(playlist.UndoStack.Undo());
        Assert.AreEqual(before, item.Design);
        Assert.IsFalse(playlist.UndoStack.CanUndo);
        Assert.IsTrue(playlist.UndoStack.Redo());
        Assert.AreEqual(theme.Id, item.Design);
    });

    [TestMethod]
    public Task Link_Scripture_SetsDesignAndUndoes() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.ScriptureTheme);
        var item = new ScriptureItemInstance(playlist, new ScriptureLocalUsxStore(_dir));
        playlist.Items.Add(item);
        playlist.UndoStack.Clear();

        Assert.IsTrue(Drop(playlist, item, theme));

        Assert.AreEqual(theme.Id, item.Design);
        Assert.IsTrue(playlist.UndoStack.Undo());
        Assert.AreEqual(Guid.Empty, item.Design);
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task Link_SameDesignAgain_ChangesAndRecordsNothing() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.SongTheme);
        var item = Song(playlist);
        Drop(playlist, item, theme);
        playlist.UndoStack.Clear();

        Assert.IsFalse(Drop(playlist, item, theme));
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task TwoDropsQuickly_AreTwoSteps() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var a = Theme(playlist, SlideThemeType.SongTheme, "A");
        var b = Theme(playlist, SlideThemeType.SongTheme, "B");
        var item = Song(playlist);
        playlist.UndoStack.Clear();

        Drop(playlist, item, a);
        Drop(playlist, item, b);

        Assert.IsTrue(playlist.UndoStack.Undo());
        Assert.AreEqual(a.Id, item.Design);
    });

    [TestMethod]
    public Task Group_Apply_IsOneStep_AndSurvivesGroupDeleteAndUndo() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var group = Group(playlist);
        var id = group.UUID;
        playlist.UndoStack.Clear();
        var before = Snapshots(SlidesOf(playlist, id));

        Assert.IsTrue(Drop(playlist, group, theme));
        var after = Snapshots(SlidesOf(playlist, id));
        CollectionAssert.AreNotEqual(before, after);
        Assert.AreEqual("Apply Theme", playlist.UndoStack.UndoDescription);

        playlist.UndoStack.Execute(new RemovePlaylistItemAction(playlist, group));
        Assert.IsTrue(playlist.UndoStack.Undo(), "the group comes back");
        Assert.AreNotSame(group, playlist.Items.Single(), "rebuilt from a snapshot");
        CollectionAssert.AreEqual(after, Snapshots(SlidesOf(playlist, id)));

        Assert.IsTrue(playlist.UndoStack.Undo(), "the apply is undone on the rebuilt group");
        CollectionAssert.AreEqual(before, Snapshots(SlidesOf(playlist, id)));
        Assert.IsFalse(playlist.UndoStack.CanUndo);

        Assert.IsTrue(playlist.UndoStack.Redo());
        CollectionAssert.AreEqual(after, Snapshots(SlidesOf(playlist, id)));
    });

    [TestMethod]
    public Task Group_Apply_MarksPlaylistDirty() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var group = Group(playlist);
        playlist.PlaylistFilePath = Path.Combine(_dir, "playlist.xml");
        Dispatcher.UIThread.RunJobs();
        playlist.DirtyTracker.MarkSaved(PlaylistDirtyTracker.ComputeHash(playlist, playlist.PlaylistFilePath));
        var changed = 0;
        playlist.Changed += (_, _) => changed++;

        Drop(playlist, group, theme);

        Assert.IsTrue(playlist.IsDirty, "the indicator reacts at once");
        Assert.IsTrue(changed > 0, "and auto-save hears of it");
        Assert.IsTrue(playlist.DirtyTracker.Refresh());

        playlist.UndoStack.Undo();
        Assert.IsFalse(playlist.DirtyTracker.Refresh());
    });

    [TestMethod]
    public Task Block_Apply_EditorClosed_GoesToPlaylistHistory() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var (block, item) = Block(playlist);
        playlist.UndoStack.Clear();
        var slides = block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToArray();
        var before = Snapshots(slides);

        Assert.IsTrue(Drop(playlist, item, theme));

        CollectionAssert.AreNotEqual(before, Snapshots(slides));
        Assert.IsTrue(playlist.UndoStack.Undo());
        CollectionAssert.AreEqual(before, Snapshots(slides));
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task Apply_PictureWithoutAMediaLibrary_ChangesNothing() => Run(() =>
    {
        var playlist = new PlaylistInstance();
        var theme = Theme(playlist, SlideThemeType.General);
        var picture = Path.Combine(_dir, "art.png");
        File.WriteAllText(picture, "art");
        var layout = new CustomSlide();
        layout.SlideElements.Add(new TextElement { Role = TextRole.Body, Width = 1700, Height = 300 });
        layout.SlideElements.Add(new ImageElement { FilePath = picture, Width = 30, Height = 40 });
        theme.SetLayouts(layout, null, null, null, null);
        Dispatcher.UIThread.RunJobs();
        var group = Group(playlist);
        Globals.Instance.AppPreferences!.MediaLibraryPath = "";
        playlist.UndoStack.Clear();
        var before = Snapshots(SlidesOf(playlist, group.UUID));

        Assert.IsFalse(Drop(playlist, group, theme));

        CollectionAssert.AreEqual(before, Snapshots(SlidesOf(playlist, group.UUID)));
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });
}

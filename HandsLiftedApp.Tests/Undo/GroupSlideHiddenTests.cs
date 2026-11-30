using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class GroupSlideHiddenTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GroupSlideHiddenTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
    }

    [TestCleanup]
    public void Teardown()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private static MediaGroupItem.MediaItem Media(string path) => new() { SourceMediaFilePath = path };

    private static MediaGroupItemInstance Group(PlaylistInstance p, string title, params string[] paths)
    {
        var g = new MediaGroupItemInstance(p) { Title = title };
        foreach (var path in paths) g.Items.Add(Media(path));
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear(); // initializer / setup assignments are recorded as edits
        return g;
    }

    /// <summary>A PDF group over real (distinct) .png files, so the slides have image-hash keys.</summary>
    private PDFSlidesGroupItemInstance Pdf(PlaylistInstance p, int pages)
    {
        var pdf = new PDFSlidesGroupItemInstance(p) { Title = "Pdf" };
        for (var i = 0; i < pages; i++)
        {
            var path = Path.Combine(_tempDir, $"page{i}.png");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, (byte)i });
            pdf.Items.Add(Media(path));
        }

        p.Items.Add(pdf);
        pdf.GenerateSlides();
        p.UndoStack.Clear();
        return pdf;
    }

    private static string Hidden(MediaGroupItem g) =>
        string.Concat(g.Items.Select(i => i.IsHidden ? "h" : "v"));

    private static string SlidesHidden(IItemInstance g) =>
        string.Concat(g.Slides.Select(s => s.IsHidden ? "h" : "v"));

    /// <summary>Registers Sync keys for the group's current items, the way a Sync does (same fields, same Reset).</summary>
    private static void SetSlideKeys(PDFSlidesGroupItemInstance group, params string?[] keys)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var list = keys.ToList();
        typeof(PDFSlidesGroupItemInstance).GetField("_slideKeys", flags)!.SetValue(group, list);
        var map = (SlideKeyMap)typeof(PDFSlidesGroupItemInstance).GetField("_slideKeyMap", flags)!.GetValue(group)!;
        map.Reset(group.Items.ToList(), list);
    }

    // ---------------- hide / unhide ----------------

    [TestMethod]
    public Task Hide_SetsFlag_UndoRestores_RedoReapplies() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");

        GroupSlideEdits.SetHidden(g, new[] { 1 }, true);
        Assert.AreEqual("vhv", Hidden(g));
        Assert.AreEqual("vhv", SlidesHidden(g));

        p.UndoStack.Undo();
        Assert.AreEqual("vvv", Hidden(g));
        Assert.AreEqual("vvv", SlidesHidden(g));

        p.UndoStack.Redo();
        Assert.AreEqual("vhv", Hidden(g));
        Assert.AreEqual("vhv", SlidesHidden(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Unhide_ClearsFlag_UndoReHides() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");
        GroupSlideEdits.SetHidden(g, new[] { 0, 2 }, true);

        GroupSlideEdits.SetHidden(g, new[] { 0 }, false);
        Assert.AreEqual("vvh", Hidden(g));

        p.UndoStack.Undo();
        Assert.AreEqual("hvh", Hidden(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HideSeveral_IsOneUndoStep() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C", "D");

        GroupSlideEdits.SetHidden(g, new[] { 3, 1, 1 }, true);
        Assert.AreEqual("vhvh", Hidden(g));

        p.UndoStack.Undo();
        Assert.AreEqual("vvvv", Hidden(g));
        Assert.IsFalse(p.UndoStack.CanUndo, "one step only");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_AlreadyHidden_RecordsNothing() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");
        GroupSlideEdits.SetHidden(g, new[] { 1 }, true);
        p.UndoStack.Clear();

        GroupSlideEdits.SetHidden(g, new[] { 1 }, true);
        GroupSlideEdits.SetHidden(g, new[] { 0 }, false);

        Assert.IsFalse(p.UndoStack.CanUndo);
        Assert.AreEqual("vhv", Hidden(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_MenuTextNamesTheAction() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");

        GroupSlideEdits.SetHidden(g, new[] { 0 }, true);
        StringAssert.Contains(p.UndoStack.UndoMenuText, "Hide Slide");
        p.UndoStack.Undo();

        GroupSlideEdits.SetHidden(g, new[] { 0, 1 }, true);
        StringAssert.Contains(p.UndoStack.UndoMenuText, "Hide Slides");
        GroupSlideEdits.SetHidden(g, new[] { 0 }, false);
        StringAssert.Contains(p.UndoStack.UndoMenuText, "Unhide Slide");
        GroupSlideEdits.SetHidden(g, new[] { 2 }, true, "Custom Text");
        StringAssert.Contains(p.UndoStack.UndoMenuText, "Custom Text");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_OutOfRange_Throws() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B");

        Assert.ThrowsException<InvalidOperationException>(() => GroupSlideEdits.SetHidden(g, new[] { 2 }, true));
        Assert.IsFalse(p.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_HandMadeGroup_LeavesHiddenSlideKeysEmpty() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");

        GroupSlideEdits.SetHidden(g, new[] { 0, 1 }, true);

        Assert.AreEqual(0, g.HiddenSlideKeys.Count);
        return Task.CompletedTask;
    });

    // ---------------- sync-based groups: keys on the group ----------------

    [TestMethod]
    public Task Hide_PdfGroup_AddsSlideKeyToGroup_UnhideRemovesIt_UndoRestores() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);

        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, true);
        Assert.AreEqual(1, pdf.HiddenSlideKeys.Count);
        StringAssert.StartsWith(pdf.HiddenSlideKeys[0], "sha:");
        var key = pdf.HiddenSlideKeys[0];
        Assert.AreEqual("vhv", SlidesHidden(pdf));

        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, false);
        Assert.AreEqual(0, pdf.HiddenSlideKeys.Count);

        p.UndoStack.Undo(); // the unhide
        Assert.AreEqual(1, pdf.HiddenSlideKeys.Count);
        Assert.AreEqual(key, pdf.HiddenSlideKeys[0]);
        Assert.AreEqual("vhv", SlidesHidden(pdf));

        p.UndoStack.Undo(); // the hide
        Assert.AreEqual(0, pdf.HiddenSlideKeys.Count);
        Assert.AreEqual("vvv", SlidesHidden(pdf));

        p.UndoStack.Redo();
        Assert.AreEqual(key, pdf.HiddenSlideKeys.Single());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_PdfGroupWithSlideKeys_UsesGroupKey() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        SetSlideKeys(pdf, "id:1", "id:2", "id:3");

        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, true);

        CollectionAssert.AreEqual(new[] { "id:2" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_AfterMove_UsesTheKeyOfTheMovedItem_NotTheKeyAtThatIndex() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        SetSlideKeys(pdf, "id:1", "id:2", "id:3");

        GroupSlideEdits.Move(pdf, 0, 2); // order is now 2,3,1
        GroupSlideEdits.SetHidden(pdf, new[] { 2 }, true); // the original first slide

        CollectionAssert.AreEqual(new[] { "id:1" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_AfterCountPreservingDeleteAndInsert_InsertedItemGetsShaKey() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        SetSlideKeys(pdf, "id:1", "id:2", "id:3");

        GroupSlideEdits.RemoveAt(pdf, 1);
        var newPath = Path.Combine(_tempDir, "inserted.png");
        File.WriteAllBytes(newPath, new byte[] { 9, 9, 9 });
        GroupSlideEdits.Insert(pdf, 1, Media(newPath)); // same count again
        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, true);

        Assert.AreEqual(1, pdf.HiddenSlideKeys.Count);
        StringAssert.StartsWith(pdf.HiddenSlideKeys[0], "sha:");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_TwoSlidesWithTheSameKey_UnhideOne_LeavesOneOccurrence() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        SetSlideKeys(pdf, "sha:SAME", "sha:SAME", "id:3");

        GroupSlideEdits.SetHidden(pdf, new[] { 0, 1 }, true);
        CollectionAssert.AreEqual(new[] { "sha:SAME", "sha:SAME" }, pdf.HiddenSlideKeys);

        GroupSlideEdits.SetHidden(pdf, new[] { 0 }, false);
        CollectionAssert.AreEqual(new[] { "sha:SAME" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    private static string Sha(string path) => SlideIdentity.KeysFor(new[] { path }, null)[0]!;

    [TestMethod]
    public Task SyncThenUnhide_RemovesTheSyncedKey() => DispatcherTestThread.Run(() =>
    {
        var oldDir = Directory.CreateDirectory(Path.Combine(_tempDir, "old")).FullName;
        var oldB = Path.Combine(oldDir, "2.png");
        File.WriteAllText(oldB, "page B");
        var dir = Directory.CreateDirectory(Path.Combine(_tempDir, "new")).FullName;
        File.WriteAllText(Path.Combine(dir, "1.png"), "page A");
        File.WriteAllText(Path.Combine(dir, "2.png"), "page B");
        File.WriteAllText(Path.Combine(dir, "3.png"), "page C");

        var p = new PlaylistInstance();
        var pdf = new PDFSlidesGroupItemInstance(p) { Title = "Pdf" };
        p.Items.Add(pdf);
        pdf.HiddenSlideKeys = new List<string> { Sha(oldB) };
        pdf.ApplySlidesFromDirectory(dir);
        p.UndoStack.Clear();
        Assert.AreEqual("vhv", SlidesHidden(pdf));

        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, false);

        Assert.AreEqual(0, pdf.HiddenSlideKeys.Count);
        Assert.AreEqual("vvv", SlidesHidden(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Unhide_SlideStoredUnderItsFileHash_WhileItsSyncKeyIsAnId_RemovesTheHashKey() =>
        DispatcherTestThread.Run(() =>
        {
            // a hash key kept from an earlier Sync (see SlideIdentity.CarryHidden) while the slide's key is now an id
            var p = new PlaylistInstance();
            var pdf = Pdf(p, 3);
            SetSlideKeys(pdf, "id:1", "id:2", "id:3");
            pdf.HiddenSlideKeys = new List<string> { Sha(((MediaGroupItem.MediaItem)pdf.Items[1]).SourceMediaFilePath!), "id:3" };
            pdf.Items[1].IsHidden = true;
            pdf.Items[2].IsHidden = true;
            pdf.GenerateSlides();
            p.UndoStack.Clear();

            GroupSlideEdits.SetHidden(pdf, new[] { 1 }, false);

            CollectionAssert.AreEqual(new[] { "id:3" }, pdf.HiddenSlideKeys);
            p.UndoStack.Undo();
            Assert.AreEqual(2, pdf.HiddenSlideKeys.Count);
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task Unhide_BothTheIdAndTheHashKeyStored_RemovesOnlyTheIdKey() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        SetSlideKeys(pdf, "id:1", "id:2", "id:3");
        var sha = Sha(((MediaGroupItem.MediaItem)pdf.Items[1]).SourceMediaFilePath!);
        pdf.HiddenSlideKeys = new List<string> { "id:2", sha };
        pdf.Items[1].IsHidden = true;
        pdf.GenerateSlides();
        p.UndoStack.Clear();

        GroupSlideEdits.SetHidden(pdf, new[] { 1 }, false);

        CollectionAssert.AreEqual(new[] { sha }, pdf.HiddenSlideKeys, "at most one occurrence is removed");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Hide_NullKey_IsSkipped() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        ((MediaGroupItem.MediaItem)pdf.Items[1]).SourceMediaFilePath = Path.Combine(_tempDir, "clip.mp4"); // unkeyable
        SetSlideKeys(pdf, "id:1", null, "id:3");

        GroupSlideEdits.SetHidden(pdf, new[] { 1, 2 }, true);

        CollectionAssert.AreEqual(new[] { "id:3" }, pdf.HiddenSlideKeys);
        Assert.AreEqual("vhh", Hidden(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HiddenSlideKeys_RaisesContentChanged_AndPropertyChanged() => DispatcherTestThread.Run(() =>
    {
        var g = new MediaGroupItem();
        var content = 0;
        var property = 0;
        g.ContentChanged += (_, _) => content++;
        g.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MediaGroupItem.HiddenSlideKeys)) property++;
        };

        g.HiddenSlideKeys = new List<string> { "id:1" };

        Assert.AreEqual(1, content);
        Assert.AreEqual(1, property);

        g.HiddenSlideKeys = null!;
        Assert.IsNotNull(g.HiddenSlideKeys, "never null");
        Assert.AreEqual(0, g.HiddenSlideKeys.Count);
        return Task.CompletedTask;
    });

    // ---------------- persistence ----------------

    private static IEnumerable<(string Name, Func<PlaylistInstance, MediaGroupItem> Make)> SyncGroups()
    {
        yield return ("Pdf", p => new PDFSlidesGroupItemInstance(p) { Title = "Pdf", SourcePresentationFile = @"C:\a.pdf" });
        yield return ("PowerPoint", p => new PowerPointPresentationItemInstance(p) { Title = "Deck", SourcePresentationFile = @"C:\deck.pptx" });
        yield return ("GoogleSlides", p => new GoogleSlidesGroupItemInstance(p) { Title = "G", SourceGooglePresentationId = "abc123" });
    }

    [TestMethod]
    public void HiddenSlideKeys_RoundTripThroughPlaylistXml_ForPdfPowerPointAndGoogleSlides()
    {
        foreach (var (name, make) in SyncGroups())
        {
            var p = new PlaylistInstance();
            var g = make(p);
            g.HiddenSlideKeys = new List<string> { "id:7", "sha:ABCD" };
            p.Items.Add(g);

            var path = Path.Combine(_tempDir, name + ".xml");
            HandsLiftedDocXmlSerializer.SerializePlaylist(p, path);
            var plain = (MediaGroupItem)HandsLiftedDocXmlSerializer.DeserializePlaylist(path).Items.Single();
            CollectionAssert.AreEqual(new[] { "id:7", "sha:ABCD" }, plain.HiddenSlideKeys, name + " (plain)");

            var loaded = (MediaGroupItem)ItemInstanceFactory.ToItemInstance(plain, p);
            CollectionAssert.AreEqual(new[] { "id:7", "sha:ABCD" }, loaded.HiddenSlideKeys, name + " (loaded)");
        }
    }

    [TestMethod]
    public void EmptyHiddenSlideKeys_WriteNoElement()
    {
        foreach (var (name, make) in SyncGroups())
        {
            var p = new PlaylistInstance();
            p.Items.Add(make(p));

            var path = Path.Combine(_tempDir, name + "-empty.xml");
            HandsLiftedDocXmlSerializer.SerializePlaylist(p, path);

            var xml = File.ReadAllText(path);
            Assert.IsFalse(xml.Contains("HiddenSlideKeys"), name + ": " + xml);
        }
    }

    [TestMethod]
    public void DeleteGroupWithHiddenSlide_ThenUndo_HiddenFlagsReturn()
    {
        var p = new PlaylistInstance
            { Title = "p", PlaylistFilePath = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".xml") };
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        g.Items.Add(Media("a.png"));
        g.Items.Add(Media("b.png"));
        g.Items.Add(Media("c.png"));
        p.Items.Add(g);
        g.GenerateSlides();
        GroupSlideEdits.SetHidden(g, new[] { 1 }, true);
        var id = g.UUID;

        p.UndoStack.Execute(new RemovePlaylistItemAction(p, g));
        p.UndoStack.Undo();

        var restored = (MediaGroupItem)p.Items.Single(i => i.UUID == id);
        Assert.AreEqual("vhv", Hidden(restored));
        Assert.AreEqual("vhv", SlidesHidden((IItemInstance)restored));
    }

    [TestMethod]
    public void DeleteSyncGroupWithHiddenSlide_ThenUndo_HiddenSlideKeysReturn()
    {
        var p = new PlaylistInstance
            { Title = "p", PlaylistFilePath = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".xml") };
        var pdf = Pdf(p, 3);
        GroupSlideEdits.SetHidden(pdf, new[] { 2 }, true);
        var expected = pdf.HiddenSlideKeys.ToArray();
        Assert.AreEqual(1, expected.Length);
        var id = pdf.UUID;

        p.UndoStack.Execute(new RemovePlaylistItemAction(p, pdf));
        p.UndoStack.Undo();

        var restored = (MediaGroupItem)p.Items.Single(i => i.UUID == id);
        CollectionAssert.AreEqual(expected, restored.HiddenSlideKeys);
    }

    // ---------------- hiding never navigates ----------------

    [TestMethod]
    public Task HideSlide_DoesNotChangeSelectedSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");
        p.SelectedItemIndex = 0;
        g.SelectedSlideIndex = 1;
        await Task.Delay(150);
        var live = g.ActiveSlide;

        GroupSlideEdits.SetHidden(g, new[] { 1 }, true); // hide the live slide itself
        await Task.Delay(150);
        Assert.AreEqual(1, g.SelectedSlideIndex);
        Assert.AreSame(live, g.ActiveSlide);
        Assert.AreEqual(0, p.SelectedItemIndex);

        GroupSlideEdits.SetHidden(g, new[] { 0 }, true); // hide another
        Assert.AreEqual(1, g.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual(1, g.SelectedSlideIndex);
    });

    /// <summary>Groups whose GenerateSlides() builds NEW slide objects (so a regenerate would re-send the live slide).</summary>
    private static IEnumerable<(string Name, Func<PlaylistInstance, MediaGroupItem> Make)> RegeneratingGroups()
    {
        yield return ("Pdf", p => new PDFSlidesGroupItemInstance(p) { Title = "Pdf" });
        yield return ("PowerPoint", p => new PowerPointPresentationItemInstance(p) { Title = "Deck" });
        yield return ("GoogleSlides", p => new GoogleSlidesGroupItemInstance(p) { Title = "G" });
    }

    private static void AssertSameSlides(IReadOnlyList<HandsLiftedApp.Data.Slides.Slide> expected, IItemInstance g,
        string message)
    {
        var actual = g.Slides;
        Assert.AreEqual(expected.Count, actual.Count, message);
        for (var i = 0; i < expected.Count; i++) Assert.AreSame(expected[i], actual[i], $"{message}: slide {i}");
    }

    [TestMethod]
    public Task Hide_InGroupThatRegeneratesNewSlides_KeepsSlideObjectsAndLiveSlide_ThroughUndoRedo() =>
        DispatcherTestThread.Run(async () =>
        {
            foreach (var (name, make) in RegeneratingGroups())
            {
                var p = new PlaylistInstance();
                var g = make(p);
                for (var i = 0; i < 3; i++)
                {
                    var path = Path.Combine(_tempDir, $"{name}{i}.png");
                    File.WriteAllBytes(path, new byte[] { 7, (byte)i });
                    g.Items.Add(Media(path));
                }

                p.Items.Add(g);
                GroupSlideAction.Regenerate(g);
                p.UndoStack.Clear();
                var instance = (IItemInstance)g;
                p.SelectedItemIndex = 0;
                instance.SelectedSlideIndex = 1;
                await Task.Delay(150);
                var slides = instance.Slides.ToList();
                var live = instance.ActiveSlide;
                Assert.AreSame(slides[1], live, name + ": precondition");

                GroupSlideEdits.SetHidden(g, new[] { 1 }, true); // hide the live slide itself
                await Task.Delay(150);
                AssertSameSlides(slides, instance, name + " after hide");
                Assert.AreSame(live, instance.ActiveSlide, name + " after hide");
                Assert.AreEqual(1, instance.SelectedSlideIndex, name);
                Assert.AreEqual("vhv", Hidden(g), name);
                Assert.AreEqual("vhv", SlidesHidden(instance), name);

                p.UndoStack.Undo();
                await Task.Delay(150);
                AssertSameSlides(slides, instance, name + " after undo");
                Assert.AreSame(live, instance.ActiveSlide, name + " after undo");
                Assert.AreEqual("vvv", Hidden(g), name);
                Assert.AreEqual("vvv", SlidesHidden(instance), name);

                p.UndoStack.Redo();
                await Task.Delay(150);
                AssertSameSlides(slides, instance, name + " after redo");
                Assert.AreSame(live, instance.ActiveSlide, name + " after redo");
                Assert.AreEqual("vhv", Hidden(g), name);
                Assert.AreEqual("vhv", SlidesHidden(instance), name);
            }
        });

    [TestMethod]
    public Task Hide_WhenSlidesDontMapOneToOneOntoItems_StillRegenerates() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        g.Items.Add(Media("a.png"));
        g.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = null }); // makes no slide
        g.Items.Add(Media("c.png"));
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        Assert.AreEqual(2, g.Slides.Count, "precondition");

        GroupSlideEdits.SetHidden(g, new[] { 2 }, true);
        Assert.AreEqual("vh", SlidesHidden(g));

        p.UndoStack.Undo();
        Assert.AreEqual("vv", SlidesHidden(g));

        p.UndoStack.Redo();
        Assert.AreEqual("vh", SlidesHidden(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HideSlide_InPdfGroup_KeepsSelectedSlide() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3);
        p.SelectedItemIndex = 0;
        pdf.SelectedSlideIndex = 2;
        await Task.Delay(150);

        GroupSlideEdits.SetHidden(pdf, new[] { 0, 2 }, true);

        Assert.AreEqual(2, pdf.SelectedSlideIndex);
        Assert.AreEqual(0, p.SelectedItemIndex);
    });
}

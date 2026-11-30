using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

/// <summary>
/// A Sync rebuilds a PDF / PowerPoint / Google Slides group's slides from scratch; the persisted
/// <see cref="MediaGroupItem.HiddenSlideKeys"/> decide which of the new slides come back hidden.
/// </summary>
[TestClass]
public class SlideIdentityHiddenTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SlideIdentityHiddenTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
    }

    [TestCleanup]
    public void Teardown()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    /// <summary>A .png file whose bytes are <paramref name="content"/> (never decoded, only hashed).</summary>
    private string Png(string name, string content, string? dir = null)
    {
        var path = Path.Combine(dir ?? _tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Sha(string path) => SlideIdentity.KeysFor(new[] { path }, null)[0]!;

    private static List<MediaGroupItem.GroupItem> ItemsOver(IEnumerable<string> files) =>
        files.Select(f => (MediaGroupItem.GroupItem)new MediaGroupItem.MediaItem { SourceMediaFilePath = f }).ToList();

    private static bool[] Hidden(IEnumerable<MediaGroupItem.GroupItem> items) =>
        items.Select(i => ((MediaGroupItem.MediaItem)i).IsHidden).ToArray();

    private static PDFSlidesGroupItemInstance NewPdf() => new(new PlaylistInstance());

    [TestMethod]
    public Task CarryHidden_SameFileContent_ReHidesAtNewPosition() => DispatcherTestThread.Run(() =>
    {
        var a = Png("a.png", "page A");
        var b = Png("b.png", "page B");
        var c = Png("c.png", "page C");
        var d = Png("d.png", "page D");
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { Sha(b) };

        var files = new[] { c, b, a, d };
        var items = ItemsOver(files);
        var keys = SlideIdentity.KeysFor(files, null);
        SlideIdentity.CarryHidden(pdf, items, keys, files);

        CollectionAssert.AreEqual(new[] { false, true, false, false }, Hidden(items));
        CollectionAssert.AreEqual(new[] { keys[1]! }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_RemovedPage_IsDropped() => DispatcherTestThread.Run(() =>
    {
        var a = Png("a.png", "page A");
        var b = Png("b.png", "page B");
        var gone = Png("gone.png", "page that is no longer in the PDF");
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { Sha(gone) };
        File.Delete(gone);

        var files = new[] { a, b };
        var items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(files, null), files);

        CollectionAssert.AreEqual(new[] { false, false }, Hidden(items));
        Assert.AreEqual(0, pdf.HiddenSlideKeys.Count, "a stored key with no matching page does not linger");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_IdenticalPages_AreMatchedOneToOne() => DispatcherTestThread.Run(() =>
    {
        var blank1 = Png("p1.png", "blank page");
        var blank2 = Png("p2.png", "blank page");
        var files = new[] { blank1, blank2 };
        var key = Sha(blank1);

        // one stored key, two identical pages: only the first is hidden
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { key };
        var items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(files, null), files);
        CollectionAssert.AreEqual(new[] { true, false }, Hidden(items));
        Assert.AreEqual(1, pdf.HiddenSlideKeys.Count);

        // two stored keys, two identical pages: both hidden
        pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { key, key };
        items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(files, null), files);
        CollectionAssert.AreEqual(new[] { true, true }, Hidden(items));
        Assert.AreEqual(2, pdf.HiddenSlideKeys.Count);

        // two stored keys, one matching page: one hidden, the surplus key is dropped, nothing throws
        var onlyOne = new[] { blank1 };
        pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { key, key };
        items = ItemsOver(onlyOne);
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(onlyOne, null), onlyOne);
        CollectionAssert.AreEqual(new[] { true }, Hidden(items));
        Assert.AreEqual(1, pdf.HiddenSlideKeys.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_IdKeys_Match() => DispatcherTestThread.Run(() =>
    {
        var files = new[] { Png("a.png", "a"), Png("b.png", "b"), Png("c.png", "c") };
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { "id:s2" };

        var items = ItemsOver(files);
        var keys = new string?[] { "id:s1", "id:s2", "id:s3" };
        SlideIdentity.CarryHidden(pdf, items, keys, files);

        CollectionAssert.AreEqual(new[] { false, true, false }, Hidden(items));
        CollectionAssert.AreEqual(new[] { "id:s2" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_StoredShaKeyNewIdKeys_FallsBackToHash() => DispatcherTestThread.Run(() =>
    {
        // the third slide has the same bytes as the page that was hidden under its old (hash) key
        var files = new[] { Png("a.png", "page A"), Png("b.png", "page B"), Png("x.png", "page X") };
        var storedFile = Png("stored.png", "page X");
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { Sha(storedFile) };

        var items = ItemsOver(files);
        var keys = new string?[] { "id:1", "id:2", "id:3" };
        SlideIdentity.CarryHidden(pdf, items, keys, files);

        CollectionAssert.AreEqual(new[] { false, false, true }, Hidden(items));
        CollectionAssert.AreEqual(new[] { "id:3" }, pdf.HiddenSlideKeys, "the key scheme refreshes to id:");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_UnreadableNewFiles_DoNotMatchTheHashFallback() => DispatcherTestThread.Run(() =>
    {
        var missing = Path.Combine(_tempDir, "missing.png");
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { "sha:ABCDEF" };

        var items = ItemsOver(new[] { missing });
        SlideIdentity.CarryHidden(pdf, items, new string?[] { "id:1" }, new[] { missing });

        CollectionAssert.AreEqual(new[] { false }, Hidden(items));
        // no new key is a sha: key, so this Sync can't tell whether the page is gone: the key is kept
        CollectionAssert.AreEqual(new[] { "sha:ABCDEF" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_IdKeysThenAllShaSync_KeepsTheStoredKeys_AndHidesNothing() => DispatcherTestThread.Run(() =>
    {
        // e.g. a PowerPoint Sync that couldn't read the slide ids (deck open in PowerPoint): every slide gets a hash
        var files = new[] { Png("a.png", "a"), Png("b.png", "b"), Png("c.png", "c") };
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { "id:s2", "id:s3" };

        var items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(files, null), files);

        CollectionAssert.AreEqual(new[] { false, false, false }, Hidden(items));
        CollectionAssert.AreEqual(new[] { "id:s2", "id:s3" }, pdf.HiddenSlideKeys, "not wiped");

        // the ids come back on the next Sync: the slides are hidden again
        items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, new string?[] { "id:s1", "id:s2", "id:s3" }, files);
        CollectionAssert.AreEqual(new[] { false, true, true }, Hidden(items));
        CollectionAssert.AreEqual(new[] { "id:s2", "id:s3" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_EmptySync_KeepsTheStoredKeys() => DispatcherTestThread.Run(() =>
    {
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { "id:s2", "sha:ABCD" };

        SlideIdentity.CarryHidden(pdf, new List<MediaGroupItem.GroupItem>(), new List<string?>(), Array.Empty<string>());

        CollectionAssert.AreEqual(new[] { "id:s2", "sha:ABCD" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_MixedStoredSchemes_DropsOnlyTheGoneKeysOfTheNewScheme() => DispatcherTestThread.Run(() =>
    {
        var files = new[] { Png("a.png", "a"), Png("b.png", "b") };
        var pdf = NewPdf();
        // id:s2 matches, id:gone's scheme is present and found nothing (really gone), sha:OLD can't be told
        pdf.HiddenSlideKeys = new List<string> { "id:gone", "sha:OLD", "id:s2" };

        var items = ItemsOver(files);
        SlideIdentity.CarryHidden(pdf, items, new string?[] { "id:s1", "id:s2" }, files);

        CollectionAssert.AreEqual(new[] { false, true }, Hidden(items));
        CollectionAssert.AreEqual(new[] { "sha:OLD", "id:s2" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PdfApplySlidesFromDirectory_EmptyDirectory_KeepsHiddenSlideKeys() => DispatcherTestThread.Run(() =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(_tempDir, "empty")).FullName;
        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { "sha:ABCD", "sha:EF01" };

        pdf.ApplySlidesFromDirectory(dir);

        Assert.AreEqual(0, pdf.Slides.Count);
        CollectionAssert.AreEqual(new[] { "sha:ABCD", "sha:EF01" }, pdf.HiddenSlideKeys);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CarryHidden_EmptyList_TouchesNothing() => DispatcherTestThread.Run(() =>
    {
        var files = new[] { Png("a.png", "a"), Png("b.png", "b") };
        var pdf = NewPdf();
        var before = pdf.HiddenSlideKeys;
        var items = ItemsOver(files);
        // the items were already hidden by something else: an empty stored list must not change them
        ((MediaGroupItem.MediaItem)items[0]).IsHidden = true;

        var raised = 0;
        pdf.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MediaGroupItem.HiddenSlideKeys)) raised++;
        };
        SlideIdentity.CarryHidden(pdf, items, SlideIdentity.KeysFor(files, null), files);

        CollectionAssert.AreEqual(new[] { true, false }, Hidden(items));
        Assert.AreSame(before, pdf.HiddenSlideKeys, "the list is not even reassigned");
        Assert.AreEqual(0, raised);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PdfApplySlidesFromDirectory_KeepsHiddenPages() => DispatcherTestThread.Run(() =>
    {
        var old = Directory.CreateDirectory(Path.Combine(_tempDir, "old")).FullName;
        var pageB = Png("2.png", "page B", old);

        var dir = Directory.CreateDirectory(Path.Combine(_tempDir, "new")).FullName;
        Png("1.png", "page C", dir);
        Png("2.png", "page B", dir);
        Png("3.png", "page A", dir);

        var pdf = NewPdf();
        pdf.HiddenSlideKeys = new List<string> { Sha(pageB) };
        pdf.ApplySlidesFromDirectory(dir);

        Assert.AreEqual(3, pdf.Slides.Count);
        CollectionAssert.AreEqual(new[] { false, true, false }, pdf.Slides.Select(s => s.IsHidden).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PdfGroupSavedAndReloaded_ThenSynced_StillHidden() => DispatcherTestThread.Run(() =>
    {
        var old = Directory.CreateDirectory(Path.Combine(_tempDir, "old")).FullName;
        var pageB = Png("2.png", "page B", old);

        var playlist = new PlaylistInstance();
        var pdf = new PDFSlidesGroupItemInstance(playlist) { Title = "Pdf", SourcePresentationFile = @"C:\a.pdf" };
        pdf.HiddenSlideKeys = new List<string> { Sha(pageB) };
        playlist.Items.Add(pdf);

        var xml = Path.Combine(_tempDir, "playlist.xml");
        HandsLiftedDocXmlSerializer.SerializePlaylist(playlist, xml);
        var plain = (MediaGroupItem)HandsLiftedDocXmlSerializer.DeserializePlaylist(xml).Items.Single();
        var loaded = (PDFSlidesGroupItemInstance)ItemInstanceFactory.ToItemInstance(plain, new PlaylistInstance());
        Assert.AreEqual(0, loaded.Items.Count, "nothing but the key is saved for a PDF group");

        var dir = Directory.CreateDirectory(Path.Combine(_tempDir, "new")).FullName;
        Png("1.png", "page A", dir);
        Png("2.png", "page B", dir);
        Png("3.png", "page C", dir);
        loaded.ApplySlidesFromDirectory(dir);

        CollectionAssert.AreEqual(new[] { false, true, false }, loaded.Slides.Select(s => s.IsHidden).ToArray());
        return Task.CompletedTask;
    });
}

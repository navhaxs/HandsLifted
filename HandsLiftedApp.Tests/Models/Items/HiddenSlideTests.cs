using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Items;

[TestClass]
public class HiddenSlideTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "HiddenSlideTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
    }

    [TestCleanup]
    public void Teardown()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private static MediaGroupItem.MediaItem Img(string name) =>
        new() { SourceMediaFilePath = name };

    [TestMethod]
    public void HiddenFlagAndSlideKey_RoundTripThroughPlaylistXml()
    {
        var playlist = new PlaylistInstance();
        var group = new MediaGroupItemInstance(playlist) { Title = "Photos" };
        group.Items.Add(Img("a.png"));
        group.Items.Add(Img("b.png"));
        group.Items.Add(Img("c.png"));
        var second = (MediaGroupItem.MediaItem)group.Items[1];
        second.IsHidden = true;
        second.SlideKey = "sha:AB";
        playlist.Items.Add(group);

        var path = Path.Combine(_tempDir, "hidden.xml");
        HandsLiftedDocXmlSerializer.SerializePlaylist(playlist, path);
        var deserialized = HandsLiftedDocXmlSerializer.DeserializePlaylist(path);

        var items = ((MediaGroupItem)deserialized.Items.Single()).Items;
        Assert.AreEqual(3, items.Count);
        var i0 = (MediaGroupItem.MediaItem)items[0];
        var i1 = (MediaGroupItem.MediaItem)items[1];
        var i2 = (MediaGroupItem.MediaItem)items[2];
        Assert.IsFalse(i0.IsHidden);
        Assert.IsTrue(i1.IsHidden);
        Assert.AreEqual("sha:AB", i1.SlideKey);
        Assert.IsFalse(i2.IsHidden);
        Assert.IsNull(i0.SlideKey);
        Assert.IsNull(i2.SlideKey);
    }

    [TestMethod]
    public void OnlineVideoItem_HiddenFlagRoundTripsThroughPlaylistXml()
    {
        var playlist = new PlaylistInstance();
        var video = new OnlineVideoItemInstance(playlist) { Title = "Clip", SourceVideoUrl = "https://example.com/v" };
        video.Items.Add(Img("a.mp4"));
        video.Items.Add(Img("b.mp4"));
        ((MediaGroupItem.MediaItem)video.Items[1]).IsHidden = true;
        playlist.Items.Add(video);

        var path = Path.Combine(_tempDir, "online-hidden.xml");
        HandsLiftedDocXmlSerializer.SerializePlaylist(playlist, path);
        var deserialized = HandsLiftedDocXmlSerializer.DeserializePlaylist(path);

        // the plain deserialized item must keep the flag, and so must the runtime instance the loader builds
        var plain = (MediaGroupItem)deserialized.Items.Single();
        Assert.IsTrue(((MediaGroupItem.MediaItem)plain.Items[1]).IsHidden);

        var loaded = (OnlineVideoItemInstance)ItemInstanceFactory.ToItemInstance(plain, playlist);
        Assert.AreEqual(2, loaded.Items.Count);
        Assert.IsFalse(((MediaGroupItem.MediaItem)loaded.Items[0]).IsHidden);
        Assert.IsTrue(((MediaGroupItem.MediaItem)loaded.Items[1]).IsHidden);
    }

    [TestMethod]
    public void MediaGroupItem_LoaderKeepsIsHidden()
    {
        var plain = new MediaGroupItem { Title = "Photos" };
        plain.Items.Add(Img("a.png"));
        plain.Items.Add(Img("b.png"));
        ((MediaGroupItem.MediaItem)plain.Items[1]).IsHidden = true;

        var loaded = (MediaGroupItemInstance)ItemInstanceFactory.ToItemInstance(plain, new PlaylistInstance());

        Assert.IsFalse(((MediaGroupItem.MediaItem)loaded.Items[0]).IsHidden);
        Assert.IsTrue(((MediaGroupItem.MediaItem)loaded.Items[1]).IsHidden);
    }

    [TestMethod]
    public void VisibleItem_WritesNoIsHiddenOrSlideKeyAttribute()
    {
        var playlist = new PlaylistInstance();
        var group = new MediaGroupItemInstance(playlist) { Title = "Photos" };
        group.Items.Add(Img("a.png"));
        group.Items.Add(Img("b.png"));
        playlist.Items.Add(group);

        var path = Path.Combine(_tempDir, "visible.xml");
        HandsLiftedDocXmlSerializer.SerializePlaylist(playlist, path);

        var xml = File.ReadAllText(path);
        Assert.IsFalse(xml.Contains("IsHidden"), xml);
        Assert.IsFalse(xml.Contains("SlideKey"), xml);
    }

    [TestMethod]
    public Task GenerateSlides_MirrorsIsHiddenOntoSlides() => DispatcherTestThread.Run(() =>
    {
        var group = new MediaGroupItemInstance(new PlaylistInstance());
        group.Items.Add(Img("a.png"));
        group.Items.Add(Img("b.png"));
        ((MediaGroupItem.MediaItem)group.Items[1]).IsHidden = true;

        group.GenerateSlides();

        Assert.AreEqual(2, group.Slides.Count);
        Assert.IsFalse(group.Slides[0].IsHidden);
        Assert.IsTrue(group.Slides[1].IsHidden);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task GenerateSlides_ReusedSlideInstanceFollowsLaterToggle() => DispatcherTestThread.Run(() =>
    {
        var group = new MediaGroupItemInstance(new PlaylistInstance());
        group.Items.Add(Img("a.png"));
        group.Items.Add(Img("b.png"));
        ((MediaGroupItem.MediaItem)group.Items[1]).IsHidden = true;
        group.GenerateSlides();
        var before = group.Slides[1];
        Assert.IsTrue(before.IsHidden);

        ((MediaGroupItem.MediaItem)group.Items[1]).IsHidden = false;
        group.GenerateSlides();

        Assert.AreSame(before, group.Slides[1]);
        Assert.IsFalse(group.Slides[1].IsHidden);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PdfGroup_GenerateSlides_MirrorsIsHidden() => DispatcherTestThread.Run(() =>
    {
        var group = new PDFSlidesGroupItemInstance(new PlaylistInstance());
        group.Items.Add(Img("a.png"));
        group.Items.Add(Img("b.png"));
        ((MediaGroupItem.MediaItem)group.Items[1]).IsHidden = true;

        group.GenerateSlides();

        Assert.AreEqual(2, group.Slides.Count);
        Assert.IsFalse(group.Slides[0].IsHidden);
        Assert.IsTrue(group.Slides[1].IsHidden);

        ((MediaGroupItem.MediaItem)group.Items[1]).IsHidden = false;
        group.GenerateSlides();
        Assert.IsFalse(group.Slides[1].IsHidden);
        return Task.CompletedTask;
    });
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Core.Media;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests;

[TestClass]
public class ServerMediaStoreTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";
    private string _dir = "";

    [TestInitialize]
    public void Setup() => _dir = Path.Combine(Path.GetTempPath(), "server-media-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        foreach (var f in _extra.Where(Directory.Exists)) Directory.Delete(f, true);
        _extra.Clear();
    }

    private readonly List<string> _extra = new();

    private static byte[] Bytes(int n, byte fill = 7) => Enumerable.Repeat(fill, n).ToArray();
    private static string Md5(byte[] b) => Convert.ToHexString(MD5.HashData(b)).ToLowerInvariant();

    private static MediaRef Ref(byte[] bytes, string name = "bg.png", string id = Id) =>
        new(MediaKind.Server, name, Md5(bytes), ServerFileId: id);

    private sealed class Fake(byte[] content)
    {
        public int Calls;
        public ServerMediaStore.Downloader Download => async (id, destination, progress, ct) =>
        {
            Calls++;
            await destination.WriteAsync(content, ct);
            progress?.Report(1);
        };
    }

    [TestMethod]
    public async Task A_missing_file_is_downloaded_into_the_cache_with_its_extension_and_then_not_again()
    {
        var bytes = Bytes(5000);
        var fake = new Fake(bytes);
        var store = new ServerMediaStore(_dir, () => fake.Download);
        var media = Ref(bytes);

        Assert.IsFalse(store.IsAvailableLocally(media));
        Assert.IsNull(store.TryGetLocalPath(media));
        Assert.AreEqual(MediaStatus.Missing, await store.CheckAsync(media));

        await store.EnsureLocalAsync(media);
        await store.EnsureLocalAsync(media);

        Assert.AreEqual(1, fake.Calls);
        var path = store.TryGetLocalPath(media)!;
        Assert.AreEqual(Path.Combine(Path.GetFullPath(_dir), Id + ".png"), path);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(media, verifyChecksum: true));
        Assert.IsFalse(File.Exists(path + ".part"));
        await using var opened = (await store.OpenAsync(media))!;
        Assert.AreEqual(bytes.Length, opened.Length);
    }

    [TestMethod]
    public async Task A_download_that_does_not_match_the_checksum_is_refused_and_leaves_nothing_behind()
    {
        var store = new ServerMediaStore(_dir, () => new Fake(Bytes(100, 1)).Download);
        var media = Ref(Bytes(100, 2)); // the ref says other content

        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => store.EnsureLocalAsync(media));

        Assert.IsFalse(store.IsAvailableLocally(media));
        Assert.AreEqual(0, Directory.GetFiles(_dir).Count(f => !f.EndsWith("index.json")), "no damaged or half-written file stays");
    }

    [TestMethod]
    public async Task Without_a_signed_in_portal_a_missing_file_cannot_be_fetched_but_a_cached_one_still_works()
    {
        var bytes = Bytes(50);
        Fake? fake = new(bytes);
        var store = new ServerMediaStore(_dir, () => fake?.Download);
        var media = Ref(bytes);
        await store.EnsureLocalAsync(media);

        fake = null; // signed out / offline
        await store.EnsureLocalAsync(media); // cached: no network needed
        Assert.IsTrue(store.IsAvailableLocally(media));
        await Assert.ThrowsExceptionAsync<FileNotFoundException>(() => store.EnsureLocalAsync(Ref(bytes, "other.png", "22222222-2222-2222-2222-222222222222")));
    }

    [TestMethod]
    public async Task A_portal_error_is_reported_as_a_file_that_could_not_be_fetched()
    {
        var store = new ServerMediaStore(_dir, () => (_, _, _, _) => throw new PortalException("That file is no longer on the portal."));

        var ex = await Assert.ThrowsExceptionAsync<FileNotFoundException>(() => store.EnsureLocalAsync(Ref(Bytes(10))));

        StringAssert.Contains(ex.Message, "no longer on the portal");
    }

    [TestMethod]
    public async Task Check_detects_a_changed_file()
    {
        var bytes = Bytes(64);
        var store = new ServerMediaStore(_dir, () => new Fake(bytes).Download);
        var media = Ref(bytes);
        await store.EnsureLocalAsync(media);

        File.WriteAllBytes(store.TryGetLocalPath(media)!, Bytes(64, 9));

        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(media), "without a checksum request only presence counts");
        Assert.AreEqual(MediaStatus.ChecksumMismatch, await store.CheckAsync(media, verifyChecksum: true));
    }

    [TestMethod]
    public async Task Ids_that_are_not_guids_and_other_kinds_are_not_this_stores_business()
    {
        var store = new ServerMediaStore(_dir, () => new Fake(Bytes(5)).Download);
        var traversal = new MediaRef(MediaKind.Server, "x.png", ServerFileId: @"..\..\evil");

        Assert.IsNull(store.CachePathOf(traversal));
        Assert.IsNull(store.CachePathOf(new MediaRef(MediaKind.Local, "C:\\a.png")));
        Assert.IsNull(store.CachePathOf(new MediaRef(MediaKind.Drive, "a.png", DriveRelativePath: "a.png")));
        await Assert.ThrowsExceptionAsync<FileNotFoundException>(() => store.EnsureLocalAsync(traversal));
    }

    [TestMethod]
    public async Task A_name_with_an_odd_extension_still_lands_inside_the_cache()
    {
        var bytes = Bytes(20);
        var store = new ServerMediaStore(_dir, () => new Fake(bytes).Download);
        var media = Ref(bytes, name: @"..\..\x.p/ng", id: Id);
        await store.EnsureLocalAsync(media);
        Assert.AreEqual(Path.GetFullPath(_dir), Path.GetDirectoryName(store.TryGetLocalPath(media)));
    }

    [TestMethod]
    public async Task Prefetch_fetches_only_what_is_missing_reports_failures_and_carries_on()
    {
        var a = Bytes(10, 1);
        var b = Bytes(10, 2);
        var bad = Ref(Bytes(10, 3), "gone.png", "33333333-3333-3333-3333-333333333333");
        var content = new Dictionary<string, byte[]> { [Id] = a, ["22222222-2222-2222-2222-222222222222"] = b };
        var store = new ServerMediaStore(_dir, () => async (id, dest, _, ct) =>
        {
            if (!content.TryGetValue(id, out var data)) throw new PortalException("That file is no longer on the portal.");
            await dest.WriteAsync(data, ct);
        });
        var refA = Ref(a);
        var refB = Ref(b, "b.jpg", "22222222-2222-2222-2222-222222222222");
        await store.EnsureLocalAsync(refA);

        var result = await store.PrefetchAsync([refA, refB, bad, refB]);

        Assert.AreEqual(1, result.Downloaded);
        Assert.AreEqual(1, result.AlreadyHere);
        Assert.AreEqual(1, result.Failed.Count);
        StringAssert.Contains(result.Failed[0], "gone.png");
        Assert.IsTrue(store.IsAvailableLocally(refB));
    }

    [TestMethod]
    public async Task The_path_map_round_trips_a_ref_exactly_even_in_a_new_store_over_the_same_folder()
    {
        var bytes = Bytes(30);
        var media = Ref(bytes, "Sunrise Background.JPG");
        var store = new ServerMediaStore(_dir, () => new Fake(bytes).Download);
        var map = store.CreatePathMap();

        var path = map.ToPath(media)!;
        Assert.AreEqual(store.CachePathOf(media), path);
        Assert.AreEqual(media, map.ToRef(path), "the theme hashes the same as when it was applied");

        var reopened = new ServerMediaStore(_dir, () => null).CreatePathMap();
        Assert.AreEqual(media, reopened.ToRef(path), "the index survives a restart");
    }

    [TestMethod]
    public void Other_paths_stay_local_refs_and_other_refs_keep_their_name()
    {
        var map = new ServerMediaStore(_dir, () => null).CreatePathMap();

        Assert.AreEqual(new MediaRef(MediaKind.Local, @"C:\Media\a.png"), map.ToRef(@"C:\Media\a.png"));
        Assert.AreEqual(new MediaRef(MediaKind.Local, "Media/Images/a.png"), map.ToRef("Media/Images/a.png"));
        var unknownInCache = Path.Combine(Path.GetFullPath(_dir), "44444444-4444-4444-4444-444444444444.png");
        Assert.AreEqual(MediaKind.Local, map.ToRef(unknownInCache).Kind, "a cache file the index does not know cannot be turned back into a ref");
        Assert.AreEqual("a.png", map.ToPath(new MediaRef(MediaKind.Local, "a.png")));
    }

    [TestMethod]
    public async Task Two_callers_asking_for_the_same_file_download_it_once()
    {
        var bytes = Bytes(2000);
        var calls = 0;
        var store = new ServerMediaStore(_dir, () => async (_, dest, _, ct) =>
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(50, ct);
            await dest.WriteAsync(bytes, ct);
        });
        var media = Ref(bytes);

        await Task.WhenAll(store.EnsureLocalAsync(media), store.EnsureLocalAsync(media), store.EnsureLocalAsync(media));

        Assert.AreEqual(1, calls);
    }

    // ---- local overrides ----

    private string WriteElsewhere(byte[] bytes, string name = "mine.png")
    {
        var folder = Path.Combine(Path.GetTempPath(), "server-media-local-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        _extra.Add(folder);
        return path;
    }

    [TestMethod]
    public async Task A_local_override_wins_over_the_cache_and_needs_no_network()
    {
        var bytes = Bytes(300);
        var store = new ServerMediaStore(_dir, () => null); // signed out
        var media = Ref(bytes);
        var local = WriteElsewhere(bytes);

        Assert.AreEqual(MediaStatus.Ok, await store.CheckFileAsync(media, local));
        store.SetOverride(media, local);

        Assert.AreEqual(local, store.TryGetLocalPath(media));
        await store.EnsureLocalAsync(media); // would throw without a network if it tried to download
        Assert.AreEqual(local, store.CreatePathMap().ToPath(media));
    }

    [TestMethod]
    public void The_override_path_maps_back_to_the_same_server_ref_and_survives_a_new_store()
    {
        var bytes = Bytes(40);
        var media = Ref(bytes);
        var local = WriteElsewhere(bytes);
        new ServerMediaStore(_dir, () => null).SetOverride(media, local);

        var again = new ServerMediaStore(_dir, () => null);
        var back = again.CreatePathMap().ToRef(local);

        Assert.AreEqual(MediaKind.Server, back.Kind);
        Assert.AreEqual(Id, back.ServerFileId);
        Assert.AreEqual(media.Md5, back.Md5);
        Assert.AreEqual(local, again.OverridePathOf(media));
    }

    [TestMethod]
    public async Task When_the_override_file_disappears_the_downloaded_copy_is_used_again()
    {
        var bytes = Bytes(64);
        var fake = new Fake(bytes);
        var store = new ServerMediaStore(_dir, () => fake.Download);
        var media = Ref(bytes);
        var local = WriteElsewhere(bytes);
        store.SetOverride(media, local);
        Assert.AreEqual(MediaSource.LocalOverride, store.Known().Single().Source);

        File.Delete(local);

        Assert.AreEqual(MediaSource.OverrideMissing, store.Known().Single().Source);
        await store.EnsureLocalAsync(media);
        Assert.AreEqual(1, fake.Calls);
        Assert.AreEqual(Path.Combine(Path.GetFullPath(_dir), Id + ".png"), store.TryGetLocalPath(media));
    }

    [TestMethod]
    public void An_override_is_refused_for_a_relative_path_a_missing_file_a_cache_file_and_a_non_server_ref()
    {
        var bytes = Bytes(10);
        var store = new ServerMediaStore(_dir, () => null);
        var media = Ref(bytes);
        var local = WriteElsewhere(bytes);

        Assert.ThrowsException<ArgumentException>(() => store.SetOverride(media, "relative.png"));
        Assert.ThrowsException<FileNotFoundException>(() => store.SetOverride(media, local + ".gone"));
        Directory.CreateDirectory(_dir);
        var inCache = Path.Combine(_dir, "x.png");
        File.WriteAllBytes(inCache, bytes);
        Assert.ThrowsException<ArgumentException>(() => store.SetOverride(media, inCache));
        Assert.ThrowsException<ArgumentException>(() => store.SetOverride(new MediaRef(MediaKind.Local, "a.png"), local));
        Assert.ThrowsException<ArgumentException>(() => store.SetOverride(media with { ServerFileId = "not-a-guid" }, local));
        Assert.IsNull(store.OverridePathOf(media));
    }

    [TestMethod]
    public async Task A_file_with_other_content_is_reported_as_a_mismatch_and_a_missing_one_as_missing()
    {
        var store = new ServerMediaStore(_dir, () => null);
        var media = Ref(Bytes(20, 1));

        Assert.AreEqual(MediaStatus.ChecksumMismatch, await store.CheckFileAsync(media, WriteElsewhere(Bytes(20, 2))));
        Assert.AreEqual(MediaStatus.Missing, await store.CheckFileAsync(media, Path.Combine(_dir, "nothing.png")));
        Assert.AreEqual(MediaStatus.Ok, await store.CheckFileAsync(media with { Md5 = null }, WriteElsewhere(Bytes(20, 2))));
    }

    [TestMethod]
    public void Clearing_an_override_goes_back_to_the_cache_and_known_lists_every_state()
    {
        var store = new ServerMediaStore(_dir, () => null);
        var a = Ref(Bytes(5), "a.png", "11111111-1111-1111-1111-111111111111");
        var b = Ref(Bytes(6), "b.png", "22222222-2222-2222-2222-222222222222");
        store.CreatePathMap().ToPath(a);
        store.CreatePathMap().ToPath(b); // remembered, not downloaded
        var local = WriteElsewhere(Bytes(6));
        store.SetOverride(b, local);

        var known = store.Known();
        Assert.AreEqual(MediaSource.NotDownloaded, known[0].Source);
        Assert.AreEqual(MediaSource.LocalOverride, known[1].Source);

        Assert.IsTrue(store.ClearOverride(b));
        Assert.IsFalse(store.ClearOverride(b));
        Assert.IsNull(store.TryGetLocalPath(b));
        Assert.AreEqual(MediaSource.NotDownloaded, store.Known()[1].Source);
    }
}

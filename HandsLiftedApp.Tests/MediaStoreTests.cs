using System.Security.Cryptography;
using HandsLiftedApp.Core.Media;
using HandsLiftedApp.Portal;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests;

[TestClass]
public class MediaStoreTests
{
    private string _root = "";

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), "media-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_root, true); } catch { /* best effort */ }
    }

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Md5Of(string path) => Convert.ToHexString(MD5.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    // ---- LocalDiskMediaStore

    [TestMethod]
    public async Task Local_resolves_library_relative_absolute_and_playlist_relative_paths()
    {
        var lib = Path.Combine(_root, "lib");
        var playlist = Path.Combine(_root, "playlist");
        var inLib = Write("lib/Media/a.mp4", "a");
        var inPlaylist = Write("playlist/b.png", "b");
        var store = new LocalDiskMediaStore(() => lib, () => playlist);

        Assert.AreEqual(inLib, store.TryGetLocalPath(new MediaRef(MediaKind.Local, "Media/a.mp4")));
        Assert.AreEqual(inPlaylist, store.TryGetLocalPath(new MediaRef(MediaKind.Local, "b.png")));
        Assert.AreEqual(inLib, store.TryGetLocalPath(new MediaRef(MediaKind.Local, inLib)));
        Assert.IsTrue(store.IsAvailableLocally(new MediaRef(MediaKind.Local, "Media/a.mp4")));

        await using var stream = (await store.OpenAsync(new MediaRef(MediaKind.Local, "Media/a.mp4")))!;
        Assert.AreEqual(1, stream.Length);
    }

    [TestMethod]
    public async Task Local_missing_file_is_reported_not_thrown_by_check_but_throws_on_ensure()
    {
        var store = new LocalDiskMediaStore(() => _root);
        var gone = new MediaRef(MediaKind.Local, "Media/nope.mp4");

        Assert.IsFalse(store.IsAvailableLocally(gone));
        Assert.IsNull(store.TryGetLocalPath(gone));
        Assert.IsNull(await store.OpenAsync(gone));
        Assert.AreEqual(MediaStatus.Missing, await store.CheckAsync(gone));
        await Assert.ThrowsExceptionAsync<FileNotFoundException>(() => store.EnsureLocalAsync(gone));
    }

    [TestMethod]
    public async Task Local_ignores_drive_refs_and_does_not_treat_avares_as_a_file()
    {
        var store = new LocalDiskMediaStore(() => _root);
        Assert.IsNull(store.TryGetLocalPath(new MediaRef(MediaKind.Drive, "x", DriveRelativePath: "x.mp4")));
        Assert.IsNull(store.TryGetLocalPath(new MediaRef(MediaKind.Local, "avares://HandsLiftedApp.Core/Assets/logo.png")));
        Assert.AreEqual(MediaStatus.Missing, await store.CheckAsync(new MediaRef(MediaKind.Drive, "x", DriveRelativePath: "x.mp4")));
    }

    // ---- DriveMountMediaStore

    [TestMethod]
    public async Task Drive_resolves_relative_path_under_the_mount_and_checks_md5()
    {
        var file = Write("Church/Motion/loop.mp4", "video bytes");
        var store = new DriveMountMediaStore(() => _root);
        var good = new MediaRef(MediaKind.Drive, "loop.mp4", Md5: Md5Of(file).ToUpperInvariant(), DriveRelativePath: "Church/Motion/loop.mp4");

        Assert.AreEqual(file, store.TryGetLocalPath(good));
        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(good));
        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(good, verifyChecksum: true));

        var changed = good with { Md5 = "00000000000000000000000000000000" };
        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(changed), "checksum is only read when asked");
        Assert.AreEqual(MediaStatus.ChecksumMismatch, await store.CheckAsync(changed, verifyChecksum: true));

        var noMd5 = good with { Md5 = null };
        Assert.AreEqual(MediaStatus.Ok, await store.CheckAsync(noMd5, verifyChecksum: true));
    }

    [TestMethod]
    public async Task Drive_missing_file_and_unconfigured_mount_are_missing()
    {
        var media = new MediaRef(MediaKind.Drive, "a", DriveRelativePath: "nope/a.mp4");
        Assert.AreEqual(MediaStatus.Missing, await new DriveMountMediaStore(() => _root).CheckAsync(media));
        Assert.AreEqual(MediaStatus.Missing, await new DriveMountMediaStore(() => null).CheckAsync(media));
        Assert.AreEqual(MediaStatus.Missing, await new DriveMountMediaStore(() => "relative").CheckAsync(media));
        Assert.AreEqual(MediaStatus.Missing, await new DriveMountMediaStore(() => _root).CheckAsync(media with { DriveRelativePath = null }));
    }

    [TestMethod]
    public void Drive_refuses_paths_that_escape_the_mount()
    {
        var outside = Write("outside/secret.txt", "s");
        var mount = Path.Combine(_root, "mount");
        Directory.CreateDirectory(mount);
        var store = new DriveMountMediaStore(() => mount);

        Assert.IsNull(store.TryGetLocalPath(new MediaRef(MediaKind.Drive, "s", DriveRelativePath: "../outside/secret.txt")));
        Assert.IsNull(store.TryGetLocalPath(new MediaRef(MediaKind.Drive, "s", DriveRelativePath: outside)));
    }

    [TestMethod]
    public void Drive_path_map_round_trips_paths_under_the_mount_and_keeps_others_local()
    {
        var map = DriveMountMediaStore.CreatePathMap(() => _root);
        var under = Path.Combine(_root, "Church", "Motion", "loop.mp4");

        var driveRef = map.ToRef(under);
        Assert.AreEqual(MediaKind.Drive, driveRef.Kind);
        Assert.AreEqual("Church/Motion/loop.mp4", driveRef.DriveRelativePath);
        Assert.AreEqual("loop.mp4", driveRef.Name);
        Assert.AreEqual(under, map.ToPath(driveRef));

        var elsewhere = map.ToRef("Media/Images/bg.png");
        Assert.AreEqual(new MediaRef(MediaKind.Local, "Media/Images/bg.png"), elsewhere);
        Assert.AreEqual("Media/Images/bg.png", map.ToPath(elsewhere));
    }
}

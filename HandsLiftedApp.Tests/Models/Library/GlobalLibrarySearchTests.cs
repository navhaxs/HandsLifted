using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Lib = HandsLiftedApp.Core.Models.Library.Library;

namespace HandsLiftedApp.Tests.Models.Library
{
    [TestClass]
    public class GlobalLibrarySearchTests
    {
        private string _root = "";
        private int _scans;

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "GlobalSearchTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        private string Folder(params string[] parts)
        {
            var dir = Path.Combine(new[] { _root }.Concat(parts).ToArray());
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string Touch(string dir, string name)
        {
            var path = Path.Combine(dir, name);
            File.WriteAllText(path, "x");
            return path;
        }

        private static Lib Media(string label, string dir, bool isHome = false) =>
            new(new LibraryConfig.LibraryDefinition { Label = label, Directory = dir }) { IsHome = isHome };

        private GlobalLibrarySearch Service(Func<IReadOnlyList<Lib>> libraries) =>
            new(libraries, (root, excluded) =>
            {
                Interlocked.Increment(ref _scans);
                return MediaFileScanner.Scan(root, excluded);
            });

        private GlobalLibrarySearch Service(params Lib[] libraries) => Service(() => libraries);

        private static List<string> Titles(IEnumerable<GlobalSearchResult> results) => results.Select(r => r.Title).ToList();

        [TestMethod]
        public async Task Search_FindsMediaAtAnyDepth()
        {
            Touch(Folder("sermons", "a", "b"), "confession.jpg");
            var search = Service(Media("Sermons", Folder("sermons")));

            await search.RefreshAsync();
            var result = search.Search("confession").Single();

            Assert.AreEqual("Sermons > a > b", result.Location);
            Assert.AreEqual(GlobalResultKind.Image, result.Kind);
        }

        [TestMethod]
        public void Constructor_AndEmptyTerm_DoNotScan()
        {
            Touch(Folder("m"), "a.jpg");
            var search = Service(Media("M", Folder("m")));

            var results = search.Search("  ");

            Assert.AreEqual(0, results.Count);
            Assert.AreEqual(0, _scans);
            Assert.IsFalse(search.IsCurrent);
        }

        [TestMethod]
        public async Task Search_UsesCache_UntilRefreshed()
        {
            var dir = Folder("m");
            var search = Service(Media("M", dir));
            await search.RefreshAsync();

            Touch(dir, "late.jpg");
            Assert.AreEqual(0, search.Search("late").Count);

            await search.RefreshAsync();
            Assert.AreEqual(1, search.Search("late").Count);
        }

        [TestMethod]
        public async Task Scan_SkipsHiddenAndPasted_AndUnsupported()
        {
            Touch(Folder("home", "Media", "Pasted"), "x.png");
            Touch(Folder("home", "Media", "Images"), "x2.png");
            var hiddenFolder = Folder("home", "secret");
            Touch(hiddenFolder, "x3.png");
            new DirectoryInfo(hiddenFolder).Attributes |= FileAttributes.Hidden;
            File.SetAttributes(Touch(Folder("home"), "x4.png"), FileAttributes.Hidden);
            Touch(Folder("home"), "x.txt");
            var search = Service(Media("Home", Folder("home"), isHome: true));

            await search.RefreshAsync();

            CollectionAssert.AreEqual(new[] { "x2.png" }, Titles(search.Search("x")));
        }

        [TestMethod]
        public async Task SamePathInTwoLibraries_ListedOnce_UnderSpecificLibrary()
        {
            Touch(Folder("home", "talks"), "a.jpg");
            var search = Service(
                Media("Home", Folder("home"), isHome: true),
                Media("Talks", Folder("home", "talks")));

            await search.RefreshAsync();
            var result = search.Search("a.jpg").Single();

            Assert.AreEqual("Talks", result.Location);
        }

        [TestMethod]
        public async Task AllWordsRequired_AnyOrder_AnyCase()
        {
            Touch(Folder("m"), "Confession of Sin.jpg");
            Touch(Folder("m"), "Confession.jpg");
            var search = Service(Media("M", Folder("m")));
            await search.RefreshAsync();

            CollectionAssert.AreEqual(new[] { "Confession of Sin.jpg" },
                Titles(search.Search("  Sin   CONFESSION ")));
        }

        [TestMethod]
        public Task TitleMatchesComeFirst_ThenByTitle() => DispatcherTestThread.Run(async () =>
        {
            var songs = Folder("songs");
            var song = new SongItem
            {
                Title = "Zed",
                Stanzas = new TrulyObservableCollection<SongStanza>
                {
                    new SongStanza(Guid.NewGuid(), "Verse 1", "grace")
                }
            };
            using (var stream = new FileStream(Path.Combine(songs, "Zed.xml"), FileMode.Create))
                new System.Xml.Serialization.XmlSerializer(typeof(SongItem)).Serialize(stream, song);

            Touch(Folder("m"), "grace10.jpg");
            Touch(Folder("m"), "grace2.jpg");

            var songLibrary = new SongLibrary(
                new LibraryConfig.LibraryDefinition { Label = "Songs", Directory = songs, Type = LibraryType.Song },
                new FileSystemSongLibrarySource(songs));
            for (var i = 0; i < 100 && !songLibrary.IsIndexReady; i++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            var search = Service(songLibrary, Media("M", Folder("m")));
            await search.RefreshAsync();

            var results = search.Search("grace");
            CollectionAssert.AreEqual(new[] { "grace2.jpg", "grace10.jpg", "Zed" }, Titles(results));
            Assert.AreEqual(GlobalResultKind.Song, results[2].Kind);
            Assert.AreEqual("Songs", results[2].Location);
        });

        [TestMethod]
        public Task SlideBlocks_MatchByTitle() => DispatcherTestThread.Run(() =>
        {
            var library = new SlideBlockLibrary(new LibraryConfig.LibraryDefinition
            {
                Label = "Blocks", Directory = Folder("blocks"), Type = LibraryType.SlideBlock
            });
            library.CreateFile(new SlideBlockItem { Title = "Confession" });
            var search = Service(library);

            var result = search.Search("confess").Single();

            Assert.AreEqual(GlobalResultKind.SlideBlock, result.Kind);
            Assert.AreEqual("Confession", result.Title);
            return Task.CompletedTask;
        });

        [TestMethod]
        public async Task MissingFolder_OtherResultsStillShow()
        {
            Touch(Folder("m"), "a.jpg");
            var search = Service(Media("Gone", Path.Combine(_root, "nope")), Media("M", Folder("m")));

            await search.RefreshAsync();

            Assert.AreEqual(1, search.Search("a.jpg").Count);
        }

        [TestMethod]
        public async Task SlowFolder_DoesNotHoldBackTheOthers()
        {
            Touch(Folder("slow"), "slow.jpg");
            Touch(Folder("fast"), "fast.jpg");
            using var release = new ManualResetEventSlim();
            var libraries = new[] { Media("Slow", Folder("slow")), Media("Fast", Folder("fast")) };
            var search = new GlobalLibrarySearch(() => libraries, (root, excluded) =>
            {
                if (root.EndsWith("slow")) release.Wait(TimeSpan.FromSeconds(10));
                return MediaFileScanner.Scan(root, excluded);
            });

            var refresh = search.RefreshAsync();
            for (var i = 0; i < 300 && search.Search("jpg").Count == 0; i++) await Task.Delay(10);

            CollectionAssert.AreEqual(new[] { "fast.jpg" }, Titles(search.Search("jpg")));
            Assert.IsTrue(search.IsScanning);
            release.Set();
            await refresh;
            CollectionAssert.AreEqual(new[] { "fast.jpg", "slow.jpg" }, Titles(search.Search("jpg")));
        }

        [TestMethod]
        public async Task FilesThatCannotBeAdded_AreNotListed()
        {
            Touch(Folder("m"), "deck.odp");
            var search = Service(Media("M", Folder("m")));
            await search.RefreshAsync();

            Assert.AreEqual(0, search.Search("deck").Count);
        }

        [TestMethod]
        public void ObserveChanges_FollowsAReplacedLibrarySet()
        {
            IReadOnlyList<Lib> libraries = new[] { Media("Old", Folder("old")) };
            var replaced = new System.Reactive.Subjects.Subject<System.Reactive.Unit>();
            var search = new GlobalLibrarySearch(() => libraries, librariesReplaced: replaced);
            var signals = 0;
            using var subscription = search.ObserveChanges().Subscribe(_ => signals++);

            var fresh = Media("New", Folder("new"));
            libraries = new[] { fresh };
            replaced.OnNext(System.Reactive.Unit.Default);
            signals = 0;
            fresh.Items.Add(new LibraryItem { FullFilePath = Path.Combine(_root, "new", "a.jpg") });

            Assert.AreEqual(1, signals);
        }

        [TestMethod]
        public async Task LibrariesChangedDuringScan_DiscardsStaleResult()
        {
            Touch(Folder("old"), "old.jpg");
            Touch(Folder("new"), "new.jpg");
            IReadOnlyList<Lib> libraries = new[] { Media("Old", Folder("old")) };
            using var scanning = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var search = new GlobalLibrarySearch(() => libraries, (root, excluded) =>
            {
                scanning.Set();
                release.Wait(TimeSpan.FromSeconds(10));
                return MediaFileScanner.Scan(root, excluded);
            });

            var refresh = search.RefreshAsync();
            Assert.IsTrue(search.IsScanning);
            Assert.IsTrue(scanning.Wait(TimeSpan.FromSeconds(10)));
            libraries = new[] { Media("New", Folder("new")) };
            release.Set();
            await refresh;

            Assert.IsTrue(search.IsCurrent);
            Assert.IsFalse(search.IsScanning);
            CollectionAssert.AreEqual(new[] { "new.jpg" }, Titles(search.Search("jpg")));
        }
    }
}

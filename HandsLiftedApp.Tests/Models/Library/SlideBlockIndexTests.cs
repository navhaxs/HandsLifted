using HandsLiftedApp.Tests.TestSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Serialization;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library
{
    [TestClass]
    public class SlideBlockIndexTests
    {
        private string _root = "";
        private string _media = "";
        private string _lib = "";

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "SlideBlockIndexTests_" + Guid.NewGuid().ToString("N"));
            _media = Path.Combine(_root, "Media");
            _lib = Path.Combine(_root, "Blocks");
            Directory.CreateDirectory(Path.Combine(_media, "Images"));
            Directory.CreateDirectory(_lib);
            Globals.Instance.AppPreferences = new AppPreferencesViewModel { MediaLibraryPath = _media };
        }

        [TestCleanup]
        public void Cleanup()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // a debounced write-through save can land after the test body returns
            }
        }

        private string MakeFile(string dir, string relative)
        {
            var path = Path.Combine(dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            return path;
        }

        private static SlideBlockItem ParseFile(string path)
        {
            using var reader = new StringReader(SharedFile.ReadAllText(path));
            return (SlideBlockItem)new XmlSerializer(typeof(SlideBlockItem)).Deserialize(reader)!;
        }

        /// <summary>For polling a save in progress: -1 while the file is only partly written.</summary>
        private static int SavedItemCount(string path)
        {
            try
            {
                return ParseFile(path).Items.Count;
            }
            catch (InvalidOperationException)
            {
                return -1;
            }
        }

        private static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (condition()) return true;
                Thread.Sleep(50);
            }
            return condition();
        }

        [TestMethod]
        public void Save_WritesMediaPathsRelativeToMediaLibrary_AndKeepsAbsoluteInMemory()
        {
            var image = MakeFile(_media, @"Images\a.png");
            var block = new SlideBlockItem { Title = "Welcome" };
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = image });
            var index = new SlideBlockIndex();

            index.ImportAndCache(block, _lib);

            var file = Directory.GetFiles(_lib, "*.slideblock.xml").Single();
            var text = File.ReadAllText(file);
            StringAssert.Contains(text, @"Images\a.png");
            Assert.IsFalse(text.Contains(_media, StringComparison.OrdinalIgnoreCase), "absolute path leaked to disk");
            Assert.AreEqual(image, ((MediaGroupItem.MediaItem)block.Items[0]).SourceMediaFilePath);
        }

        [TestMethod]
        public void Save_ImageElementAndBackgroundPaths_AreRelativisedToo()
        {
            var element = MakeFile(_media, @"Pasted\e.png");
            var background = MakeFile(_media, @"Images\bg.png");
            var slide = new CustomSlide { BackgroundGraphicFilePath = background };
            slide.SlideElements.Add(new ImageElement { FilePath = element });
            var block = new SlideBlockItem { Title = "Images" };
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            var index = new SlideBlockIndex();

            index.ImportAndCache(block, _lib);

            var text = File.ReadAllText(Directory.GetFiles(_lib, "*.slideblock.xml").Single());
            StringAssert.Contains(text, @"Pasted\e.png");
            StringAssert.Contains(text, @"Images\bg.png");
            Assert.IsFalse(text.Contains(_media, StringComparison.OrdinalIgnoreCase), "absolute path leaked to disk");
            Assert.AreEqual(element, ((ImageElement)slide.SlideElements[0]).FilePath);
            Assert.AreEqual(background, slide.BackgroundGraphicFilePath);
        }

        [TestMethod]
        public void Save_PathOutsideMediaLibrary_StaysAbsolute()
        {
            var outside = MakeFile(Path.Combine(_root, "Elsewhere"), "o.png");
            var block = new SlideBlockItem { Title = "Outside" };
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = outside });
            var index = new SlideBlockIndex();

            index.ImportAndCache(block, _lib);

            var loaded = ParseFile(Directory.GetFiles(_lib, "*.slideblock.xml").Single());
            Assert.AreEqual(outside, ((MediaGroupItem.MediaItem)loaded.Items[0]).SourceMediaFilePath);
        }

        [TestMethod]
        public void Register_RelativePathsOnDisk_BecomeAbsoluteInMemory()
        {
            var image = MakeFile(_media, @"Images\a.png");
            var element = MakeFile(_media, @"Pasted\e.png");
            var slide = new CustomSlide();
            slide.SlideElements.Add(new ImageElement { FilePath = element });
            var block = new SlideBlockItem { Title = "RoundTrip" };
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = image });
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            new SlideBlockIndex().ImportAndCache(block, _lib);
            var file = Directory.GetFiles(_lib, "*.slideblock.xml").Single();

            var reloaded = ParseFile(file);
            var fresh = new SlideBlockIndex();
            fresh.Register(reloaded, file, _lib);

            Assert.AreSame(reloaded, fresh.Resolve(block.UUID));
            Assert.AreEqual(image, ((MediaGroupItem.MediaItem)reloaded.Items[0]).SourceMediaFilePath);
            var reloadedSlide = ((MediaGroupItem.SlideItem)reloaded.Items[1]).SlideData;
            Assert.AreEqual(element, ((ImageElement)reloadedSlide.SlideElements[0]).FilePath);
        }

        [TestMethod]
        public void EditingARegisteredBlock_AnnouncesItAndWritesThrough_WithoutAnExplicitNotify()
        {
            var block = new SlideBlockItem { Title = "Before" };
            var index = new SlideBlockIndex();
            index.ImportAndCache(block, _lib);
            var file = Directory.GetFiles(_lib, "*.slideblock.xml").Single();
            var changed = new List<Guid>();
            using var sub = index.Changed.Subscribe(changed.Add);

            block.Title = "After";

            CollectionAssert.AreEqual(new[] { block.UUID }, changed);
            Assert.IsTrue(WaitFor(() => SharedFile.ReadAllText(file).Contains("After")), "debounced save never landed");

            block.Items.Add(new MediaGroupItem.SlideItem());
            Assert.AreEqual(2, changed.Count, "an in-place slide edit is announced too");
            Assert.IsTrue(WaitFor(() => SavedItemCount(file) == 1), "added slide was not written through");
        }

        [TestMethod]
        public void ImportAndCache_TwoBlocksWithTheSameTitle_GetTwoFiles_NeitherOverwritten()
        {
            var index = new SlideBlockIndex();
            var a = new SlideBlockItem { Title = "Same" };
            a.Items.Add(new MediaGroupItem.SlideItem());
            var b = new SlideBlockItem { Title = "Same" };

            var pathA = index.ImportAndCache(a, _lib);
            var pathB = index.ImportAndCache(b, _lib);

            Assert.AreNotEqual(pathA, pathB);
            Assert.AreEqual(a.UUID, ParseFile(pathA).UUID);
            Assert.AreEqual(1, ParseFile(pathA).Items.Count, "block A's file was overwritten");
            Assert.AreEqual(b.UUID, ParseFile(pathB).UUID);
        }

        [TestMethod]
        public void RegisterFromScan_FileWithItsOwnUuid_BeatsTheRememberedIdForThatPath()
        {
            var index = new SlideBlockIndex();
            var first = new SlideBlockItem { Title = "Swap" };
            var path = index.ImportAndCache(first, _lib);
            index.RegisterFromScan(ParseFile(path), path, _lib);

            // the file is now a different block (written by something else) that carries its own UUID
            var other = new SlideBlockItem { Title = "Swap" };
            File.Delete(path);
            new SlideBlockIndex().ImportAndCache(other, _lib);
            var reparsed = ParseFile(path);
            index.RegisterFromScan(reparsed, path, _lib);

            Assert.AreEqual(other.UUID, reparsed.UUID, "the remembered id overwrote the file's persisted id");
        }

        [TestMethod]
        public void Unregister_StopsWatchingTheBlock()
        {
            var block = new SlideBlockItem { Title = "Detached" };
            var index = new SlideBlockIndex();
            index.ImportAndCache(block, _lib);
            index.Unregister(block.UUID);
            var changed = 0;
            using var sub = index.Changed.Subscribe(_ => changed++);

            block.Title = "Edited after removal";

            Assert.AreEqual(0, changed);
        }

        [TestMethod]
        public void RegisterFromScan_FileWithoutUuid_KeepsSameIdAcrossTwoScans_AndStampsFileOnce()
        {
            var block = new SlideBlockItem { Title = "Legacy" };
            new SlideBlockIndex().ImportAndCache(block, _lib);
            var file = Directory.GetFiles(_lib, "*.slideblock.xml").Single();
            File.WriteAllText(file, Regex.Replace(File.ReadAllText(file), "<UUID>.*?</UUID>", ""));
            Assert.IsFalse(File.ReadAllText(file).Contains("<UUID>"));
            var index = new SlideBlockIndex();

            var first = ParseFile(file);
            index.RegisterFromScan(first, file, _lib);
            var second = ParseFile(file);
            index.RegisterFromScan(second, file, _lib);

            Assert.AreEqual(first.UUID, second.UUID);
            Assert.AreSame(first, index.Resolve(first.UUID));
            Assert.IsTrue(WaitFor(() => SharedFile.ReadAllText(file).Contains($"<UUID>{first.UUID}</UUID>")),
                "file was never stamped with its UUID");
        }

        [TestMethod]
        public void Unregister_RaisesRemoved()
        {
            var block = new SlideBlockItem { Title = "Doomed" };
            var index = new SlideBlockIndex();
            index.ImportAndCache(block, _lib);
            var removed = new List<Guid>();
            using var sub = index.Removed.Subscribe(removed.Add);

            Assert.IsTrue(index.Unregister(block.UUID));

            CollectionAssert.AreEqual(new[] { block.UUID }, removed);
            Assert.IsNull(index.Resolve(block.UUID));
        }

        [TestMethod]
        public void SaveFailure_RaisesSaveFailed_AndLeavesPathsAbsolute()
        {
            var image = MakeFile(_media, @"Images\a.png");
            var block = new SlideBlockItem { Title = "Fails" };
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = image });
            var index = new SlideBlockIndex();
            var failures = new List<Guid>();
            using var sub = index.SaveFailed.Subscribe(f => failures.Add(f.Id));

            index.ImportAndCache(block, Path.Combine(_root, "does-not-exist"));

            CollectionAssert.AreEqual(new[] { block.UUID }, failures);
            Assert.AreEqual(image, ((MediaGroupItem.MediaItem)block.Items[0]).SourceMediaFilePath);
        }
    }
}

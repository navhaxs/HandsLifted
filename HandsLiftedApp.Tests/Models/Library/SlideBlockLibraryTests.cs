using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using YamlDotNet.Serialization;

namespace HandsLiftedApp.Tests.Models.Library
{
    [TestClass]
    public class SlideBlockLibraryTests
    {
        private string _root = "";
        private string _dir = "";

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "SlideBlockLibraryTests_" + Guid.NewGuid().ToString("N"));
            _dir = Path.Combine(_root, "Blocks");
            Directory.CreateDirectory(_dir);
            Globals.Instance.AppPreferences = new AppPreferencesViewModel { MediaLibraryPath = Path.Combine(_root, "Media") };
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

        private LibraryConfig.LibraryDefinition Def() =>
            new() { Label = "Slide Blocks", Directory = _dir, Type = LibraryType.SlideBlock };

        private string WriteBlock(SlideBlockItem block, string? fileName = null)
        {
            var path = Path.Combine(_dir, fileName ?? block.Title + ".slideblock.xml");
            using var stream = File.Create(path);
            new XmlSerializer(typeof(SlideBlockItem)).Serialize(stream, block);
            return path;
        }

        [TestMethod]
        public void Scan_ListsSlideBlockFilesOnly()
        {
            WriteBlock(new SlideBlockItem { Title = "Confession" });
            File.WriteAllText(Path.Combine(_dir, "Song.xml"), "<Song/>");
            File.WriteAllText(Path.Combine(_dir, "Picture.png"), "x");

            var library = new SlideBlockLibrary(Def());

            Assert.AreEqual(1, library.Items.Count);
            Assert.AreEqual("Confession.slideblock.xml", Path.GetFileName(library.Items[0].FullFilePath));
        }

        // LibraryItem.Title is an ObservableAsPropertyHelper (set on the main thread scheduler), so the
        // title rule is checked on the static helper it uses.
        [TestMethod]
        public void TitleFromPath_StripsTheTwoPartBlockExtension_AndLeavesOtherNamesAlone()
        {
            Assert.AreEqual("Welcome", LibraryItem.TitleFromPath(@"C:\B\Welcome.slideblock.xml"));
            Assert.AreEqual("Amazing Grace", LibraryItem.TitleFromPath(@"C:\S\Amazing Grace.xml"));
            Assert.AreEqual("My.song", LibraryItem.TitleFromPath(@"C:\S\My.song.xml"));
            Assert.IsNull(LibraryItem.TitleFromPath(null!));
        }

        [TestMethod]
        public void Scan_RegistersBlocksInIndex()
        {
            var block = new SlideBlockItem { Title = "Welcome" };
            WriteBlock(block);

            var library = new SlideBlockLibrary(Def());

            var resolved = Globals.Instance.SlideBlockIndex.Resolve(block.UUID);
            Assert.IsNotNull(resolved);
            Assert.AreEqual("Welcome", resolved!.Title);
            Assert.AreSame(resolved, library.Resolve(library.Items[0]));
        }

        [TestMethod]
        public void Scan_CorruptFile_IsSkippedWithoutThrowing()
        {
            WriteBlock(new SlideBlockItem { Title = "Good" });
            File.WriteAllText(Path.Combine(_dir, "Bad.slideblock.xml"), "<SlideBlock><oops");

            var library = new SlideBlockLibrary(Def());

            Assert.AreEqual(1, library.Items.Count);
            Assert.AreEqual("Good.slideblock.xml", Path.GetFileName(library.Items[0].FullFilePath));
        }

        [TestMethod]
        public void CreateFile_WritesFile_RegistersAndAppearsInItems()
        {
            var library = new SlideBlockLibrary(Def());
            var block = new SlideBlockItem { Title = "Announcements" };

            var path = library.CreateFile(block);

            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(Path.Combine(_dir, "Announcements.slideblock.xml"), path);
            Assert.AreSame(block, Globals.Instance.SlideBlockIndex.Resolve(block.UUID));
            Assert.AreEqual(path, library.Items.Single().FullFilePath);
        }

        [TestMethod]
        public void Refresh_FileDeleted_UnregistersBlock()
        {
            var block = new SlideBlockItem { Title = "Temp" };
            var path = WriteBlock(block);
            var library = new SlideBlockLibrary(Def());
            Assert.IsNotNull(Globals.Instance.SlideBlockIndex.Resolve(block.UUID));
            var removed = false;
            using var sub = Globals.Instance.SlideBlockIndex.Removed.Subscribe(id => removed |= id == block.UUID);

            File.Delete(path);
            library.TriggerRefresh();

            Assert.IsTrue(removed);
            Assert.IsNull(Globals.Instance.SlideBlockIndex.Resolve(block.UUID));
            Assert.AreEqual(0, library.Items.Count);
        }

        [TestMethod]
        public void Rename_KeepsBlockListedAndRegistered_AndUpdatesItsTitle()
        {
            var library = new SlideBlockLibrary(Def());
            var block = new SlideBlockItem { Title = "Old" };
            library.CreateFile(block);
            var removed = false;
            using var sub = Globals.Instance.SlideBlockIndex.Removed.Subscribe(id => removed |= id == block.UUID);

            library.Rename(library.Items.Single(), "New: name");

            var expected = Path.Combine(_dir, "New_ name.slideblock.xml");
            Assert.AreEqual(expected, library.Items.Single().FullFilePath);
            Assert.AreEqual(1, Directory.GetFiles(_dir).Length);
            Assert.IsFalse(removed);
            Assert.AreSame(block, library.Resolve(library.Items.Single()));
            Assert.AreEqual(expected, Globals.Instance.SlideBlockIndex.FilePathOf(block.UUID));
            Assert.AreEqual("New: name", block.Title);
            StringAssert.Contains(File.ReadAllText(expected), "New: name");
        }

        [TestMethod]
        public void BuildLibraryOrNull_SlideBlockType_ReturnsSlideBlockLibrary()
        {
            Assert.IsInstanceOfType(LibraryViewModel.BuildLibraryOrNull(Def()), typeof(SlideBlockLibrary));
        }

        [TestMethod]
        public void OldConfigWithoutSlideBlock_StillLoads_AndEnumValuesAreStable()
        {
            const string yaml = "LibraryItems:\n" +
                                "- Label: Songs\n  Directory: C:\\Songs\n  Type: Song\n" +
                                "- Label: Media\n  Directory: C:\\Media\n  Type: Media\n";

            var config = new DeserializerBuilder().Build().Deserialize<LibraryConfig>(new StringReader(yaml));

            Assert.AreEqual(2, config.LibraryItems.Count);
            Assert.AreEqual(LibraryType.Song, config.LibraryItems[0].Type);
            Assert.AreEqual(0, (int)LibraryType.Song);
            Assert.AreEqual(1, (int)LibraryType.Media);
            Assert.AreEqual(2, (int)LibraryType.Scripture);
            Assert.AreEqual(3, (int)LibraryType.SlideBlock);
        }
    }
}

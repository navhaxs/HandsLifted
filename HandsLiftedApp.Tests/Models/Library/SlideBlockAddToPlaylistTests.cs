using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Models.PlaylistActions;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Tests.Models.Library
{
    [TestClass]
    public class SlideBlockAddToPlaylistTests
    {
        private string _dir = "";

        [TestInitialize]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "SlideBlockAddToPlaylist_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            Globals.Instance.AppPreferences = new AppPreferencesViewModel
            {
                MediaLibraryPath = Path.Combine(_dir, "media")
            };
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

        private string NewBlockFile(string title)
        {
            var libDir = Path.Combine(_dir, "blocks");
            Directory.CreateDirectory(libDir);
            var block = new SlideBlockItem { Title = title };
            block.Items.Add(new MediaGroupItem.SlideItem());
            return Globals.Instance.SlideBlockIndex.ImportAndCache(block, libDir);
        }

        [TestMethod]
        public void ImportIntoMediaLibrary_LeavesASlideBlockFileWhereItIs()
        {
            var path = NewBlockFile("Stays");

            var result = PortableAssetCopier.ImportIntoMediaLibrary(path, Globals.Instance.AppPreferences!.MediaLibraryPath);

            Assert.AreEqual(path, result);
            Assert.IsFalse(Directory.Exists(Globals.Instance.AppPreferences.MediaLibraryPath)
                           && Directory.GetFiles(Globals.Instance.AppPreferences.MediaLibraryPath, "*.xml", SearchOption.AllDirectories).Length > 0,
                "the block file was copied into the media library");
        }

        [TestMethod]
        public Task AddToPlaylistMessage_ForBlockFile_InsertsSlideBlockItemInstance_WithoutCopyingFile() =>
            DispatcherTestThread.Run(() =>
            {
                var path = NewBlockFile("Confession");
                var filesBefore = Directory.GetFiles(_dir, "*", SearchOption.AllDirectories).Length;
                var playlist = new PlaylistInstance();

                MessageBus.Current.SendMessage(new AddItemByFilePathMessage(new List<string> { path }, null));
                Dispatcher.UIThread.RunJobs();

                var added = playlist.Items.OfType<SlideBlockItemInstance>().SingleOrDefault();
                Assert.IsNotNull(added, "no slide block item was added");
                Assert.AreEqual("Confession", added!.Title);
                Assert.AreEqual(1, added.Slides.Count);
                Assert.AreEqual(filesBefore, Directory.GetFiles(_dir, "*", SearchOption.AllDirectories).Length,
                    "adding a block must not copy or create files");
                Assert.AreSame(Globals.Instance.SlideBlockIndex.Resolve(added.SlideBlockId), added.ResolvedBlock);
                return Task.CompletedTask;
            });
    }
}

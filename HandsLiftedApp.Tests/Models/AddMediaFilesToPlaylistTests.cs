using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Models.PlaylistActions;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Tests.Models
{
    [TestClass]
    public class AddMediaFilesToPlaylistTests
    {
        private string _dir = "";

        [TestInitialize]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "AddMediaFiles_" + Guid.NewGuid().ToString("N"));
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
                // a background thumbnail read can still hold a file
            }
        }

        private string NewFile(string name, string content = "x")
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllText(path, content);
            return path;
        }

        private static void Add(List<string> paths, int? insertIndex)
        {
            MessageBus.Current.SendMessage(new AddItemByFilePathMessage(paths, insertIndex));
            Dispatcher.UIThread.RunJobs();
        }

        private static string[] MediaNames(Item item) =>
            ((MediaGroupItemInstance)item).Items.OfType<MediaGroupItem.MediaItem>()
            .Select(m => Path.GetFileName(m.SourceMediaFilePath)!)
            .ToArray();

        [TestMethod]
        public Task SeveralMediaFiles_AreAddedAsOneGroup_InDropOrder_AsOneUndoStep() =>
            DispatcherTestThread.Run(() =>
            {
                using var playlist = new PlaylistInstance();
                playlist.Items.Add(new SectionHeadingItem { Title = "before" });
                playlist.Items.Add(new SectionHeadingItem { Title = "after" });
                playlist.UndoStack.Clear();

                var paths = new List<string> { NewFile("one.jpg"), NewFile("two.png"), NewFile("three.mp4") };
                Add(paths, 1);

                Assert.AreEqual(3, playlist.Items.Count, "expected exactly one new item");
                var group = (MediaGroupItemInstance)playlist.Items[1];
                CollectionAssert.AreEqual(new[] { "one.jpg", "two.png", "three.mp4" }, MediaNames(group));
                Assert.AreEqual(3, group.Slides.Count);
                Assert.AreEqual("New media group", group.Title);

                playlist.UndoStack.Undo();
                Assert.AreEqual(2, playlist.Items.Count, "one undo removes the whole drop");
                return Task.CompletedTask;
            });

        [TestMethod]
        public Task SingleMediaFile_GroupKeepsTheFileNameAsTitle() =>
            DispatcherTestThread.Run(() =>
            {
                using var playlist = new PlaylistInstance();

                Add(new List<string> { NewFile("welcome.jpg") }, null);

                Assert.AreEqual(1, playlist.Items.Count);
                Assert.AreEqual("welcome.jpg", playlist.Items[0].Title);
                return Task.CompletedTask;
            });

        [TestMethod]
        public Task MixedDrop_GroupsTheMedia_AndKeepsOtherFilesAsTheirOwnItems() =>
            DispatcherTestThread.Run(() =>
            {
                using var playlist = new PlaylistInstance();

                Add(new List<string>
                {
                    NewFile("first.txt", "Verse 1\nla la"),
                    NewFile("a.jpg"),
                    NewFile("second.txt", "Verse 1\nla la"),
                    NewFile("b.jpg"),
                }, null);

                // the group sits where the first media file was dropped
                Assert.AreEqual(3, playlist.Items.Count);
                Assert.IsInstanceOfType(playlist.Items[0], typeof(SongItemInstance));
                CollectionAssert.AreEqual(new[] { "a.jpg", "b.jpg" }, MediaNames(playlist.Items[1]));
                Assert.IsInstanceOfType(playlist.Items[2], typeof(SongItemInstance));
                return Task.CompletedTask;
            });
    }
}

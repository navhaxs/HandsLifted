using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo
{
    [TestClass]
    public class SlideBlockEditTests
    {
        private string _dir = "";

        [TestInitialize]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            Globals.Instance.AppPreferences = new AppPreferencesViewModel();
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

        private SlideBlockItem Registered(int slides)
        {
            var block = new SlideBlockItem { Title = "Edit" };
            for (var i = 0; i < slides; i++) block.Items.Add(new MediaGroupItem.SlideItem());
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, "Edit.slideblock.xml"), _dir);
            return block;
        }

        private static IDisposable CountChanges(Guid id, out Func<int> count)
        {
            var n = 0;
            count = () => n;
            return Globals.Instance.SlideBlockIndex.Changed.Subscribe(changed =>
            {
                if (changed == id) n++;
            });
        }

        [TestMethod]
        public Task Insert_OnEditingInstance_UsesWindowStack_NotPlaylist() => DispatcherTestThread.Run(() =>
        {
            var block = Registered(2);
            var vm = new SlideBlockEditorViewModel(block);

            GroupSlideEdits.Insert(vm.Editing, 2, new MediaGroupItem.SlideItem(), "Add Slide", regenerate: false);

            Assert.AreEqual(3, block.Items.Count, "the edit lands in the shared block");
            Assert.IsTrue(vm.UndoStack.CanUndo, "and in the window's own history");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task UndoInsert_RestoresBlockItems_AndTriggersWriteThrough() => DispatcherTestThread.Run(() =>
        {
            var block = Registered(2);
            var vm = new SlideBlockEditorViewModel(block);
            GroupSlideEdits.Insert(vm.Editing, 2, new MediaGroupItem.SlideItem(), "Add Slide", regenerate: false);
            using var _ = CountChanges(block.UUID, out var count);

            vm.UndoStack.Undo();

            Assert.AreEqual(2, block.Items.Count);
            Assert.IsTrue(count() >= 1, "undo is an edit of the block like any other, so it is written through");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task EditingCustomSlideText_RaisesNotifyChanged() => DispatcherTestThread.Run(() =>
        {
            var block = Registered(0);
            var slide = new CustomSlide();
            var text = new TextElement { Text = "before" };
            slide.SlideElements.Add(text);
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            using var _ = CountChanges(block.UUID, out var count);

            text.Text = "after";
            Assert.AreEqual(1, count(), "an element property edit is announced");

            slide.SlideElements.Add(new TextElement { Text = "second" });
            Assert.AreEqual(2, count(), "an element added to a custom slide is announced");

            var added = new TextElement { Text = "third" };
            slide.SlideElements.Add(added);
            added.Text = "third, edited";
            Assert.AreEqual(4, count(), "an element added later is watched too");

            slide.SlideElements.Remove(added);
            added.Text = "no longer part of the slide";
            Assert.AreEqual(5, count(), "a removed element is no longer watched");

            slide.BackgroundGraphicFilePath = "x.png";
            Assert.AreEqual(6, count(), "a slide property edit is announced");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task EditingBlock_DoesNotDirtyPlaylist_WhenReferencedByOne() => DispatcherTestThread.Run(() =>
        {
            var block = Registered(1);
            var playlist = new PlaylistInstance();
            var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
            playlist.Items.Add(item);
            playlist.UndoStack.Clear();
            var raised = 0;
            item.ItemDataModified += (_, _) => raised++;
            var vm = new SlideBlockEditorViewModel(block);

            GroupSlideEdits.Insert(vm.Editing, 1, new MediaGroupItem.SlideItem(), "Add Slide", regenerate: false);
            Dispatcher.UIThread.RunJobs();

            Assert.AreEqual(2, item.Slides.Count, "the playlist item follows the block");
            Assert.AreEqual(0, raised);
            Assert.IsFalse(playlist.UndoStack.CanUndo);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task UndoStackOf_PlaylistGroup_StillUsesPlaylistStack() => DispatcherTestThread.Run(() =>
        {
            var playlist = new PlaylistInstance();
            var group = new MediaGroupItemInstance(playlist) { Title = "Plain" };
            playlist.Items.Add(group);
            playlist.UndoStack.Clear();

            GroupSlideEdits.Insert(group, 0, new MediaGroupItem.SlideItem(), "Add Slide", regenerate: false);

            Assert.IsTrue(playlist.UndoStack.CanUndo);
            return Task.CompletedTask;
        });
    }
}

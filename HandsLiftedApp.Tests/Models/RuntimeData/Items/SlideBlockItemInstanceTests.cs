using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.RuntimeData.Items
{
    [TestClass]
    public class SlideBlockItemInstanceTests
    {
        private string _dir = "";

        [TestInitialize]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "SlideBlockItemInstanceTests_" + Guid.NewGuid().ToString("N"));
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

        private SlideBlockItem Block(string title, int slides)
        {
            var block = new SlideBlockItem { Title = title };
            for (var i = 0; i < slides; i++) block.Items.Add(new MediaGroupItem.SlideItem());
            return block;
        }

        private SlideBlockItem Registered(string title, int slides)
        {
            var block = Block(title, slides);
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, title + ".slideblock.xml"), _dir);
            return block;
        }

        private static SlideBlockItemInstance Instance(PlaylistInstance? playlist, Guid blockId) =>
            new(playlist) { SlideBlockId = blockId };

        // pending ObserveOn(MainThreadScheduler) work
        private static void Pump() => Dispatcher.UIThread.RunJobs();

        [TestMethod]
        public Task Resolves_Title_Loop_Slides_AndHiddenFlags_FromBlock() => DispatcherTestThread.Run(() =>
        {
            var block = Block("Confession", 2);
            block.IsLooping = true;
            block.Items[1].IsHidden = true;
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, "c.slideblock.xml"), _dir);

            var instance = Instance(null, block.UUID);

            Assert.IsFalse(instance.IsMissing);
            Assert.AreEqual("Confession", instance.Title);
            Assert.IsTrue(instance.IsLooping);
            Assert.AreEqual(2, instance.Slides.Count);
            Assert.IsFalse(instance.Slides[0].IsHidden);
            Assert.IsTrue(instance.Slides[1].IsHidden);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task TwoInstances_SameBlock_BothUpdateOnChange_AndHaveDistinctMediaSlides() => DispatcherTestThread.Run(() =>
        {
            var image = Path.Combine(_dir, "a.png");
            File.WriteAllText(image, "x");
            var block = Registered("Shared", 1);
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = image });
            var a = Instance(null, block.UUID);
            var b = Instance(null, block.UUID);
            Assert.AreEqual(2, a.Slides.Count);
            Assert.AreNotSame(a.Slides[1], b.Slides[1], "media slides are per instance");

            block.Items.Add(new MediaGroupItem.SlideItem());
            Pump();

            Assert.AreEqual(3, a.Slides.Count);
            Assert.AreEqual(3, b.Slides.Count);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task SelectionInOneInstance_DoesNotMoveTheOther() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Two", 3);
            var a = Instance(null, block.UUID);
            var b = Instance(null, block.UUID);
            b.SelectedSlideIndex = 0;

            a.SelectedSlideIndex = 2;

            Assert.AreEqual(0, b.SelectedSlideIndex);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task ChangeWhileLive_ClampsSelection_AndSkipsHiddenSlide() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Live", 3);
            var instance = Instance(null, block.UUID);
            instance.SelectedSlideIndex = 2;

            block.Items.RemoveAt(2);
            Pump();
            Assert.AreEqual(1, instance.SelectedSlideIndex, "selection clamps to the new last slide");

            block.Items[1].IsHidden = true;
            Pump();
            Assert.AreEqual(0, instance.SelectedSlideIndex, "a hidden slide is never left selected");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task Removed_SwitchesToMissingPlaceholder_AndBackOnReRegister() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Gone", 2);
            var instance = Instance(null, block.UUID);

            Globals.Instance.SlideBlockIndex.Unregister(block.UUID);
            Pump();
            Assert.IsTrue(instance.IsMissing);
            Assert.AreEqual("(Missing slide block)", instance.Title);
            Assert.AreEqual(0, instance.Slides.Count);
            Assert.AreEqual(-1, instance.SelectedSlideIndex);

            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, "Gone.slideblock.xml"), _dir);
            Pump();
            Assert.IsFalse(instance.IsMissing);
            Assert.AreEqual("Gone", instance.Title);
            Assert.AreEqual(2, instance.Slides.Count);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task UnresolvedId_IsMissing_NoThrow() => DispatcherTestThread.Run(() =>
        {
            var instance = Instance(null, Guid.NewGuid());

            Assert.IsTrue(instance.IsMissing);
            Assert.AreEqual("(Missing slide block)", instance.Title);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task BlockEdit_DoesNotRaiseItemDataModified() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Quiet", 1);
            var instance = Instance(null, block.UUID);
            var raised = 0;
            instance.ItemDataModified += (_, _) => raised++;

            block.Items.Add(new MediaGroupItem.SlideItem());
            block.Title = "Renamed";
            Pump();

            Assert.AreEqual("Renamed", instance.Title, "the instance still follows the block");
            Assert.AreEqual(0, raised, "a block edit must not mark the playlist modified");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task BlockRename_Delete_AndRestore_DoNotMarkThePlaylistDirty() => DispatcherTestThread.Run(() =>
        {
            var playlist = new PlaylistInstance();
            var block = Registered("Dirty", 1);
            var instance = Instance(playlist, block.UUID);
            playlist.Items.Add(instance);
            Pump();
            playlist.IsDirty = false;

            block.Title = "Renamed";
            Pump();
            Globals.Instance.SlideBlockIndex.Unregister(block.UUID);
            Pump();
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(_dir, "Dirty.slideblock.xml"), _dir);
            Pump();

            Assert.AreEqual("Renamed", instance.Title);
            Assert.IsFalse(playlist.IsDirty, "a block's title change marked the playlist as modified");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task BlockEdit_DoesNotPushPlaylistUndoStep() => DispatcherTestThread.Run(() =>
        {
            var playlist = new PlaylistInstance();
            var block = Registered("NoUndo", 1);
            var instance = Instance(playlist, block.UUID);
            playlist.Items.Add(instance);
            playlist.UndoStack.Clear();

            GroupSlideEdits.Insert(instance, 0, new MediaGroupItem.SlideItem());
            block.Title = "Edited elsewhere";
            Pump();

            Assert.AreEqual(2, block.Items.Count);
            Assert.IsFalse(playlist.UndoStack.CanUndo, "block edits never enter a playlist's history");
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task SerializeItem_WritesReference_AndFactoryRoundTrips_ToInstanceWithSameBlockId() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Round", 1);
            var instance = Instance(null, block.UUID);
            instance.SlideTransitionDurationMs = 300;

            var serialized = HandsLiftedDocXmlSerializer.SerializeItem(instance);

            var reference = serialized as SlideBlockReference;
            Assert.IsNotNull(reference);
            Assert.AreEqual(block.UUID, reference!.SlideBlockId);
            Assert.AreEqual(instance.UUID, reference.UUID);
            Assert.AreEqual(300, reference.SlideTransitionDurationMs);

            var loaded = ItemInstanceFactory.ToItemInstance(reference, null) as SlideBlockItemInstance;
            Assert.IsNotNull(loaded);
            Assert.AreEqual(block.UUID, loaded!.SlideBlockId);
            Assert.AreEqual(instance.UUID, loaded.UUID);
            Assert.AreEqual(300, loaded.SlideTransitionDurationMs);
            Assert.AreEqual("Round", loaded.Title);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task Factory_SlideBlockItem_KnownBlock_ReferencesItWithAFreshItemUuid() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Known", 1);

            var created = ItemInstanceFactory.ToItemInstance(block, null) as SlideBlockItemInstance;

            Assert.IsNotNull(created);
            Assert.AreEqual(block.UUID, created!.SlideBlockId);
            Assert.AreNotEqual(block.UUID, created.UUID, "the playlist item has its own identity");
            Assert.AreSame(block, created.ResolvedBlock);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task Factory_SlideBlockItem_UnknownBlock_ImportsItFirst() => DispatcherTestThread.Run(() =>
        {
            var block = Block("Unknown " + Guid.NewGuid().ToString("N")[..6], 1);
            Assert.IsNull(Globals.Instance.SlideBlockIndex.Resolve(block.UUID));
            var playlist = new PlaylistInstance { PlaylistWorkingDirectory = _dir };

            var created = ItemInstanceFactory.ToItemInstance(block, playlist) as SlideBlockItemInstance;

            Assert.IsNotNull(created);
            Assert.AreSame(block, Globals.Instance.SlideBlockIndex.Resolve(block.UUID));
            Assert.AreEqual(1, Directory.GetFiles(_dir, "*.slideblock.xml").Length);
            return Task.CompletedTask;
        });

        [TestMethod]
        public Task Factory_BareSlideBlockItem_IsNeverBuiltAsPlainMediaGroup() => DispatcherTestThread.Run(() =>
        {
            var block = Registered("Bare", 1);

            var created = ItemInstanceFactory.ToItemInstance(block, null);

            Assert.AreEqual(typeof(SlideBlockItemInstance), created.GetType());
            return Task.CompletedTask;
        });
    }
}

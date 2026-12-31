using System;
using System.IO;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Services
{
    [TestClass]
    public class SlideBlockMoveGuardTests
    {
        [TestMethod]
        public Task DraggingSlides_OutOfOrIntoABlock_ChangesNothing() => DispatcherTestThread.Run(() =>
        {
            Globals.Instance.AppPreferences = new AppPreferencesViewModel();
            var dir = Path.Combine(Path.GetTempPath(), "SlideBlockMoveGuard_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var block = new SlideBlockItem { Title = "Guarded" };
                block.Items.Add(new MediaGroupItem.SlideItem());
                block.Items.Add(new MediaGroupItem.SlideItem());
                Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "g.slideblock.xml"), dir);

                var playlist = new PlaylistInstance();
                var blockItem = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
                var plain = new MediaGroupItemInstance(playlist) { Title = "Plain" };
                plain.Items.Add(new MediaGroupItem.SlideItem());
                playlist.Items.Add(blockItem);
                playlist.Items.Add(plain);
                playlist.UndoStack.Clear();

                var outOf = SlideMoveService.Execute(playlist, new MoveSlideCommand
                {
                    SourceItemUUID = blockItem.UUID, SourceSlideIndices = new[] { 0 },
                    DestItemUUID = plain.UUID, DestSlideIndex = 0
                });
                var into = SlideMoveService.Execute(playlist, new MoveSlideCommand
                {
                    SourceItemUUID = plain.UUID, SourceSlideIndices = new[] { 0 },
                    DestItemUUID = blockItem.UUID, DestSlideIndex = 0
                });
                var within = SlideMoveService.Execute(playlist, new MoveSlideCommand
                {
                    SourceItemUUID = blockItem.UUID, SourceSlideIndices = new[] { 0 },
                    DestItemUUID = blockItem.UUID, DestSlideIndex = 2
                });

                Assert.IsFalse(outOf);
                Assert.IsFalse(into);
                Assert.IsFalse(within);
                Assert.AreEqual(2, block.Items.Count, "the shared block was edited by a drag");
                Assert.AreEqual(1, plain.Items.Count);
                return Task.CompletedTask;
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        });
    }
}

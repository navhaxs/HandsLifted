using System;
using System.IO;
using System.Linq;
using System.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library;

[TestClass]
public class LibraryItemIndexSaveTests
{
    private sealed class SlowSaveIndex : LibraryItemIndex<SlideBlockItem>
    {
        public readonly ManualResetEventSlim Saving = new();
        public readonly ManualResetEventSlim LetSaveFinish = new(initialState: true);

        protected override string FileExtension => ".slideblock.xml";
        protected override void OnRegistering(SlideBlockItem item, string libraryDirectory) { }
        protected override object? BeforeSave(SlideBlockItem item, string libraryDirectory) => null;

        // Runs after the file is written, still inside the save.
        protected override void AfterSave(SlideBlockItem item, object? token)
        {
            Saving.Set();
            LetSaveFinish.Wait(TimeSpan.FromSeconds(30));
        }
    }

    [TestMethod]
    public void EditMadeWhileASaveIsRunning_IsStillSaved()
    {
        var directory = Directory.CreateTempSubdirectory("LibraryItemIndexSaveTests-").FullName;
        try
        {
            var index = new SlowSaveIndex();
            var failure = "";
            index.SaveFailed.Subscribe(f => failure += f.Error);
            var block = new SlideBlockItem { Title = "Original" };
            index.ImportAndCache(block, directory);
            var file = Directory.GetFiles(directory).Single();
            index.Saving.Reset();
            index.LetSaveFinish.Reset();

            block.Title = "First edit";
            index.NotifyChanged(block.UUID);
            Assert.IsTrue(index.Saving.Wait(TimeSpan.FromSeconds(30)), "the first save never started");

            block.Title = "Second edit";
            index.NotifyChanged(block.UUID);
            index.LetSaveFinish.Set();

            var saved = SpinWait.SpinUntil(() => SharedFile.ReadAllText(file).Contains("Second edit"),
                TimeSpan.FromSeconds(30));
            Assert.IsTrue(saved, "the edit made during the first save was never written: " + SharedFile.ReadAllText(file) + " | " + failure);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

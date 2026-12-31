using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Library
{
    [TestClass]
    public class LibrarySearchRefreshTests
    {
        private static bool WaitFor(Func<bool> condition, int timeoutMs = 5000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                if (condition()) return true;
                Thread.Sleep(25);
            }

            return condition();
        }

        [TestMethod]
        public void Search_RerunsWhenALibraryListsOrLosesAnItem()
        {
            Globals.Instance.AppPreferences = new AppPreferencesViewModel();
            var dir = Path.Combine(Path.GetTempPath(), "LibrarySearchRefresh_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var library = new SlideBlockLibrary(new LibraryConfig.LibraryDefinition
                {
                    Type = LibraryType.SlideBlock, Label = "Blocks", Directory = dir
                });
                var term = new BehaviorSubject<string?>("");
                IEnumerable<LibraryItem>? latest = null;
                using var sub = LibrarySearch.Observe(term, new List<HandsLiftedApp.Core.Models.Library.Library> { library })
                    .Subscribe(r => latest = r);
                Assert.IsTrue(WaitFor(() => latest != null && !latest.Any()), "initial search never ran");

                var path = library.CreateFile(new SlideBlockItem { Title = "Fresh" });
                Assert.IsTrue(WaitFor(() => latest!.Any(i => i.FullFilePath == path)), "a created block never showed up");

                File.Delete(path);
                library.TriggerRefresh();
                Assert.IsTrue(WaitFor(() => !latest!.Any()), "a deleted block stayed in the results");
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }
    }
}

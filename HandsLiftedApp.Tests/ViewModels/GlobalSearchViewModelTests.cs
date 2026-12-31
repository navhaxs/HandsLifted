using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.ViewModels.Search;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Lib = HandsLiftedApp.Core.Models.Library.Library;

namespace HandsLiftedApp.Tests.ViewModels
{
    [TestClass]
    public class GlobalSearchViewModelTests
    {
        private string _root = "";
        private int _scans;
        private readonly ManualResetEventSlim _release = new(true);

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "GlobalSearchVmTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _release.Set();
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
        }

        private void Touch(string name) => File.WriteAllText(Path.Combine(_root, name), "x");

        private GlobalLibrarySearch Service()
        {
            var libraries = new[] { new Lib(new LibraryConfig.LibraryDefinition { Label = "M", Directory = _root }) };
            return new GlobalLibrarySearch(() => libraries, (root, excluded) =>
            {
                Interlocked.Increment(ref _scans);
                _release.Wait(TimeSpan.FromSeconds(10));
                return MediaFileScanner.Scan(root, excluded);
            });
        }

        private static async Task WaitFor(Func<bool> condition, string what)
        {
            for (var i = 0; i < 300; i++)
            {
                Dispatcher.UIThread.RunJobs();
                if (condition()) return;
                await Task.Delay(10);
            }

            Assert.Fail("timed out waiting for " + what);
        }

        private static string[] Titles(GlobalSearchViewModel vm) => vm.Results.Select(r => r.Title).ToArray();

        [TestMethod]
        public Task FirstQuery_StartsOneScan_LaterQueriesDoNot() => DispatcherTestThread.Run(async () =>
        {
            Touch("ab.jpg");
            using var vm = new GlobalSearchViewModel(Service());
            Assert.AreEqual(0, _scans);

            vm.SearchTerm = "a";
            await WaitFor(() => vm.Results.Count == 1 && !vm.IsScanning, "first results");
            vm.SearchTerm = "ab";
            await Task.Delay(300);
            Dispatcher.UIThread.RunJobs();

            Assert.AreEqual(1, _scans);
        });

        [TestMethod]
        public Task TypingAgainAfterClearingTheBox_Rescans() => DispatcherTestThread.Run(async () =>
        {
            Touch("talk1.jpg");
            using var vm = new GlobalSearchViewModel(Service());
            vm.SearchTerm = "talk";
            await WaitFor(() => vm.Results.Count == 1 && !vm.IsScanning, "first results");

            vm.SearchTerm = "";
            Touch("talk2.jpg");
            vm.SearchTerm = "talk";

            await WaitFor(() => vm.Results.Count == 2, "the new file");
        });

        [TestMethod]
        public Task NewViewModel_AnswersFromCache_ThenRescans() => DispatcherTestThread.Run(async () =>
        {
            Touch("talk1.jpg");
            var service = Service();
            await service.RefreshAsync();
            Touch("talk2.jpg");
            _release.Reset();
            using var vm = new GlobalSearchViewModel(service);

            vm.SearchTerm = "talk";
            await WaitFor(() => vm.Results.Count == 1, "the cached result");
            _release.Set();
            await WaitFor(() => vm.Results.Count == 2, "the rescanned result");

            Assert.AreEqual(2, _scans);
        });

        [TestMethod]
        public Task ShowsScanningNotNoResults_WhileScanRuns() => DispatcherTestThread.Run(async () =>
        {
            _release.Reset();
            using var vm = new GlobalSearchViewModel(Service());

            vm.SearchTerm = "nothing";
            await WaitFor(() => vm.IsScanning, "the scan to start");
            Assert.IsFalse(vm.HasNoResults);

            _release.Set();
            await WaitFor(() => !vm.IsScanning, "the scan to end");
            Assert.IsTrue(vm.HasNoResults);
        });

        [TestMethod]
        public Task Selection_SurvivesRefresh_AndNothingIsPreselected() => DispatcherTestThread.Run(async () =>
        {
            Touch("talk2.jpg");
            using var vm = new GlobalSearchViewModel(Service());
            vm.SearchTerm = "talk";
            await WaitFor(() => vm.Results.Count == 1 && !vm.IsScanning, "results");
            Assert.IsNull(vm.SelectedResult);

            vm.SelectedResult = vm.Results[0];
            var path = vm.SelectedResult.FullPath;
            Touch("talk1.jpg");
            vm.Refresh();
            await WaitFor(() => vm.Results.Count == 2 && !vm.IsScanning, "refreshed results");

            Assert.AreEqual(path, vm.SelectedResult?.FullPath);
        });

        [TestMethod]
        public Task ClearingTerm_EmptiesResults() => DispatcherTestThread.Run(async () =>
        {
            Touch("a.jpg");
            using var vm = new GlobalSearchViewModel(Service());
            vm.SearchTerm = "a";
            await WaitFor(() => vm.Results.Count == 1, "results");

            vm.SearchTerm = "";

            Assert.IsFalse(vm.HasQuery);
            Assert.AreEqual(0, vm.Results.Count);
            Assert.IsFalse(vm.HasNoResults);
        });
    }
}

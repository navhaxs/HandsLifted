using System.Diagnostics;
using LibMpv.Client;

namespace HandsLiftedApp.Tests
{
    [TestClass]
    public class MpvContextStringLeakTests
    {
        private static long PrivateBytes()
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            using var process = Process.GetCurrentProcess();
            return process.PrivateMemorySize64;
        }

        // mpv_get_property_string returns a string the caller must release with mpv_free. The video level meter reads
        // one about 40 times a second, so a missing free grows the process steadily during a long video.
        [TestMethod]
        public void GetPropertyString_DoesNotLeakNativeMemory()
        {
            using var ctx = new MpvContext();

            // Warm up (lazy binding resolution, allocator pools, JIT) before taking the baseline.
            for (var i = 0; i < 50_000; i++) ctx.GetPropertyString("volume");
            var before = PrivateBytes();

            const int calls = 300_000;
            for (var i = 0; i < calls; i++) ctx.GetPropertyString("volume");
            var growth = PrivateBytes() - before;

            // An unleaked run grows by allocator noise only (up to ~7 MB seen inside the full suite); the leak was
            // ~27 MB over these calls.
            Assert.IsTrue(growth < 12_000_000, $"private memory grew by {growth / 1024} KiB over {calls} reads");
        }
    }
}

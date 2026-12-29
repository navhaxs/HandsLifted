using System.Diagnostics;
using System.Runtime.InteropServices;
using LibMpv.Client;

namespace HandsLiftedApp.Tests
{
    /// <summary>Real libmpv, playing a generated test pattern: no video file needed.</summary>
    [TestClass]
    public class MpvFrameSourceTests
    {
        private const string TestPattern = "av://lavfi:testsrc2=size=640x360:rate=30";

        private static MpvContext CreateContext()
        {
            var context = new MpvContext();
            context.SetPropertyString("vo", "libmpv");
            context.SetPropertyString("force-window", "no");
            context.SetPropertyString("aid", "no");
            return context;
        }

        private static bool WaitUntil(Func<bool> condition, int timeoutMs = 5000)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < timeoutMs)
            {
                if (condition()) return true;
                Thread.Sleep(5);
            }

            return condition();
        }

        [TestMethod]
        public void RendersFramesOnItsOwnThread_WithNobodyAskingForThem()
        {
            using var context = CreateContext();
            var source = MpvFrameSource.Acquire(context);
            var threads = new HashSet<int>();
            source.FrameReady += () => threads.Add(Environment.CurrentManagedThreadId);

            context.Command("loadfile", TestPattern);

            Assert.IsTrue(WaitUntil(() => source.Version >= 10), $"only {source.Version} frames");
            source.Release();
            Assert.AreEqual(1, threads.Count);
            Assert.IsFalse(threads.Contains(Environment.CurrentManagedThreadId));
        }

        [TestMethod]
        public void CopyLatest_GivesThePicture_UntilReleased()
        {
            using var context = CreateContext();
            var source = MpvFrameSource.Acquire(context);
            var buffer = Marshal.AllocHGlobal(source.Stride * source.Height);
            var pixels = new byte[source.Stride * source.Height];
            try
            {
                context.Command("loadfile", TestPattern);

                // mpv may render a blank frame or two before the video's first, so wait for the pattern itself.
                Assert.IsTrue(WaitUntil(() =>
                {
                    if (!source.CopyLatest(buffer, source.Stride)) return false;
                    Marshal.Copy(buffer, pixels, 0, pixels.Length);
                    return pixels.Distinct().Count() > 16;
                }), "the test pattern never arrived");

                source.Release();
                Assert.IsFalse(source.CopyLatest(buffer, source.Stride), "nothing to give once released");
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [TestMethod]
        public void OneSourcePerContext_RenderingStopsWhenTheLastOneLetsGo()
        {
            using var context = CreateContext();
            var first = MpvFrameSource.Acquire(context);
            context.Command("loadfile", TestPattern);
            var second = MpvFrameSource.Acquire(context);
            Assert.AreSame(first, second);

            first.Release();
            var seen = second.Version;
            Assert.IsTrue(WaitUntil(() => second.Version > seen + 3), "still rendering for the second holder");
            Assert.IsTrue(context.IsCustomRendering());

            second.Release();
            Assert.IsFalse(context.IsCustomRendering());

            var fresh = MpvFrameSource.Acquire(context);
            Assert.AreNotSame(first, fresh);
            fresh.Release();
        }

        // mpv calls back on its own thread. An exception there takes the whole process down.
        [TestMethod]
        public void ChangingCallbacksWhileMpvIsCallingThem_IsSafe()
        {
            using var context = CreateContext();
            using var calling = new ManualResetEventSlim();
            context.StartSoftwareRendering(() =>
            {
                calling.Set();
                Thread.Sleep(100);
            });
            context.Command("loadfile", TestPattern);
            Assert.IsTrue(calling.Wait(5000));

            UpdateCallback extra = () => { };
            context.RegisterUpdateCallback(extra);
            context.UnregisterUpdateCallback(extra);

            Thread.Sleep(300);
            context.StopRendering();
        }

        // Shutdown disposes contexts without waiting for the views to let go of them.
        [TestMethod]
        public void DisposingTheContextMidPlayback_IsSafe()
        {
            for (var i = 0; i < 20; i++)
            {
                var context = CreateContext();
                var source = MpvFrameSource.Acquire(context);
                context.Command("loadfile", TestPattern);
                Assert.IsTrue(WaitUntil(() => source.Version >= 1));
                Thread.Sleep(i * 3); // land at different points of a frame
                context.Dispose();
                source.Release();
            }
        }
    }
}

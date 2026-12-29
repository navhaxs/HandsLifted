using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using HandsLiftedApp.Core.Render.MotionBackground;
using HandsLiftedApp.Core.Services;
using LibMpv.Client;

namespace HandsLiftedApp.Tests
{
    /// <summary>Real libmpv and small generated videos; the UI thread and fade timer are stand-ins the test drives.</summary>
    [TestClass]
    [DoNotParallelize] // the player publishes through a static service
    public class MotionBackgroundPlayerTests
    {
        private static string _videoA = null!;
        private static string _videoB = null!;

        private readonly ConcurrentQueue<Action> _posted = new();
        private readonly List<Action> _timers = new();
        private MotionBackgroundPlayer _player = null!;
        private MpvContext? _context;
        private double _opacity;
        private bool _transitioning;
        private readonly List<IDisposable> _subscriptions = new();

        private sealed class Cancel(Action action) : IDisposable
        {
            public void Dispose() => action();
        }

        [ClassInitialize]
        public static void WriteVideos(TestContext _)
        {
            _videoA = WriteVideo(60);
            _videoB = WriteVideo(200);
        }

        [ClassCleanup]
        public static void DeleteVideos()
        {
            File.Delete(_videoA);
            File.Delete(_videoB);
        }

        // Uncompressed YUV4MPEG2, one flat shade: 2 seconds at 10 fps.
        private static string WriteVideo(byte luma)
        {
            var path = Path.Combine(Path.GetTempPath(), $"motion-{Guid.NewGuid():N}.y4m");
            using var file = File.Create(path);
            file.Write(Encoding.ASCII.GetBytes("YUV4MPEG2 W64 H36 F10:1 Ip A1:1 C420jpeg\n"));
            var frame = new byte[64 * 36 * 3 / 2];
            Array.Fill(frame, (byte)128);
            Array.Fill(frame, luma, 0, 64 * 36);
            for (var i = 0; i < 20; i++)
            {
                file.Write(Encoding.ASCII.GetBytes("FRAME\n"));
                file.Write(frame);
            }

            return path;
        }

        [TestInitialize]
        public void Start()
        {
            _player = new MotionBackgroundPlayer(
                (_, action) =>
                {
                    _timers.Add(action);
                    return new Cancel(() => _timers.Remove(action));
                },
                _posted.Enqueue);
            _subscriptions.Add(MotionBackgroundService.ActiveContext.Subscribe(c => _context = c));
            _subscriptions.Add(MotionBackgroundService.VideoOpacity.Subscribe(o => _opacity = o));
            _subscriptions.Add(MotionBackgroundService.IsTransitioning.Subscribe(t => _transitioning = t));
        }

        [TestCleanup]
        public void Stop()
        {
            _player.Dispose();
            _subscriptions.ForEach(s => s.Dispose());
        }

        private void WaitUntil(Func<bool> condition)
        {
            var clock = Stopwatch.StartNew();
            while (!condition() && clock.ElapsedMilliseconds < 5000)
            {
                while (_posted.TryDequeue(out var action)) action();
                Thread.Sleep(5);
            }

            Assert.IsTrue(condition(), "timed out");
        }

        private void EndFadeOut()
        {
            Assert.AreEqual(1, _timers.Count, "a fade-out should be under way");
            var action = _timers[0];
            _timers.Clear();
            action();
        }

        [TestMethod]
        public void FreshStart_StaysInvisibleUntilThereIsAPicture()
        {
            _player.Show(_videoA);

            Assert.IsNotNull(_context);
            Assert.IsTrue(_context.IsCustomRendering(), "the player renders, whether or not anything shows it");
            Assert.AreEqual(0, _opacity);

            WaitUntil(() => _opacity == 1);
        }

        [TestMethod]
        public void SameVideoAgain_CarriesOn()
        {
            _player.Show(_videoA);
            var first = _context;

            _player.Show(_videoA);

            Assert.AreSame(first, _context);
            Assert.AreEqual(0, _timers.Count);
        }

        [TestMethod]
        public void Removing_FadesOutBeforeStopping()
        {
            _player.Show(_videoA);
            WaitUntil(() => _opacity == 1);

            _player.Show(null);

            Assert.AreEqual(0, _opacity);
            Assert.IsNotNull(_context, "still playing while it fades");
            Assert.IsFalse(_transitioning);
            EndFadeOut();
            Assert.IsNull(_context);
        }

        [TestMethod]
        public void AskedForAgainWhileFadingOut_ComesBack()
        {
            _player.Show(_videoA);
            WaitUntil(() => _opacity == 1);
            var first = _context;

            _player.Show(null);
            _player.Show(_videoA);

            Assert.AreEqual(1, _opacity);
            Assert.AreEqual(0, _timers.Count);
            Assert.AreSame(first, _context);
        }

        [TestMethod]
        public void AnotherVideo_CrossFades_HoldingTheSlideTransition()
        {
            _player.Show(_videoA);
            WaitUntil(() => _opacity == 1);
            var first = _context;

            _player.Show(_videoB);

            Assert.IsTrue(_transitioning);
            Assert.AreEqual(0, _opacity);
            Assert.AreSame(first, _context);
            EndFadeOut();
            Assert.AreNotSame(first, _context);
            Assert.IsNotNull(_context);
            WaitUntil(() => _opacity == 1);
            Assert.IsFalse(_transitioning);
        }

        // It used to start the video being cross-faded to, behind an item that has none.
        [TestMethod]
        public void RemovedDuringACrossFade_StartsNothing()
        {
            _player.Show(_videoA);
            WaitUntil(() => _opacity == 1);

            _player.Show(_videoB);
            _player.Show(null);

            Assert.IsFalse(_transitioning, "text must not wait for a video that is not coming");
            EndFadeOut();
            Assert.IsNull(_context);
            Assert.AreEqual(0, _opacity);
        }

        [TestMethod]
        public void MissingFile_ShowsNothing()
        {
            _player.Show(Path.Combine(Path.GetTempPath(), "no-such-video.mp4"));

            Assert.IsNull(_context);
            Assert.AreEqual(0, _opacity);
            Assert.IsFalse(_transitioning);
        }
    }

    [TestClass]
    public class MotionFadeTests
    {
        private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

        [TestMethod]
        public void EasesOverHalfASecond()
        {
            var fade = new MotionFade();
            fade.To(1, Ms(1000));

            Assert.AreEqual(0, fade.Sample(Ms(1000)), 1e-6);
            Assert.AreEqual(0.0625, fade.Sample(Ms(1125)), 1e-6); // cubic ease in-out
            Assert.AreEqual(0.5, fade.Sample(Ms(1250)), 1e-6);
            Assert.AreEqual(1, fade.Sample(Ms(1500)));
            Assert.AreEqual(1, fade.Sample(Ms(9000)));
        }

        [TestMethod]
        public void TurnsRoundFromWhereItIs()
        {
            var fade = new MotionFade();
            fade.To(1, Ms(0));
            fade.To(0, Ms(250));

            Assert.AreEqual(0.5, fade.Sample(Ms(250)), 1e-6);
            Assert.AreEqual(0.25, fade.Sample(Ms(500)), 1e-6);
            Assert.AreEqual(0, fade.Sample(Ms(750)));
        }

        [TestMethod]
        public void SameTargetAgain_DoesNotRestartTheFade()
        {
            var fade = new MotionFade();
            fade.To(1, Ms(0));
            fade.To(1, Ms(250));

            Assert.AreEqual(1, fade.Sample(Ms(500)));
        }
    }
}

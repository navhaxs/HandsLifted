using HandsLiftedApp.Core.Audio;

namespace HandsLiftedApp.Tests
{
    [TestClass]
    public class AudioLevelMeterModelTests
    {
        private sealed class FakeSource : IAudioLevelSource
        {
            public bool Paused { get; set; }
            public double Volume { get; set; } = 100;
            public bool Mute { get; set; }
            public double? AudioPts { get; set; } = 0;
            public string? Ch1 { get; set; } = "-20";
            public string? Ch2 { get; set; } = "-30";
            public string? Peak1 { get; set; }
            public string? Peak2 { get; set; }
            public string? ChannelMetadata(int channel) => channel == 1 ? Ch1 : Ch2;
            public string? ChannelPeakMetadata(int channel) => channel == 1 ? Peak1 : Peak2;
        }

        private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(50);

        // Advances the fake audio clock like a playing stream, then updates once.
        private static (double L, double R) Tick(AudioLevelMeterModel m, FakeSource s, bool advancePts = true)
        {
            if (advancePts) s.AudioPts += 0.05;
            return m.Update(Step);
        }

        private static (double L, double R) Run(AudioLevelMeterModel m, FakeSource s, double seconds, bool advancePts = true)
        {
            (double L, double R) last = (AudioLevelMeterModel.FloorDb, AudioLevelMeterModel.FloorDb);
            for (int i = 0; i < (int)Math.Round(seconds / Step.TotalSeconds); i++) last = Tick(m, s, advancePts);
            return last;
        }

        [TestMethod]
        [DataRow("-inf")]
        [DataRow(null)]
        [DataRow("")]
        [DataRow("abc")]
        [DataRow("nan")]
        public void ParseDb_InfAndGarbage_ReturnFloor(string? raw)
        {
            Assert.AreEqual(-60, AudioLevelMeterModel.ParseDb(raw));
        }

        [TestMethod]
        public void ParseDb_ClampsToZero()
        {
            Assert.AreEqual(0, AudioLevelMeterModel.ParseDb("3.2"));
            Assert.AreEqual(-23.41, AudioLevelMeterModel.ParseDb("-23.41"), 1e-9);
        }

        [TestMethod]
        public void GainDb_Volume100_IsZero_Muted_IsFloorOrLess()
        {
            Assert.AreEqual(0, AudioLevelMeterModel.GainDb(100, false), 1e-9);
            // mpv's software volume is cubic: amplitude = (volume / 100) ^ 3, so dB = 60 * log10(volume / 100)
            Assert.AreEqual(-18.06, AudioLevelMeterModel.GainDb(50, false), 0.05);
            Assert.AreEqual(6.84, AudioLevelMeterModel.GainDb(130, false), 0.05);
            Assert.IsTrue(AudioLevelMeterModel.GainDb(100, true) <= -60);
            Assert.IsTrue(AudioLevelMeterModel.GainDb(0, false) <= -60);
        }

        [TestMethod]
        public void Update_SteadyAudio_ConvergesToSourceLevel()
        {
            var s = new FakeSource();
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 5);
            Assert.AreEqual(-20, l, 0.5);
            Assert.AreEqual(-30, r, 0.5);
        }

        [TestMethod]
        public void Update_Paused_DecaysToFloor()
        {
            var s = new FakeSource();
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 5);
            s.Paused = true;
            var (l, r) = Run(m, s, 3);
            Assert.AreEqual(-60, l);
            Assert.AreEqual(-60, r);
        }

        [TestMethod]
        public void Update_AudioPtsStalled_DecaysToFloor()
        {
            var s = new FakeSource();
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 5);
            // Metadata is stale at -20 / -30, but the audio clock stopped advancing.
            var (l, r) = Run(m, s, 3, advancePts: false);
            Assert.AreEqual(-60, l);
            Assert.AreEqual(-60, r);
        }

        [TestMethod]
        public void Update_NoAudioClock_IsFloor()
        {
            var s = new FakeSource { AudioPts = null };
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 1, advancePts: false);
            Assert.AreEqual(-60, l);
            Assert.AreEqual(-60, r);
        }

        [TestMethod]
        public void Update_Muted_IsFloor()
        {
            var s = new FakeSource();
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 5);
            s.Mute = true;
            var (l1, r1) = Run(m, s, 1);
            Assert.IsTrue(l1 < -55 && r1 < -55, $"meter should be near the floor 1 s after muting, got {l1} / {r1}");
            var (l, r) = Run(m, s, 2);
            Assert.AreEqual(-60, l);
            Assert.AreEqual(-60, r);
        }

        [TestMethod]
        public void Update_VolumeScalesLevel()
        {
            var s = new FakeSource { Volume = 50 };
            var m = new AudioLevelMeterModel(s);
            var (l, _) = Run(m, s, 5);
            Assert.AreEqual(-20 - 18.06, l, 0.5);
        }

        [TestMethod]
        public void Update_MonoSource_BothBarsEqual()
        {
            var s = new FakeSource { Ch1 = "-18", Ch2 = null };
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 5);
            Assert.AreEqual(l, r);
            Assert.AreEqual(-18, l, 0.5);
        }

        [TestMethod]
        public void Update_AttackFasterThanDecay()
        {
            var s = new FakeSource { Ch1 = "-10", Ch2 = "-10" };
            var m = new AudioLevelMeterModel(s);
            var rise = Tick(m, s).L - AudioLevelMeterModel.FloorDb;
            Run(m, s, 5);
            s.Ch1 = "-inf";
            s.Ch2 = "-inf";
            var before = m.Update(TimeSpan.Zero).L;
            var fall = before - Tick(m, s).L;
            Assert.IsTrue(rise > fall, $"rise {rise} should exceed fall {fall}");
        }

        [TestMethod]
        public void Peaks_HoldThenFall()
        {
            var s = new FakeSource { Ch1 = "-10", Ch2 = "-10" };
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 5);
            var held = m.Peaks.L;
            Assert.AreEqual(-10, held, 0.5);

            s.Ch1 = "-inf";
            s.Ch2 = "-inf";
            Run(m, s, 0.4);
            Assert.AreEqual(held, m.Peaks.L, 0.01, "peak must hold for 0.5 s");

            Run(m, s, 1.1);
            Assert.IsTrue(m.Peaks.L < held - 5, $"peak {m.Peaks.L} should have fallen from {held}");
        }

        [TestMethod]
        public void Bar_FollowsSamplePeak_AndTickTouchesIt()
        {
            var s = new FakeSource { Peak1 = "-6", Peak2 = "-12" };
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 1);
            Assert.AreEqual(-6, l, 0.5, "bar uses the sample peak, not the lower RMS");
            Assert.AreEqual(-12, r, 0.5);
            Assert.AreEqual(l, m.Peaks.L, 0.01, "tick sits on the bar while the level is rising or steady");
            Assert.AreEqual(r, m.Peaks.R, 0.01);
        }

        [TestMethod]
        public void Tick_StaysAboveBarAfterALoudMoment()
        {
            var s = new FakeSource { Peak1 = "-6", Peak2 = "-6" };
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 1);
            s.Peak1 = s.Peak2 = "-40";
            var (l, _) = Run(m, s, 0.3);
            Assert.IsTrue(m.Peaks.L > l + 3, $"tick {m.Peaks.L} should hold above the falling bar {l}");
        }

        [TestMethod]
        public void Peak_MonoMirrorsChannelOne()
        {
            var s = new FakeSource { Ch2 = null, Peak1 = "-9", Peak2 = null };
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 1);
            Assert.AreEqual(-9, l, 0.5);
            Assert.AreEqual(-9, r, 0.5);
        }

        [TestMethod]
        public void Peak_AppliesVolume()
        {
            var s = new FakeSource { Peak1 = "-6", Peak2 = "-6", Volume = 50 }; // cubic: -18 dB
            var m = new AudioLevelMeterModel(s);
            var (l, _) = Run(m, s, 1);
            Assert.AreEqual(-24, l, 0.5);
            Assert.AreEqual(-24, m.Peaks.L, 0.5);
        }

        [TestMethod]
        public void AbsentPeakMetadata_FallsBackToRms()
        {
            var s = new FakeSource(); // Peak1/Peak2 null, RMS -20 / -30
            var m = new AudioLevelMeterModel(s);
            var (l, r) = Run(m, s, 1);
            Assert.AreEqual(-20, l, 1.5);
            Assert.AreEqual(-30, r, 1.5);
        }

        [TestMethod]
        public void Peak_SilenceAndPause_ReadFloorAfterFall()
        {
            var s = new FakeSource { Peak1 = "-3", Peak2 = "-3" };
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 1);
            s.Paused = true;
            Run(m, s, 4);
            Assert.AreEqual(-60, m.Peaks.L, 0.5);
        }

        [TestMethod]
        public void Reset_ReturnsToFloor()
        {
            var s = new FakeSource();
            var m = new AudioLevelMeterModel(s);
            Run(m, s, 5);
            m.Reset();
            Assert.AreEqual(-60, m.Peaks.L);
            Assert.AreEqual(-60, m.Peaks.R);
            s.Paused = true;
            var (l, r) = m.Update(Step);
            Assert.AreEqual(-60, l);
            Assert.AreEqual(-60, r);
        }
    }
}

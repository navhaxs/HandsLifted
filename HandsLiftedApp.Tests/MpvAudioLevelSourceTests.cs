using HandsLiftedApp.Core.Audio;

namespace HandsLiftedApp.Tests
{
    [TestClass]
    public class MpvAudioLevelSourceTests
    {
        // Shutdown sets Globals.MpvContextInstance to null before the context is disposed. The source resolves the
        // context on every read, so a poll that lands in that window gets safe fallbacks and never touches a handle
        // that is being destroyed.
        [TestMethod]
        public void NoContext_ReturnsSafeFallbacks()
        {
            var source = new MpvAudioLevelSource(() => null);

            Assert.IsTrue(source.Paused, "no context reads as paused (meter shows silence)");
            Assert.AreEqual(100, source.Volume);
            Assert.IsFalse(source.Mute);
            Assert.IsNull(source.AudioPts);
            Assert.IsNull(source.ChannelMetadata(1));
            Assert.IsNull(source.ChannelMetadata(2));
        }

        [TestMethod]
        public void FilterSpec_MeasuresRmsAndSamplePeak()
        {
            StringAssert.Contains(MpvAudioLevelSource.FilterSpec, "RMS_level");
            StringAssert.Contains(MpvAudioLevelSource.FilterSpec, "Peak_level");
            Assert.IsNull(new MpvAudioLevelSource(() => null).ChannelPeakMetadata(1));
        }

        [TestMethod]
        public void ContextProvider_IsAskedOnEveryRead()
        {
            var calls = 0;
            var source = new MpvAudioLevelSource(() =>
            {
                calls++;
                return null;
            });

            _ = source.Paused;
            _ = source.AudioPts;
            _ = source.ChannelMetadata(1);

            Assert.AreEqual(3, calls, "the context must not be captured once and reused");
        }
    }
}

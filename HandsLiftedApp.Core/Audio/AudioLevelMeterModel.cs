using System;
using System.Globalization;

namespace HandsLiftedApp.Core.Audio
{
    /// <summary>Where the meter model reads its raw values from (mpv in production, a fake in tests).</summary>
    public interface IAudioLevelSource
    {
        bool Paused { get; }

        /// <summary>mpv volume, 0-130 (100 = unity gain).</summary>
        double Volume { get; }

        bool Mute { get; }

        /// <summary>Position of the audio clock in seconds; null when there is no audio playing.</summary>
        double? AudioPts { get; }

        /// <summary>Raw level metadata string for channel 1 or 2 (e.g. "-23.41", "-inf"); null when absent.</summary>
        string? ChannelMetadata(int channel);

        /// <summary>Raw sample-peak metadata string for channel 1 or 2; null when absent (the meter then uses its level).</summary>
        string? ChannelPeakMetadata(int channel) => null;
    }

    /// <summary>
    /// Turns raw per-channel dB metadata into the displayed, smoothed L/R levels. UI-free. Shows what leaves mpv:
    /// volume and mute are applied, and a paused or stalled stream reads as silence (mpv keeps the last metadata).
    /// </summary>
    public sealed class AudioLevelMeterModel
    {
        public const double FloorDb = -60;
        public const double CeilingDb = 0;

        private const double AttackSeconds = 0.030;
        private const double DecaySeconds = 0.300;
        private const double PeakHoldSeconds = 0.5;
        private const double PeakFallDbPerSecond = 20;

        // The audio clock moves in buffer-sized steps, so a poll can see it unchanged while audio is fine.
        private const double StallGraceSeconds = 0.25;

        // Below this the exponential tail is snapped to the floor so silence reads as exactly the floor.
        private const double SnapDb = 0.1;

        private readonly IAudioLevelSource _source;
        private double _levelL = FloorDb, _levelR = FloorDb;
        private double _peakL = FloorDb, _peakR = FloorDb;
        private double _holdL, _holdR;
        private double? _lastPts;
        private double _stalledSeconds;

        public AudioLevelMeterModel(IAudioLevelSource source)
        {
            _source = source;
        }

        public (double L, double R) Peaks => (_peakL, _peakR);

        public void Reset()
        {
            _levelL = _levelR = FloorDb;
            _peakL = _peakR = FloorDb;
            _holdL = _holdR = 0;
            _lastPts = null;
            _stalledSeconds = 0;
        }

        /// <summary>Raw mpv metadata to a dB value in [FloorDb, 0]; anything unusable (null, "-inf", garbage) is the floor.</summary>
        public static double ParseDb(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return FloorDb;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var db)) return FloorDb;
            if (!double.IsFinite(db)) return FloorDb;
            return Math.Clamp(db, FloorDb, CeilingDb);
        }

        /// <summary>
        /// Gain mpv applies after the filter. mpv's software volume is cubic (amplitude = (volume/100)^3, per mpv's
        /// "audio: make softvol scale cubic" change; not measured here), so dB = 60*log10(volume/100). Muted or
        /// volume 0 is silence.
        /// </summary>
        public static double GainDb(double volume, bool mute)
        {
            if (mute || volume <= 0) return -200;
            return 60 * Math.Log10(volume / 100.0);
        }

        public (double L, double R) Update(TimeSpan dt)
        {
            var seconds = Math.Max(0, dt.TotalSeconds);
            var active = IsAudioFlowing(seconds);

            double targetL = FloorDb, targetR = FloorDb;
            double peakInL = FloorDb, peakInR = FloorDb;
            var hasPeakL = false;
            var hasPeakR = false;
            if (active)
            {
                var gain = GainDb(_source.Volume, _source.Mute);
                var meta1 = _source.ChannelMetadata(1);
                var meta2 = _source.ChannelMetadata(2) ?? meta1; // mono: mirror channel 1
                targetL = Target(ParseDb(meta1), gain);
                targetR = Target(ParseDb(meta2), gain);

                var peak1 = _source.ChannelPeakMetadata(1);
                var peak2 = _source.ChannelPeakMetadata(2) ?? peak1;
                if (peak1 != null)
                {
                    hasPeakL = true;
                    peakInL = Target(ParseDb(peak1), gain);
                }

                if (peak2 != null)
                {
                    hasPeakR = true;
                    peakInR = Target(ParseDb(peak2), gain);
                }
            }

            _levelL = Smooth(_levelL, targetL, seconds);
            _levelR = Smooth(_levelR, targetR, seconds);
            // The tick shows the sample peak (it jumps up at once, holds, then falls) and never sits below the bar.
            UpdatePeak(ref _peakL, ref _holdL, hasPeakL ? Math.Max(_levelL, peakInL) : _levelL, seconds);
            UpdatePeak(ref _peakR, ref _holdR, hasPeakR ? Math.Max(_levelR, peakInR) : _levelR, seconds);
            return (_levelL, _levelR);
        }

        private bool IsAudioFlowing(double seconds)
        {
            var pts = _source.AudioPts;
            if (pts is null)
            {
                _lastPts = null;
                _stalledSeconds = 0;
                return false;
            }

            if (_lastPts is null || pts != _lastPts)
                _stalledSeconds = 0;
            else
                _stalledSeconds += seconds;
            _lastPts = pts;

            return !_source.Paused && _stalledSeconds < StallGraceSeconds;
        }

        private static double Target(double rawDb, double gainDb)
        {
            if (rawDb <= FloorDb) return FloorDb; // silence stays silence, whatever the gain
            return Math.Clamp(rawDb + gainDb, FloorDb, CeilingDb);
        }

        private static double Smooth(double level, double target, double seconds)
        {
            var tau = target > level ? AttackSeconds : DecaySeconds;
            level += (target - level) * (1 - Math.Exp(-seconds / tau));
            return level < FloorDb + SnapDb ? FloorDb : level;
        }

        private static void UpdatePeak(ref double peak, ref double hold, double level, double seconds)
        {
            if (level >= peak)
            {
                peak = level;
                hold = 0;
                return;
            }

            hold += seconds;
            if (hold > PeakHoldSeconds)
                peak = Math.Max(level, peak - PeakFallDbPerSecond * seconds);
        }
    }
}

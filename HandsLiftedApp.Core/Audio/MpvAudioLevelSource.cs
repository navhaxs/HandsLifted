using System;
using System.Text.Json;
using LibMpv.Client;

namespace HandsLiftedApp.Core.Audio
{
    /// <summary>
    /// <see cref="IAudioLevelSource"/> over the shared video <see cref="MpvContext"/>. Levels come from an
    /// <c>astats</c> audio filter (<see cref="FilterSpec"/>, set once as the context's <c>af</c> option at startup)
    /// whose per-channel RMS is published in the JSON map <c>af-metadata/meter</c> (key <c>lavfi.astats.N.RMS_level</c>).
    /// Every getter swallows mpv errors (no file, no audio track, disposed context) and returns a safe value.
    /// </summary>
    public sealed class MpvAudioLevelSource : IAudioLevelSource
    {
        public const string FilterLabel = "meter";

        public const string FilterSpec =
            "@" + FilterLabel + ":lavfi=[astats=metadata=1:reset=1:measure_perchannel=RMS_level+Peak_level:measure_overall=none]";

        // Asked on every read (not captured once): shutdown nulls Globals.MpvContextInstance before it disposes the
        // context, and a context that is being destroyed must not be touched by a poll that lands in that window.
        private readonly Func<MpvContext?> _context;

        public MpvAudioLevelSource(Func<MpvContext?> context)
        {
            _context = context;
        }

        public bool Paused => TryGet(c => c.GetPropertyFlag("pause"), true);

        public double Volume => TryGet(c => c.GetPropertyDouble("volume"), 100);

        public bool Mute => TryGet(c => c.GetPropertyFlag("mute"), false);

        public double? AudioPts => TryGet<double?>(c => c.GetPropertyDouble("audio-pts"), null);

        // mpv publishes the filter's metadata as one JSON map: {"lavfi.astats.1.RMS_level":"-32.1", ...}. The map is
        // read whole: asking mpv for a dotted sub-key ("af-metadata/meter/lavfi.astats.1.RMS_level") hangs the
        // process (found in the spike), so the key is looked up here instead.
        public string? ChannelMetadata(int channel) => Stat(channel, "RMS_level");

        public string? ChannelPeakMetadata(int channel) => Stat(channel, "Peak_level");

        private string? Stat(int channel, string stat) =>
            TryGet<string?>(c =>
            {
                var json = c.GetPropertyString($"af-metadata/{FilterLabel}");
                if (string.IsNullOrEmpty(json)) return null;
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty($"lavfi.astats.{channel}.{stat}", out var value)
                       && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
            }, null);

        private T TryGet<T>(Func<MpvContext, T> read, T fallback)
        {
            try
            {
                var ctx = _context();
                return ctx == null ? fallback : read(ctx);
            }
            catch (MpvException)
            {
                return fallback;
            }
            catch (ObjectDisposedException)
            {
                return fallback;
            }
            catch (JsonException)
            {
                return fallback;
            }
        }
    }
}

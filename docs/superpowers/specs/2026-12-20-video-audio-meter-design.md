# Video audio level meter on LivePane - short design

## Intent and why
When a video slide is live and the picture is dark, the operator cannot tell whether playback is running. A
stereo level meter in the LivePane video controls shows that the media PC is decoding and sending audio. It also
helps the sound engineer with signal-flow troubleshooting ("is the signal leaving the playback PC?").

## Goals
- Stereo (L/R) meter that moves while a video slide plays audio, flat when silent, paused, stopped or muted.
- Shows what leaves mpv: the displayed level includes mpv `volume` (0-130) and `mute`.

## Non-goals
- Not a measurement of the real output device (no WASAPI loopback; the user confirmed "the file is decoding
  audio" is enough). A wrong output device or a muted desk will not show.
- No always-visible meter when no video is live; no meter for motion backgrounds (`aid=no`), stage display or
  projector window; no recording, no loudness (LUFS) metering.

## Anti-goals
- A meter that keeps moving while muted (would falsely say "signal is being sent").
- Any change to the shared `MpvContext` setup that disturbs video playback or the primary/secondary
  `SoftwareVideoView` model.

## Constraints
- One shared context, `Globals.Instance.MpvContextInstance` (video slides only; never the motion context).
- UI thread only for bindings; mpv events arrive on a worker thread.
- Meter must stop work (timer/observer) when the slide is left or disposed (`VideoSlideInstance.Dispose`).

## Approaches considered
1. **Meter inside `VideoSlideControlView` (chosen).** Appears only while a video slide is live, where it is
   needed; no new permanent space in LivePane.
2. Always-visible strip on LivePane. Also shows "nothing playing", but costs permanent space in a tight pane for
   something rarely used. Rejected for now; can be added later on top of the same data path.
3. WASAPI loopback (NAudio). Meters real output but Windows-only, picks up other apps' audio, new dependency.
   Rejected (not needed).

## Design
- **Data path:** add an `astats` audio filter (`af=lavfi=[astats=metadata=1:reset=1:measure_perchannel=...]`)
  on the shared context; read per-channel RMS/peak from the filter metadata property. Prefer
  observing the property; fall back to a ~20 Hz poll if the LibMpv wrapper cannot deliver node-format
  properties. A short spike decides observe vs poll first.
- **`VideoSlideInstance`:** exposes `LevelL` / `LevelR` (dB, clamped -60..0 for display), computed from the
  filter values plus the current `volume`/`mute` gain; smoothed with fast attack / slow decay; reset to the floor
  on leave, pause, stop, end-of-file. Raises property changed on the UI thread.
- **Control:** a small `AudioLevelMeter` control (two bars, -60..0 dB, green / yellow / red near 0 dBFS, short
  peak hold) placed under the seek slider in `VideoSlideControlView`, bound to `LevelL`/`LevelR`.
- **Filter lifetime:** installed once when the context is created or on first video load, never by restarting
  rendering (`StartSoftwareRendering` stays untouched).

```
 Speaker Interview.mp4
 00:12 / 03:40            -03:28
 [======o----------------------]
 L |||||||||........
 R ||||||||.........   [>][#]  [vol---] [spk]
```

## Tests
- Pure unit tests for the dB math (gain from volume/mute, clamp, smoothing, peak hold) in `HandsLiftedApp.Tests`.
- Headless UI test: the meter control renders bars for given levels (screenshot read, per project rules).
- Live check with `tools\devtools.ps1`: play a real video, watch the meter move; mute and see it drop.

## Left to the builder
- Exact `astats` options, metadata key names, and observe-vs-poll (after the spike).
- Smoothing time constants, colour thresholds, bar styling to match the existing control.
- Mono sources: show the same level on both bars (my call; confirm while building).

## My calls (not discussed)
- Scale -60..0 dB; stereo bars; mono mirrored to both bars.
- Smoothing and peak hold behave like a normal meter.

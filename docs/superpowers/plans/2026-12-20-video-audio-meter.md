# Video Audio Level Meter Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show a stereo L/R audio level meter in LivePane's video controls so the operator and sound engineer can see that the playback PC is decoding and sending audio.

**Architecture:** An mpv `astats` audio filter on the shared video `MpvContext` publishes per-channel dB metadata. A UI-free `AudioLevelMeterModel` (fed by an `IAudioLevelSource`) turns it into smoothed, gain-adjusted, stale-safe levels. `VideoSlideInstance` polls the model on a UI timer and exposes `LevelL`/`LevelR`; a new `AudioLevelMeter` control inside `VideoSlideControlView` draws them.

**Tech Stack:** Avalonia 12, ReactiveUI, LibMpv wrapper (`MpvContext`), MSTest (`HandsLiftedApp.Tests`, `HandsLiftedApp.UiTests`).

**Spec:** `docs/superpowers/specs/2026-12-20-video-audio-meter-design.md`

## Global Constraints

- Meter scale is -60 to 0 dB (`AudioLevelMeterModel.FloorDb = -60`, ceiling 0); stereo L/R; a mono source shows the same level on both bars.
- Displayed level includes mpv `volume` (0-130) and `mute`: muted gives the floor.
- Only the shared `Globals.Instance.MpvContextInstance` is touched. Never the motion-background context; never call `StartSoftwareRendering`.
- UI thread only for bindings; the poll timer is a `DispatcherTimer`, stopped on `OnLeaveSlide` and `Dispose`.
- Serilog `Log.*` messages use "-" never an em dash.
- Run tests with `tools\test.ps1` (never bare `dotnet test`). Never `find`/`grep` via shell. Work only inside the worktree `.claude\worktrees\video-audio-meter`.
- Not in scope: always-visible LivePane strip, projector/stage meters, WASAPI, LUFS.

## Review Focus

1. Paused video: meter drops to the floor (mpv keeps the last astats metadata when no frames flow).
2. Audio stalls while the file keeps "playing" (stale metadata): meter must not freeze at its last level; `audio-pts` not advancing means floor.
3. Mute or volume 0 while audio plays: floor.
4. `-inf` / missing / unparsable metadata (silence, mono, file without audio track): floor, never an exception or NaN reaching the UI.
5. Slide left or disposed while the timer runs: timer stops, levels reset to floor, no mpv call on a disposed context.

## File Structure

- Create `HandsLiftedApp.Core/Audio/AudioLevelMeterModel.cs` - pure model: dB parse, gain, smoothing, peak hold, stale handling; also `IAudioLevelSource`.
- Create `HandsLiftedApp.Core/Audio/MpvAudioLevelSource.cs` - `IAudioLevelSource` over `MpvContext`; owns the filter spec constant.
- Create `HandsLiftedApp.Core/Controls/AudioLevelMeter.cs` - code-only Avalonia control that draws two bars.
- Modify `HandsLiftedApp.Core/Globals.cs` (~line 83) - install the filter on the video context.
- Modify `HandsLiftedApp.Core/Models/RuntimeData/Slides/VideoSlideInstance.cs` - `LevelL`/`LevelR`, poll timer.
- Modify `HandsLiftedApp.Core/Views/ContentControl/VideoSlideControlView.axaml` - host the meter under the seek slider.
- Create `HandsLiftedApp.Tests/AudioLevelMeterModelTests.cs`, `HandsLiftedApp.UiTests/AudioLevelMeterUiTests.cs`.

---

### Task 1: `AudioLevelMeterModel` (pure logic)

**Files:**
- Create: `HandsLiftedApp.Core/Audio/AudioLevelMeterModel.cs`
- Test: `HandsLiftedApp.Tests/AudioLevelMeterModelTests.cs`

**Interfaces:**
- Produces:
  - `interface IAudioLevelSource { bool Paused { get; } double Volume { get; } bool Mute { get; } double? AudioPts { get; } string? ChannelMetadata(int channel); }` (channel 1 or 2; returns the raw mpv metadata string such as `"-23.41"`, `"-inf"`, or null when absent).
  - `sealed class AudioLevelMeterModel { public const double FloorDb = -60; public AudioLevelMeterModel(IAudioLevelSource source); public (double L, double R) Update(TimeSpan dt); public (double L, double R) Peaks { get; } public void Reset(); public static double ParseDb(string? raw); public static double GainDb(double volume, bool mute); }`
  - `ParseDb` returns `FloorDb` for null, empty, `"-inf"`, `"nan"`, garbage; otherwise clamps to `[FloorDb, 0]`.

- [ ] **Step 1: Write failing tests** in `AudioLevelMeterModelTests` using a `FakeSource : IAudioLevelSource` with settable fields. Names and key assertions:
  - `ParseDb_InfAndGarbage_ReturnFloor`: `"-inf"`, `null`, `""`, `"abc"`, `"nan"` all equal `-60`.
  - `ParseDb_ClampsToZero`: `"3.2"` returns `0`.
  - `GainDb_Volume100_IsZero_Muted_IsFloorOrLess`: `GainDb(100,false)==0`; `GainDb(50,false)` is about `-6.02` (tolerance 0.05); `GainDb(130,false)` is about `+2.28`; `GainDb(100,true) <= -60`; `GainDb(0,false) <= -60`.
  - `Update_SteadyAudio_ConvergesToSourceLevel`: source ch1 `"-20"`, ch2 `"-30"`, volume 100, `AudioPts` increments 0.05 each call, call `Update(50ms)` 100 times; L within 0.5 of `-20`, R within 0.5 of `-30`.
  - `Update_Paused_DecaysToFloor` (Review Focus 1): steady audio, then `Paused=true`; after 3 s of updates both `== -60`.
  - `Update_AudioPtsStalled_DecaysToFloor` (Review Focus 2): metadata keeps `"-20"` but `AudioPts` stays constant; after 3 s both `== -60`.
  - `Update_Muted_IsFloor` (Review Focus 3): steady audio then `Mute=true`; after 1 s both `== -60`.
  - `Update_MonoSource_BothBarsEqual`: ch2 returns null, ch1 `"-18"`; L equals R.
  - `Update_AttackFasterThanDecay`: from floor, one 50 ms step to `-10` rises by more than one 50 ms step falls from `-10` to silence.
  - `Peaks_HoldThenFall`: peak stays at the max for 0.5 s after the level drops, then falls toward the level.
  - `Reset_ReturnsToFloor`.

- [ ] **Step 2: Run to verify failure**

Run: `tools\test.ps1 -Project Tests -Filter AudioLevelMeterModel`
Expected: FAIL (type not defined / build error).

- [ ] **Step 3: Implement `AudioLevelMeterModel` and `IAudioLevelSource`** in `HandsLiftedApp.Core/Audio/AudioLevelMeterModel.cs` (namespace `HandsLiftedApp.Core.Audio`). Approach: per `Update`, if `Paused`, or `AudioPts` is null, or `AudioPts` has not advanced since the previous call, the target is `FloorDb` for both channels; otherwise target = `ParseDb(ChannelMetadata(n)) + GainDb(Volume, Mute)` clamped to `[FloorDb, 0]`, with ch2 falling back to ch1 when null. Smooth with exponential attack (~30 ms time constant) and decay (~300 ms); peak hold 0.5 s then fall at 20 dB/s. `GainDb` is `20*log10(volume/100)` and `FloorDb` when muted or volume <= 0 (the mpv volume law is confirmed in Task 2; adjust the formula and its test there if the measured drop differs).

- [ ] **Step 4: Run to verify pass**

Run: `tools\test.ps1 -Project Tests -Filter AudioLevelMeterModel`
Expected: PASS, 0 failures.

- [ ] **Step 5: Commit**

```bash
git add HandsLiftedApp.Core/Audio/AudioLevelMeterModel.cs HandsLiftedApp.Tests/AudioLevelMeterModelTests.cs
git commit -m "feat: AudioLevelMeterModel for the video level meter"
```

---

### Task 2: mpv filter and `MpvAudioLevelSource` (includes the spike)

**Files:**
- Create: `HandsLiftedApp.Core/Audio/MpvAudioLevelSource.cs`
- Modify: `HandsLiftedApp.Core/Globals.cs` (after `SetPropertyString("vo", "libmpv")`, ~line 83)

**Interfaces:**
- Consumes: `IAudioLevelSource` (Task 1); `MpvContext.GetPropertyString/GetPropertyFlag/GetPropertyDouble/SetPropertyString`.
- Produces: `sealed class MpvAudioLevelSource : IAudioLevelSource { public const string FilterLabel = "meter"; public const string FilterSpec; public MpvAudioLevelSource(MpvContext ctx); }`. Every getter catches `MpvException` and returns a safe value (`Paused=true`, `AudioPts=null`, metadata null), so a missing audio track or disposed context never throws.

- [ ] **Step 1: Implement `MpvAudioLevelSource`.** `FilterSpec` is `@meter:lavfi=[astats=metadata=1:reset=1:measure_perchannel=RMS_level:measure_overall=none]`. `ChannelMetadata(n)` reads `af-metadata/meter/lavfi.astats.{n}.RMS_level` via `GetPropertyString`; `AudioPts` reads `audio-pts` (double); `Paused` reads `pause`; `Volume` reads `volume`; `Mute` reads `mute`.
- [ ] **Step 2: Install the filter** in `Globals.OnStartup` right after the `vo` line: `MpvContextInstance.SetPropertyString("af", MpvAudioLevelSource.FilterSpec);`. This stays inside the existing try block so a failure is logged by the existing handler.
- [ ] **Step 3: Spike - verify on a real video with sound.** Temporarily add a `Log.Information` of `ChannelMetadata(1)`, `ChannelMetadata(2)`, `AudioPts`, `Volume` once per second from `VideoSlideInstance.PlayFromStart`'s continuation (do not commit this logging). Run `tools\devtools.ps1 start` (throw-away profile; add a video with sound to a playlist), play it, then `tools\devtools.ps1 get "/logs?level=Information"`. Record in the commit message:
  - the exact metadata key names that return values (fix `ChannelMetadata` if `af-metadata/...` or the `lavfi.astats.N.RMS_level` key differs; if the node property cannot be read, fall back to reading `af-metadata/meter` as a map string and parsing it);
  - the dB change when the app volume goes from 100 to 50 (expect about -6 dB if the mpv law is linear amplitude; if not, correct `GainDb` and its test in Task 1);
  - that the values stop changing on pause (confirms the stale handling is needed).
  Poll (Task 4) is the chosen path; observing the property is not planned.
- [ ] **Step 4: Verify video still plays** (picture and sound) with the filter installed, and the motion background still runs. Remove the temporary logging.
- [ ] **Step 5: Commit**

```bash
git add HandsLiftedApp.Core/Audio/MpvAudioLevelSource.cs HandsLiftedApp.Core/Globals.cs
git commit -m "feat: install astats level filter on the video mpv context"
```

---

### Task 3: `AudioLevelMeter` control

**Files:**
- Create: `HandsLiftedApp.Core/Controls/AudioLevelMeter.cs`
- Test: `HandsLiftedApp.UiTests/AudioLevelMeterUiTests.cs`

**Interfaces:**
- Produces: `class AudioLevelMeter : Control` with styled properties `LevelL`, `LevelR`, `PeakL`, `PeakR` (all `double`, dB, `-60..0`; default `-60`). Height 18 DIP total (two 7 DIP bars with a 2 DIP gap), stretches horizontally. Bar colour by dB: green below -18, yellow -18 to -6, red above -6. A peak tick is drawn at `PeakL`/`PeakR`. Properties affect render only (`AffectsRender`). No dependency on Core types, so it can live in Core's `Controls` folder alone.

- [ ] **Step 1: Write failing headless test** `AudioLevelMeterUiTests.Meter_DrawsBarsProportionalToLevel` in `HeadlessSession.Run`: host a 300 DIP wide `AudioLevelMeter` in a window, set `LevelL=-30, LevelR=-60`, render, and assert the L bar's lit pixel width is about half the control width (-30 on a -60..0 scale, tolerance 4 px) and the R bar has no lit pixels. Second test `Meter_RedAtTop`: `LevelL=-1` has red pixels at the right end of the L bar. Save a screenshot via `UiTestHelpers`' `Screenshot` and read it.
- [ ] **Step 2: Run to verify failure**

Run: `tools\test.ps1 -Project UiTests -Filter AudioLevelMeter`
Expected: FAIL (type not found).

- [ ] **Step 3: Implement `AudioLevelMeter`** in `HandsLiftedApp.Core/Controls/AudioLevelMeter.cs` (namespace `HandsLiftedApp.Core.Controls`; check the folder's sibling controls for the namespace they use). Override `Render(DrawingContext)`; a dark track rect per channel, a lit rect to `x = (db + 60) / 60 * width`, coloured in three segments.
- [ ] **Step 4: Run to verify pass**, then read the screenshot in `HandsLiftedApp.UiTests/bin/Debug/net10.0/screenshots/`.

Run: `tools\test.ps1 -Project UiTests -Filter AudioLevelMeter`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add HandsLiftedApp.Core/Controls/AudioLevelMeter.cs HandsLiftedApp.UiTests/AudioLevelMeterUiTests.cs
git commit -m "feat: AudioLevelMeter control"
```

---

### Task 4: Wire into `VideoSlideInstance` and `VideoSlideControlView`

**Files:**
- Modify: `HandsLiftedApp.Core/Models/RuntimeData/Slides/VideoSlideInstance.cs`
- Modify: `HandsLiftedApp.Core/Views/ContentControl/VideoSlideControlView.axaml` (after the seek `Slider`, line ~34)
- Test: `HandsLiftedApp.Tests/AudioLevelMeterModelTests.cs` (one extra test) and `HandsLiftedApp.UiTests/AudioLevelMeterUiTests.cs`

**Interfaces:**
- Consumes: `AudioLevelMeterModel`, `MpvAudioLevelSource` (Tasks 1-2), `AudioLevelMeter` (Task 3).
- Produces on `VideoSlideInstance`: `double LevelL`, `double LevelR`, `double PeakL`, `double PeakR` (reactive, UI-thread raised, default `AudioLevelMeterModel.FloorDb`).

- [ ] **Step 1: Write failing test** `VideoSlideControlView_ContainsMeterBoundToSlide` (UiTests): create the view with a DataContext whose `LevelL` is set, and assert an `AudioLevelMeter` exists in its visual tree with `LevelL` equal to the value. Because `VideoSlideInstance` needs an mpv context to get a source, construct it with no context (`Globals.Instance.MpvContextInstance == null` in headless) and set the level properties directly through an internal setter (`internal void SetLevelsForTest(double l, double r)`, with `InternalsVisibleTo` already used by the test projects; check and add if missing).
- [ ] **Step 2: Run to verify failure**

Run: `tools\test.ps1 -Project UiTests -Filter VideoSlideControlView_ContainsMeter`
Expected: FAIL.

- [ ] **Step 3: Implement in `VideoSlideInstance`.** A private `DispatcherTimer` (50 ms) created in `OnEnterSlide` (only when `_subscribedContext != null`), calling `_model.Update(dt)` and raising changed for the four properties; stopped and levels reset in `OnLeaveSlide` and `Dispose`. Build `_model` from `new MpvAudioLevelSource(Context)` in the constructor when the context exists. Timer tick must not call mpv after `Dispose`.
- [ ] **Step 4: Add the meter to `VideoSlideControlView.axaml`** under the seek slider: `<controls:AudioLevelMeter Margin="0,4" LevelL="{Binding LevelL}" LevelR="{Binding LevelR}" PeakL="{Binding PeakL}" PeakR="{Binding PeakR}" />` with the `controls` xmlns for `HandsLiftedApp.Core.Controls`. The view keeps `x:DataType="slides:VideoSlideInstance"` (compiled bindings).
- [ ] **Step 5: Run all affected tests, then the whole suite**

Run: `tools\test.ps1 -Project UiTests -Filter AudioLevelMeter` then `tools\test.ps1`
Expected: PASS, 0 failures.

- [ ] **Step 6: Commit**

```bash
git add HandsLiftedApp.Core HandsLiftedApp.UiTests HandsLiftedApp.Tests
git commit -m "feat: audio level meter in the LivePane video controls"
```

---

### Task 5: Live verification (no code unless a bug is found)

- [ ] **Step 1:** `tools\devtools.ps1 start`, add a video that has sound, put it live. Take `tools\devtools.ps1 shot` and read it: bars move with the audio, L/R differ on a stereo file.
- [ ] **Step 2:** Mute: bars drop to the floor within about a second. Unmute: bars return. Pause: bars drop. Stop: bars at the floor. Volume 130 on loud audio can reach red.
- [ ] **Step 3:** Leave the slide (next slide): meter gone with the control, no errors in `tools\devtools.ps1 get "/logs?level=Warning"`.
- [ ] **Step 4:** Play a video with no audio track: bars stay at the floor, no warnings.
- [ ] **Step 5:** `tools\devtools.ps1 stop`. Report what was and wasn't verified (a running projector and real output are not needed here).

## Self-Review

- **Spec coverage:** meter stereo/-60..0 (T1, T3); volume and mute applied (T1); mono mirrored (T1); filter on the shared video context only (T2); observe-vs-poll spike resolved to poll, in T2 (T4 uses the poll timer); control placement under the seek bar (T4); timer stops on leave and dispose (T4, Review Focus 5); tests in `HandsLiftedApp.Tests`, UiTests and live check (T1, T3, T4, T5).
- **Types:** `IAudioLevelSource.ChannelMetadata(int)` and `AudioLevelMeterModel.Update(TimeSpan) -> (double L, double R)` are used with the same names in T2 and T4. `FloorDb` is the single floor constant.
- **Known uncertainty:** the exact `af-metadata` key path and the mpv volume law are checked in the T2 spike; T1's `GainDb` test is adjusted there if needed.

# Real HandsLiftedApp.Rendering in WASM: spike results (2026-12-04)

Setup: `HandsLiftedApp.Rendering` (unchanged, project reference) + `SkiaSharp.NativeAssets.WebAssembly` 3.119.4, .NET 10 `Microsoft.NET.Sdk.WebAssembly`,
`WasmBuildNative=true`, interpreter (no AOT), Release publish, Chromium in the Claude browser pane. Fonts: Arial (4 files) fed through a custom
`IFontProvider` using `SKTypeface.FromData`; images through an in-memory `IAssetSource`. The 15 golden scenarios are rebuilt in `Program.cs`
(copied from `SlideGoldenImageTests`) and compared in the page with the committed `Golden/*.png`.

Run: `dotnet publish -c Release` in this folder, `node ../serve.mjs 8123`, open http://127.0.0.1:8123/ (`window.spikeResults` holds the numbers).

## Findings

- **The real library compiles, trims and runs in WASM with no code changes**: Rendering + Serilog + SkiaSharp all work, including song,
  title, scripture, custom-slide, image backgrounds, transitions and thumbnails. Runtime fonts and the asset seam both work in the browser.
- **Layout parity holds**: same line wraps, same autofit size as the golden images (checked by eye on song-wrapped, song-autofit, scripture).
- **Pixels do not match the goldens within the desktop tolerance** (0.2% of pixels): 11 of 15 scenarios differ by 0.5-2.9% (max channel diff
  ~220, i.e. anti-aliasing edge pixels). Only 0.04-1.9% differ by more than 96 per channel. Identical or near-identical: null-theme, title,
  image-bg custom slide, transition. Consistent with the earlier spike (Windows rasteriser vs FreeType): golden images are per-platform.
  A WASM golden set (or a larger tolerance plus a structural check) is needed if WASM output is to be tested in CI.
- **Size** (published, brotli/gzip available): dotnet.native.wasm 6.3 MB raw / 1.8 MB brotli, CoreLib 1.1 MB raw / 0.36 MB brotli,
  Rendering dll 55 KB, SkiaSharp.wasm 81 KB, Serilog 50 KB. Whole wwwroot 14 MB on disk including .br/.gz copies. Not AOT.
- **Timing** (warm, 1920x1080, ms): runtime start 165-300, `Init` (fonts + 3 PNG encodes) 126-230; spec build 1-6 (46-150 for the custom
  slides, which decode images); draw 50-130 for typical song slides, 450-520 for autofit and image-background slides, 10 for a 320 px thumbnail.
  Draw time is the weak point: the shadow blur at full size and per-draw image decoding dominate. Not investigated further.

## Not done / caveats

- Not AOT, no Web Worker, no mobile browser, no comparison of spec JSON native-vs-WASM (only visual layout).
- Bold/italic come from real Arial files; a theme asking for another family would need that font supplied.
- The previous spike's worktree and branch had disappeared, so this was rebuilt from scratch; the earlier numbers in the brainstorm summary are not reproduced here.

## 0e: `HandsLiftedApp.Data` in the browser (phase 2 task 0, timeboxed)

`DataProbe.cs` (`[JSExport] DataProbe.Run`) runs each step in its own try/catch; `main.js` puts the text in `window.spikeResults.dataProbe`.
Same trimmed publish as above, plus a `ProjectReference` to Data (`UseSystemResourceKeys=false` so messages are readable).

| Step | Result |
|---|---|
| Data project loads, `ArgbColor`, `SongStanza` default colour | ok (`#ffc6e3ff`) |
| `ReactiveObject` (`BaseSlideTheme` with its `WhenAnyValue`/`ToProperty`/`ObserveOn` pipelines) | **ok, but only after two fixes below** |
| `PropertyChanged` raised from `RaiseAndSetIfChanged` | ok (`FontSize`, `LineHeight`) |
| Building a `ThemeSnapshot` from the Data model and rendering a song slide with `SongSlideSpecBuilder` | ok, 1920x1080 |
| `XmlSerializer` on `BaseSlideTheme` | **fails** |
| Newtonsoft with `[JsonConverter(typeof(XmlColorJsonConverter))]` | **fails** |

Findings:

1. **Plain ReactiveUI works in WASM once told how.** (a) It throws "ReactiveUI has not been initialized" until `RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp()` runs
   (the desktop gets this from `ReactiveUI.Avalonia`'s `UseReactiveUI`). (b) The default schedulers make `ObserveOn` start a thread
   (`ObserveOnObserverLongRunning` -> `Thread.Start` -> `PlatformNotSupportedException`: the browser build has no threads). Setting
   `RxSchedulers.MainThreadScheduler` and `TaskpoolScheduler` to `ImmediateScheduler.Instance` fixes it. So the web host needs a small init
   step, and anything in Data that expects to hop threads will run inline there. The "drop ReactiveUI from Data" question is therefore **not forced**.
2. **Reflection-created types lose their constructors in the published WASM build.** `XmlSerializer` ("XmlColor ... does not have a parameterless
   constructor") and Newtonsoft ("No parameterless constructor defined for XmlColorJsonConverter") both fail, and a direct
   `Activator.CreateInstance(typeof(XmlColor))` throws `MissingMethodException`, although the constructor is in the source and works on the desktop.
   Not fixed by `TrimMode=partial`, `TrimmerRootAssembly`, `TrimmerRootDescriptor` with `preserve="all"` for Data and Rendering, or
   `[DynamicDependency(All, ...)]`. `PublishTrimmed=false` does not boot at all (the runtime throws during `mono_wasm_load_runtime`), so trimming cannot simply be turned off.
   Types created with `new` in code (e.g. `BaseSlideTheme`, `SongStanza`) are fine. Cause not found.
3. **Implication:** XML playlist loading (`XmlSerializer` over the Data graph) and Newtonsoft-based app-state JSON cannot be assumed to work in the
   browser. Phase 2 reads/writes JSON from PocketBase, so the likely route is source-generated `System.Text.Json` (or hand-written mappers) for the
   portal contract, not these serializers. **That is a decision for the user, not made here.**
4. Size: with `TrimMode=partial` and Data/ReactiveUI/Newtonsoft/System.Private.Xml rooted, `_framework` grew from 58 MB to 109 MB on disk (includes
   `.br`/`.gz` copies); not tuned.

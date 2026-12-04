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

## 0e: `HandsLiftedApp.Data` in the browser (phase 2 task 0)

`DataProbe.cs` (`[JSExport] DataProbe.Run`) runs each step in its own try/catch; `main.js` puts the text in `window.spikeResults.dataProbe`.

**Result: all 9 steps pass** with the real Data model in the trimmed, non-AOT publish: ReactiveUI init, `BaseSlideTheme` construction (its `WhenAnyValue`/`ToProperty`/`ObserveOn` pipelines),
property-changed notifications, `XmlSerializer` write and read of a theme, Newtonsoft with `XmlColorJsonConverter`, `ArgbColor` maths, and building a `ThemeSnapshot` from the model and rendering a song slide.

What it needed (three things):

1. **ReactiveUI init + immediate schedulers.** Plain ReactiveUI throws "has not been initialized" until `RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp()` runs (the desktop gets this from
   `ReactiveUI.Avalonia`), and its default schedulers make `ObserveOn` start a thread (`PlatformNotSupportedException`, the browser has no threads). Set `RxSchedulers.MainThreadScheduler` and
   `TaskpoolScheduler` to `ImmediateScheduler.Instance`. Anything in Data that expects to hop threads therefore runs inline in the browser. So "drop ReactiveUI from Data" is **not** forced.
2. **`<WasmStripILAfterAOT>false</WasmStripILAfterAOT>`.** The WASM SDK defaults this to true and, in this non-AOT publish, still stripped IL from assemblies (published `HandsLiftedApp.Data.wasm` was 31 KB against 77 KB;
   Newtonsoft 374 KB against 711 KB). Reflection-created types then had no constructors (`Activator.CreateInstance(typeof(XmlColor))` threw `MissingMethodException`; `XmlSerializer`/Newtonsoft failed with
   "no parameterless constructor"). This was the main cause of the earlier failures. **Caution: the strip step is incremental, so after changing it delete `obj` and `bin`; stale stripped files in
   `obj/.../webcil/publish` otherwise keep being published and the probe misleadingly still fails.**
3. **`<TrimmerRootAssembly Include="HandsLiftedApp.Data" />`.** With it off, `XmlSerializer` fails again ("XmlFontWeight ... does not have a parameterless constructor"): the trimmer drops constructors only reflection uses.
   Rooting `ReactiveUI`, `Newtonsoft.Json`, `System.Private.Xml`, a `preserve="all"` descriptor and `[DynamicDependency]` were all unnecessary. `PublishTrimmed=false` still does not boot.

Size of this publish (clean build): `_framework` 29 MB on disk including `.br`/`.gz` copies (an earlier larger figure included stale files). Not tuned.

Consequence for phase 2: the XML playlist model and Newtonsoft app-state JSON can run in the browser, so the portal contract does not have to avoid them. Whether to still prefer source-generated `System.Text.Json` for the contract
(smaller, trim-safe, no reflection roots) stays a design choice, not a constraint.

**Portal contract (added with phase 2 task 1):** `HandsLiftedApp.Portal`'s source-generated `System.Text.Json` context round-trips a `PlanRecord` in the same trimmed build (probe step "Portal contract JSON", ok).

**Song/theme mappers (phase 2 task 3):** `SongMapper`/`ThemeMapper` round-trip a `SongItem` and `BaseSlideTheme` through JSON in the same trimmed build (probe step "Portal mappers", ok).

# Rendering extraction: a UI-free `HandsLiftedApp.Rendering` library

Date: 2026-12-03. Status: **draft for approval, no code written.**
Context: phase 1 of `2026-12-03-cloud-slides-brainstorm-summary.md` (B2: shared rendering/layout core, later compiled to WASM for a web contributor portal).

## 1. Goal and non-goals

Goal: move slide layout and drawing (spec builders, `SlideRenderer`, custom-slide drawer and text layout) into a library that depends only on SkiaSharp, so it can be (a) used unchanged by the desktop app, (b) compiled to WASM later, (c) tested headless with golden images.

Non-goals (this spec):
- The WASM host, TypeScript UI, backend, Elvanto import.
- Moving playlist/XML serialization or the runtime slide instances (`SongSlideInstance` etc.).
- Changing rendered output. Desktop output must stay pixel-identical; this is a pure refactor.
- Removing Avalonia from `HandsLiftedApp.Data`. (A later phase decides that; see section 7.)

## 2. Current state

`HandsLiftedApp.Core/Render/Skia` is ~2,100 lines. `SlideRenderSpec` and its element records are already pure Skia types. What couples the rest to the app:

| Coupling | Where | Used for |
|---|---|---|
| `BaseSlideTheme` (`ReactiveObject`, in `HandsLiftedApp.Data`) | all builders | ~20 read-only properties (list in section 4.1) |
| `SlideElement` / `TextElement` / `ImageElement` / `CustomSlide` (`ReactiveObject`s) | `CustomSlideDrawer`, `CustomSlideTextLayout`, `CustomSlideSpecBuilder` | element geometry, text, colours |
| Avalonia value types `Color`, `TextAlignment`, `VerticalAlignment`, `FontWeight` | 7 files | converted to `SKColor` / switch on enum |
| `Avalonia.Platform.AssetLoader` | `SlideRenderer`, `SlideImageCache` | opening `avares://` URIs |
| `SKTypeface.FromFamilyName` | `SongSlideSpecBuilder.GetTypeface` (shared by title/scripture builders), `CustomSlideTextLayout.CreateFont` | font lookup |
| Runtime slide instances | `Build(SongSlideInstance)` etc., `SlideSpecResolver` | adapters over the pure overloads |
| `Serilog` | `CustomSlideSpecBuilder` | logging (acceptable, or swap for an `ILogger` seam) |
| Avalonia hosts | `SlideCanvas`, `CustomSlideEditorCanvas` | stay in Core |

Good news: every builder already has (or trivially can have) a pure overload that takes plain values, as `CLAUDE.md` mandates for previews.

## 3. Target structure

```
HandsLiftedApp.Rendering          (net10.0; SkiaSharp only)
  SlideRenderSpec, SlideRenderer, BitmapScaling, DownscaledBitmapCache
  Builders/  Song, SongTitle, ScriptureParagraph, ThemeBackground, CustomSlideSpecBuilder
  Custom/    CustomSlideDrawer, CustomSlideTextLayout
  Model/     ThemeSnapshot, CustomSlideSnapshot (+ element snapshots), RenderEnums
  Abstractions/ IFontProvider, IAssetSource
HandsLiftedApp.Core               (references Rendering)
  SlideCanvas, CustomSlideEditorCanvas          Avalonia hosts
  SlideSpecResolver + instance overloads        Slide -> snapshot -> Rendering
  AvaloniaAssetSource, SystemFontProvider       default implementations
  Snapshot extensions: BaseSlideTheme.ToSnapshot(), CustomSlide.ToSnapshot()
```

Dependency direction: `Rendering` depends on nothing in the repo. Core and Data may depend on it, never the reverse.

## 4. Design decisions

### 4.1 Snapshots, not shared interfaces (recommended)

Builders read an immutable `ThemeSnapshot` record instead of `BaseSlideTheme`:

```csharp
public sealed record ThemeSnapshot(
    string FontFamily, int FontWeight, bool Italic, float FontSize, float LineHeight, float LineHeightEm,
    SKColor TextColor, TextAlign TextAlign,
    bool AutofitEnabled, float AutofitMinFontSizeRatio,
    float TitleFontSize, float CopyrightFontSize, VerticalAlign TitleVerticalAlign,
    TextAlign TitleTextAlign, TextAlign CopyrightTextAlign,
    ShadowSnapshot? Shadow,
    SKColor BackgroundColor, float BackgroundOpacity, string? BackgroundGraphicPath, ...);
```

Why snapshots: immutable (safe to cache and to hand to a background/WASM thread), no reactive subscriptions (fits the "never build throwaway instances" rule), and equality for free (useful for the render queue and thumbnail cache keys). `BaseSlideTheme.ToSnapshot()` reads only the derived values the builders use today, so the `Calculated*` async-update trap (`CLAUDE.md`, undo section) is avoided by resolving `CalculatedTextFontItalic` etc. synchronously inside `ToSnapshot()`.

Alternative considered: `IThemeView` interfaces implemented by `BaseSlideTheme`/`TextElement`, no copying. Rejected as the primary mechanism because the WASM core will need concrete data types without Avalonia anyway, and interfaces keep the render library coupled to the shape of the reactive models. Kept as a fallback if snapshot allocation shows up in the editor's hot path (section 6).

Custom slides: `CustomSlideSnapshot(BackgroundColor, BackgroundGraphicPath, IReadOnlyList<ElementSnapshot>)` with `TextElementSnapshot` and `ImageElementSnapshot` records. Z-order stays list order, index 0 frontmost. `CustomSlideDrawer.Draw`'s `hideTextOf` parameter is currently a reference to a model element; it becomes an element **index** (`int? hideTextOfIndex`), since snapshots have no identity. The editor already knows the index.

### 4.2 Own enums, no Avalonia types

`TextAlign { Left, Center, Right, Justify }`, `VerticalAlign { Top, Center, Bottom, Stretch }`, font weight as the numeric CSS-style weight (`int`) that the code already casts to `SKFontStyleWeight`. Conversion from Avalonia types happens only in the snapshot extensions in Core. Colours are `SKColor` from the snapshot onward (removes the five private `ToSkColor` copies).

### 4.3 `IFontProvider`

```csharp
public interface IFontProvider { SKTypeface Get(string family, int weight, bool italic); }
```

Contract carried over from `CLAUDE.md`: **each call returns a fresh `SKTypeface` the caller owns.** Default `SystemFontProvider` wraps `FromFamilyName(...) ?? SKTypeface.Default`. A static `Fonts.Provider` (default system) keeps builder signatures unchanged for the 99% case; the WASM host can set a bytes-based provider at startup. No per-call provider parameter, to avoid threading it through every builder.

### 4.4 `IAssetSource`

```csharp
public interface IAssetSource { Stream? Open(string path); }   // null = missing
```

Replaces the `avares://` / `File.OpenRead` branching in `SlideRenderer` and `SlideImageCache`. Core registers an implementation that handles `avares://` (via `AssetLoader`, plus `SlideSpecResolver.NormalizeMediaPath` repair) and plain files. Same static-default approach as fonts. This is also the seam where `IMediaStore` (content-hash refs) plugs in later.

### 4.5 `CustomSlideSpecBuilder` and `Serilog`

Keep the try/catch-and-return-null behaviour. Replace `Log.*` with a tiny `RenderLog` static (`Action<string, Exception?>`) that Core points at Serilog, so the library has no logging dependency.

## 5. Migration plan

Each step compiles and passes `tools\test.ps1` on its own, and is committed separately. Before changing any builder signature, Grep the whole repo for callers (the `CLAUDE.md` rule; callers include `SongSlideInstance.Render`, `SongItemInstance`, `SongSlideView`, `ThemePreviewSpecBuilder`, `SlidePreloadService`).

1. **Golden safety net first.** Add tests that render a fixed set of specs (song, autofit, title, scripture, custom with text+image, motion-background) to bitmaps and compare to committed PNGs with a small tolerance. Also assert on spec structure. Without this the later steps can't prove "output unchanged".
2. **Snapshot model + extensions** in Core (still in the same assembly). Add `ToSnapshot()`; switch the pure `Build(...)` overloads of Song/SongTitle/Scripture/ThemeBackground to take `ThemeSnapshot`. Instance overloads call `theme.ToSnapshot()`.
3. **Own enums and `SKColor`.** Remove `Avalonia.Media` usings from the builders.
4. **`IFontProvider` and `IAssetSource`** with default implementations; route the four `FromFamilyName` sites and both `AssetLoader` sites through them.
5. **Custom slides.** Introduce `CustomSlideSnapshot`, switch `CustomSlideDrawer`/`CustomSlideTextLayout`/`CustomSlideSpecBuilder`, change `hideTextOf` to an index, update `CustomSlideEditorCanvas` and `CustomSlideSpecBuilder` callers.
6. **Move files** into the new `HandsLiftedApp.Rendering` project, fix namespaces/usings, add the project to the solution. Check that `Rendering.csproj` references only SkiaSharp (and nothing from Avalonia flows in transitively).
7. **Tests:** move pure-builder tests to a `HandsLiftedApp.Rendering.Tests` project that does not need Avalonia or the dispatcher thread. Keep Core's adapter tests where they are.

## 6. Risks

- **Editor hot path.** `CustomSlideEditorCanvas` redraws during drags. Snapshotting a slide on each frame allocates; elements are few (tens), so likely fine, but measure. Mitigation: cache the snapshot per model change notification, or fall back to interfaces for the editor only.
- **Stale snapshots.** Anything that cached a spec relied on the reactive theme to re-render. Snapshots don't notify; the existing render-queue triggers (`theme.PropertyChanged`) still drive re-renders and must call `ToSnapshot()` at render time, not hold an old snapshot. The `Cached = null` rule in `CLAUDE.md` still applies unchanged.
- **Behavioural drift in `ToSnapshot()`.** The golden tests in step 1 exist to catch this (e.g. `LineHeight` vs `LineHeightEm` mix-ups, font italic derived values).
- **Static provider defaults** are global state. Acceptable for an app with one font/asset environment; tests that swap them must restore them.
- **Build waves.** Per `CLAUDE.md`, a full non-incremental build is the only reliable check after moving files.

## 6a. Implementation status and deviations (updated 2026-12-03)

Steps 1-6 are done (golden tests; `ThemeSnapshot`; own enums and `SKColor`; `IFontProvider` / `IAssetSource`; `CustomSlideSnapshot`; the `HandsLiftedApp.Rendering` project). Differences from the plan above:

- **Namespaces:** the library uses `HandsLiftedApp.Rendering` and `HandsLiftedApp.Rendering.Builders`. The Core adapters keep the *same class names* in `HandsLiftedApp.Core.Render.Skia.Builders`, so no caller outside the builders had to change; code that wants the snapshot overloads aliases the Rendering class.
- **Serilog stays** as a library dependency (portable, only `SlideRenderer` / `SlideImageCache` / `CustomSlideSpecBuilder` use it) instead of a `RenderLog` seam. Revisit if the WASM size or startup matters.
- **Scripture:** `ScriptureParagraphRun` / `ScriptureParagraphLine` and the layout constants moved into the library (`ScriptureLayout.cs`); `ScriptureParagraphLayoutEngine` (pagination, which needs `BaseSlideTheme` and verse refs) stays in Core and forwards its constants.
- **`MediaPaths.Normalize`** (the `avares://` repair) moved with `SlideImageCache`; `SlideSpecResolver.NormalizeMediaPath` delegates to it.
- **Verification:** the solution builds non-incrementally; 1,219 unit tests (including the 15 golden images, unchanged) and 73 headless UI tests pass.
- **Step 7 done:** `HandsLiftedApp.Rendering.Tests` (44 tests, no Avalonia) holds the renderer, spec, seam and custom-slide drawer tests built from hand-made snapshots. The song/title/scripture builder and golden-image tests still build live themes, so they stay in `HandsLiftedApp.Tests` as adapter tests; moving the goldens to snapshot-built specs is a possible follow-up.

## 7. Open questions

1. Is `HandsLiftedApp.Data` allowed to keep its Avalonia reference for now (this spec assumes yes: snapshots are the bridge), or should a follow-up phase split pure data models out of it so the WASM core can deserialize playlist XML? Recommendation: follow-up, once rendering is extracted.
2. Should `SlideRenderer` get a headless entry point (`RenderToBitmap(spec, size)`) in this phase for golden tests and WASM, or is test-local code enough? Recommendation: add it, it is ~20 lines and the WASM host needs it.
3. Fonts in WASM: bytes-based `IFontProvider` is designed for but not built here.
4. Library name: `HandsLiftedApp.Rendering` vs `VisionScreens.Rendering` (the repo is mid-rename elsewhere?).

# VisionScreens — Claude Steering Notes

Church presentation software (Avalonia 12 / C# / SkiaSharp / libmpv).

---

## Architecture overview

- **MainWindow** — always open. Hosts `LivePane` which owns the `MotionBackgroundLayer`.
- **ProjectorWindow** — optional, can be hidden/closed. Uses `MotionBackgroundObserver`.
- **StageDisplayWindow** — optional. Uses `MotionBackgroundObserver`.
- `Globals.Instance.MainViewModel` — single app-wide `MainViewModel`.
- `Globals.Instance.MpvContextInstance` — shared `MpvContext` for regular video slides (`MpvVideoSlideRenderer`). Do not reuse for motion backgrounds.

---

## Slide rendering pipeline

Slides render via SkiaSharp, NOT Avalonia layout:

1. `SlideRenderSpec` — data model describing background + text elements
2. `SlideRenderer.Draw()` — static SkiaSharp drawing engine (no Avalonia dependency)
3. `SlideCanvas` — Avalonia control hosting a Skia surface; drives transitions via `Transition(spec, duration)`
4. `SongSlideSpecBuilder` / `SongTitleSlideSpecBuilder` / `ScriptureParagraphSpecBuilder` / `CustomSlideSpecBuilder` — build `SlideRenderSpec` from runtime slide instances

Items 1, 2 and the real work of 4 live in the UI-free `HandsLiftedApp.Rendering` project (below); `SlideCanvas` and the runtime-instance entry points of 4 stay in Core.

### `HandsLiftedApp.Rendering` — the UI-free rendering library

`HandsLiftedApp.Rendering/` depends **only on SkiaSharp and Serilog**: no Avalonia, ReactiveUI or other HandsLiftedApp project (Core references it, never the reverse; check `dotnet list HandsLiftedApp.Rendering package --include-transitive` stays clean). It exists so the same layout/drawing code can run headless and, later, in WASM (design: `docs/superpowers/specs/2026-12-03-rendering-extraction-design.md`). Namespaces are `HandsLiftedApp.Rendering` (spec, renderer, snapshots, seams) and `HandsLiftedApp.Rendering.Builders` (builders, custom-slide drawer/layout).

- **Snapshots, not live models.** Builders and the custom-slide drawer take immutable `ThemeSnapshot` / `CustomSlideSnapshot` (own `TextAlign`/`VerticalAlign` enums, `SKColor`s). Core turns live `BaseSlideTheme` / `CustomSlide` / `TextElement` into snapshots with `.ToSnapshot()` (`Core/Render/Skia/*SnapshotExtensions.cs`) **at build/draw time, never held across edits**. A new rendering-relevant theme or element property must be added to the snapshot *and* its `ToSnapshot()` *and* the golden tests' hand-built `Theme()`; `ThemeSnapshotTests` / `CustomSlideSnapshotTests` (Core tests) catch a forgotten one; the golden tests build snapshots by hand and cannot. `ToSnapshot()` reads derived values (`LineHeight`, `CalculatedTextFontItalic`) exactly as the builders did, so tests that build themes must `Dispatcher.UIThread.RunJobs()` first.
- **Core adapters have the same class names.** `Core/Render/Skia/Builders/SongSlideSpecBuilder` etc. are thin adapters (runtime slide instance / live theme → snapshot → the Rendering builder of the same name, referenced with a `Pure = HandsLiftedApp.Rendering.Builders.X` alias). Existing callers keep using the Core classes; code that wants the snapshot overloads aliases the Rendering one. Don't import both `Builders` namespaces in one file.
- **Seams:** `RenderServices.Fonts` (`IFontProvider`; every call returns a fresh `SKTypeface` the caller owns, see the SkiaSharp gotchas) and `RenderServices.Assets` (`IAssetSource`: `Open` + `GetStamp`). Defaults are plain system fonts / files; Core's module initializer (`AvaloniaRenderServices`) swaps in `AvaloniaAssetSource` for `avares://`. Tests that replace them must restore them. Never call `SKTypeface.FromFamilyName` or `AssetLoader` from rendering code.
- **Custom fonts:** `<media library>\Fonts\**\*.ttf|otf|ttc|otc`. `RenderServices.CustomFonts` (`CustomFontRegistry`: family/weight/slant read from the font file, bytes cached, a fresh `SKTypeface` per `Open`) is consulted first by the default `CompositeFontProvider`, so a custom family wins over an installed one. Core's `CustomFontService` (started in `Globals.OnStartup`) points it at the library's `Fonts` folder, follows `MediaLibraryPath` changes and watches the folder (debounced; `Changed` fires on a worker thread). Pickers get families/weights from `FontCatalog`, never straight from `FontManager`/`SKFontManager`. Pickers list fonts when opened (no live refresh); slides already rendered keep their cached thumbnail until re-rendered. Playlists store only the family name, so the fonts must be in the library on every machine.
- **Pure tests:** `HandsLiftedApp.Rendering.Tests/` (MSTest, no Avalonia, no dispatcher; `dotnet list HandsLiftedApp.Rendering.Tests package --include-transitive` must show no Avalonia) tests the library from hand-built snapshots: renderer, spec, seams, custom-slide drawer. New library tests go there; tests that need a live theme/model/slide instance (the Core adapters) stay in `HandsLiftedApp.Tests`. `tools	est.ps1 -Project RenderingTests` runs just this one.
- **Golden images:** `HandsLiftedApp.Rendering.Tests/SlideGoldenImageTests.cs` renders song/title/scripture/custom/transition/thumbnail specs and compares with tolerance to `HandsLiftedApp.Rendering.Tests/Golden/*.png` (baselines come from this machine's Arial; tolerance, not pixel-exact). After an intended visual change run with `UPDATE_GOLDENS=1` and **look at the PNGs**. Run them before and after any refactor of rendering code.

`OnActiveSlideChanged` in `LivePane.axaml.cs` and `ProjectorWindow.axaml.cs` (and the stage display's `DefaultLayout.axaml.cs`) converts the active `Slide` to a `SlideRenderSpec` via `SlideSpecResolver.Resolve(slide, logoPath)` and calls `SlideCanvas.Transition(spec, TimeSpan)`.

### Slide type switch — one shared copy: `SlideSpecResolver.Resolve`

The `Slide -> SlideRenderSpec` switch lives in `HandsLiftedApp.Core/Render/Skia/Builders/SlideSpecResolver.cs` and is shared by `LivePane`, `ProjectorWindow`, `DefaultLayout` and `SlidePreloadService`. A new slide type is added **there, once**, and must be handled explicitly (the `_ => null` arm covers blank/custom AXAML slides only):

```csharp
SongSlideInstance s       => SongSlideSpecBuilder.Build(s),
SongTitleSlideInstance t  => SongTitleSlideSpecBuilder.Build(t),
ScriptureSlideInstance sc => ScriptureParagraphSpecBuilder.Build(sc),
ImageSlideInstance img    => ...,
LogoSlide                 => ...,   // synthetic; no file path; path from SlideSpecResolver.ResolveLogoPath(playlist)
CustomSlide cs            => CustomSlideSpecBuilder.Build(cs),
_                         => null,
```

`LogoSlide` is a synthetic slide type returned when `Playlist.PresentationState == Logo`. It has no file path — the logo image comes from `SlideSpecResolver.ResolveLogoPath(playlist)` (playlist logo, falling back to the app-wide default logo).

### Deleting or renaming a spec-builder class — grep the whole repo, not just your task's file list

A spec-builder (e.g. `SongSlideSpecBuilder`, `ScriptureParagraphSpecBuilder`) is called from more than `SlideSpecResolver`: runtime slide instances call it from their own `Render()` (e.g. `SongSlideInstance`, `SongItemInstance`) and designer views call it directly (e.g. `SongSlideView`). When `ScriptureSlideSpecBuilder` was replaced by `ScriptureParagraphSpecBuilder`, a written implementation plan's file list missed call sites outside the files the plan named, and the build wouldn't have passed without fixing them. Before deleting/renaming any builder class, use Grep for the old name across the whole repo (scoped to the project directory, and ignoring `.claude/worktrees/`) — don't trust a task's own file list to have enumerated every caller.

### Reactive runtime slide instances: reassigning a property doesn't always trigger a re-render on its own

When code **reuses/mutates an existing runtime slide instance** across a regeneration pass (rather than constructing a fresh one) — e.g. `ScriptureItemInstance.UpdatePages` reusing a `ScriptureSlideInstance` by page-index identity — don't assume reassigning a rendering-relevant property (like `Theme`) automatically gets the slide re-rendered. If the slide's own reactive subscriptions don't happen to fire for that specific reassignment, and the surrounding batch-render logic gates on `Cached == null` (as `EnqueueBatch` calls throughout this codebase do), a content-unchanged-but-theme-changed slide can silently keep its stale cached thumbnail. When mutating a reused instance's `Theme` (or any other property the render queue doesn't already watch), explicitly reset `Cached = null` on that instance so the existing `Cached == null` sweep picks it up for re-render.

### Previews and thumbnails: never build throwaway slide instances just to get a spec

`new SongSlideInstance(...)` / `new ScriptureSlideInstance(...)` subscribe strongly to `theme.PropertyChanged` and queue a full-size render on `Globals.Instance.SlideRenderQueue`. Building one per preview leaked a slide per refresh, and every later edit of that theme then re-rendered all of them. Use the pure overloads `SongSlideSpecBuilder.Build(text, theme, hasMotionBackground)` / `ScriptureParagraphSpecBuilder.Build(theme, lines, effectiveFontSize)` (the instance overloads delegate to them), as `ThemePreviewSpecBuilder` does. Theme thumbnails: `ThemePreviewImage` control + `ThemeThumbnailCache` (never disposes replaced bitmaps, several controls share one); a theme's `BackgroundColour` is a plain field with no change notification, edit via `BackgroundAvaloniaColour` where a change must be observed.

---

## Motion background (libmpv)

### Ownership rule: ONE MotionBackgroundLayer

Only **one** `MotionBackgroundLayer` must exist at any time. It creates and owns the `MpvContext`. All other windows use `MotionBackgroundObserver`.

- `MotionBackgroundLayer` → in `LivePane.axaml` (MainWindow, always open)
- `MotionBackgroundObserver` → in `ProjectorWindow.axaml`, `StageDisplayLayout/DefaultLayout.axaml`

`MotionBackgroundLayer` publishes its active `MpvContext` via `MotionBackgroundService.ActiveContext` (a `BehaviorSubject<MpvContext?>`). Observers subscribe to this and set their `VideoView.MpvContext` accordingly.

### SoftwareVideoView primary/secondary model

`SoftwareVideoView` uses a static `SharedBitmaps` dictionary keyed by `MpvContext`:

- **Primary** (first view to connect) — calls `StartSoftwareRendering`, does `SoftwareRender()` to update the shared bitmap each frame.
- **Secondary** (subsequent views) — calls `RegisterUpdateCallback` only; reads the shared bitmap. Does NOT call `StartSoftwareRendering`.

**Critical**: `StartSoftwareRendering` always calls `StopRendering()` internally, which sends `Command("stop")` to mpv. **Never call `StartSoftwareRendering` on a context that is already playing.** Only the primary calls it, on a freshly created context.

### MpvContext lifecycle in MotionBackgroundLayer

```
CreateMotionMpvContext()
→ VideoView.MpvContext = ctx         // primary connects, StartSoftwareRendering
→ Command("loadfile", path)           // start playing
→ PublishActiveContext(ctx)           // observers connect, RegisterUpdateCallback only
```

On `StopPlayback`:
```
VideoView.MpvContext = null           // primary disconnects, StopRendering if last ref
Command("stop")
PublishActiveContext(null)            // observers disconnect asynchronously
DisposeContext(ref _motionMpvContext)
```

`StopRendering` and `UnregisterUpdateCallback` both guard against `disposed` state since observer disconnects may race with `DisposeContext`.

---

### Theme background opacity over a motion video

`BaseSlideTheme.BackgroundOpacity` (0-100) blends the theme's image/video over `BackgroundColour`. For a **motion video** this is NOT done by changing the video layer's opacity (that layer is owned by `MotionBackgroundLayer` and sits below the canvas): `ThemeBackgroundSpecBuilder` returns `SolidBackground(colour, alpha = 1 - opacity)` so the canvas paints the colour *over* the video (source-over = `colour*(1-o) + video*o`). At 100 it returns `TransparentBackground`, as before. Images/video-frame thumbnails instead carry `BackColor` + `Opacity` on `ImageBackground`/`SkiaBitmapBackground`.

## avares:// path mangling

The playlist XML serializer converts `avares://Assembly/path` to a relative path on save. On deserialization, `ToAbsolutePath(playlistDir, relative)` produces a garbage Windows path like:

```
C:\VisionScreens Data\avares:\HandsLiftedApp.Core\Assets\DefaultTheme\logo-default.png
```

**Repair for already-saved files**: `SlideSpecResolver.NormalizeMediaPath` (public static, applied by `ResolveLogoPath`) turns a mangled path back into `avares://Assembly/path`. Keep it: playlists saved before the fix still contain mangled paths.

**Root cause is fixed for new saves** — `RelativeFilePathResolver.ToRelativePath` / `ToAbsolutePath` now leave `avares://` URIs alone (`IsAvaresUri` guard). Anything that stores a media path and might hold an `avares://` URI must go through those resolvers, not hand-rolled `Path` logic.

`SlideRenderer.DrawBackground` handles `avares://` URIs through `RenderServices.Assets` (the Avalonia implementation calls `AssetLoader.Open(new Uri(path))`). The path repair itself is `MediaPaths.Normalize` in the Rendering library (`SlideSpecResolver.NormalizeMediaPath` delegates to it).

---

## Avalonia 12 API traps (the app is on Avalonia 12.1.1; full history in `AVALONIA_12_UPGRADE_NOTES.md`)

Version lives in `Directory.Build.props` (`AvaloniaVersion`). Before bumping, check the third-party package floors listed in the upgrade notes. Things that compile in older Avalonia/blog-post code but not here:

- **`VisualRoot` is not the `Window`.** It resolves to an internal `TopLevelHost`, so `(Window)VisualRoot` throws at runtime with no compile error. Use `TopLevel.GetTopLevel(visual)` (or `this` when you are the window). Code outside a `Visual` subclass can't read `VisualRoot` at all.
- **Drag and drop** uses `DataTransfer` / `DataTransferItem` / `DataFormat` (`DataObject`, `DataFormats` are error-stubs); `DragDrop.DoDragDropAsync` needs the original `PointerPressedEventArgs`, not a later `PointerMoved` one.
- **Compiled bindings are stricter:** a view with `{Binding ...}` needs `x:DataType` (or `x:CompileBindings="False"`).
- Renamed or removed: `Window.SystemDecorations` -> `WindowDecorations` (also as an AXAML attribute), `ExtendClientAreaChromeHints` (removed), `PlacementMode` -> `Placement` on `Popup`/`ContextMenu`, `RadioButton.Checked`/`Unchecked` -> `IsCheckedChanged`, `OpenFileDialog` -> `StorageProvider.OpenFilePickerAsync`, `ItemContainerGenerator.IndexFromContainer/ContainerFromIndex` -> same methods on `ItemsControl`, `GotFocusEventArgs` -> `FocusChangedEventArgs`, clipboard `GetTextAsync` -> `TryGetTextAsync`.
- Package/namespace renames: `ReactiveUI.Avalonia` (namespace `ReactiveUI.Avalonia`, `UseReactiveUI(_ => { })`), `Xaml.Behaviors.*` (the C# namespaces did **not** change, only the `assembly=` in AXAML xmlns), `PanAndZoom`. `DisposeWith` now needs `System.Reactive.Disposables.Fluent`.
- Windows draw their own chrome (`WindowDrawnDecorations`); custom title bars mark interactive regions with `WindowDecorationProperties.ElementRole="DecorationsElement"`.
- A full non-incremental build after a merge is the only reliable check: errors surface in waves as each project first compiles.

## Avalonia binding gotchas

### Resolving the owning Window from a control inside a Flyout/MenuFlyout/Popup

`TopLevel.GetTopLevel(control)` does **not** cross a `Popup` boundary — Avalonia hosts `MenuFlyout`/`Flyout`/`ContextMenu` content in a `PopupRoot`, which is itself a `TopLevel` but is **not** a `Window`. So `TopLevel.GetTopLevel(menuItem) as Window` silently evaluates to `null` for any control inside such a popup, and code that early-returns on that null (rather than crashing) fails as a **silent no-op** — this exact bug shipped once in this codebase (a flyout `MenuItem`'s click handler that opened a dialog never actually opened it) and survived a full task-review cycle because no reviewer had a display to click through and confirm.

The fix that works reliably in this codebase: walk the **logical** tree via `.Parent` until you hit a `Window`, the same technique `ControlExtension.FindAncestor<T>` and `AddItemFlyoutResourceDictionary.axaml.cs`'s own `FindNearestDataContextAncestor` already use to cross this identical popup boundary successfully:

```csharp
Window? parentWindow = null;
Control? ancestor = menuItem;
while (ancestor != null)
{
    if (ancestor is Window w) { parentWindow = w; break; }
    ancestor = ancestor.Parent as Control;
}
```

Give a graceful fallback (e.g. a non-modal `.Show()`) for the `parentWindow == null` case rather than silently returning — `HandleAddItemButtonClick.ShowAddWindow` already does this.

If you add code that opens a dialog/window from inside a flyout or context menu, **you must actually click through it in a running app** (or have someone who can) before considering the task done — this class of bug produces zero compiler errors, zero test failures, and zero exceptions; the button just does nothing.

### ReactiveUI's no-selector `WhenAnyValue` caps at 7 properties

`this.WhenAnyValue(a, b, c, d, e, f, g)` (7 property expressions, no trailing selector) compiles; adding an 8th argument in the same no-selector form did not on ReactiveUI 20.1.1. The project is now on ReactiveUI 23.2.28 (the Avalonia 12 upgrade forced it) and this cap has **not been re-verified** on 23.x — the selector form below is safe either way. Note also `RxApp.MainThreadScheduler` became `RxSchedulers.MainThreadScheduler` in 23.x. Once you need to watch an 8th (or more) property in one subscription, add an explicit selector: `this.WhenAnyValue(a, b, c, d, e, f, g, h, (_1,_2,_3,_4,_5,_6,_7,_8) => Unit.Default)` — the selector-based overloads go higher. A no-op `Unit.Default` selector doesn't change the underlying combine-latest firing semantics; it only changes what the (usually discarded) emitted value is.

### Element-name path bindings don't track intermediate object changes

With `x:CompileBindings="False"`, runtime bindings like `{Binding #listBox.SelectedItem.FontSize}` do **not** reliably re-evaluate when `SelectedItem` changes. The binding sees the initial value but goes stale on selection changes.

**Fix pattern**: Set the editor panel's `DataContext` imperatively in a `SelectionChanged` handler, then use simple `{Binding FontSize}` in the editor controls.

```csharp
private void SyncEditorToSelection()
{
    var item = listBox.SelectedItem as MyModel;
    editorPanel.DataContext = item;
    // also manually sync any ComboBox SelectedValue/SelectedItem here
}
// Wire to: SelectionChanged, DataContextChanged, ItemsSource subscription
```

### Theme picker / layout traps (learned building the theme thumbnails)

- A `WrapPanel` with `ItemWidth` reserves a full slot even for collapsed (`IsVisible=false`) children, so items hidden by a style filter leave blank tiles. Leave slack in `Width` instead (see `ThemePickerStyles.axaml`).
- A plain `ComboBox` writes **null** back to a two-way `SelectedItem` when the selected item is moved or removed in its `ItemsSource`, which silently clears the bound value (e.g. an item's theme). Anything that regroups/reorders a live picker must keep the selected item in place: see `ThemePickerComboBox` + `ThemePickerItems`.
- `ContentPresenter` never applies an `ItemTemplate` to **null** content, so a "(None)" option needs its own template.
- Closed `ComboBox` keyboard/wheel navigation only skips disabled *containers*; before the first open there are none, so non-selectable items (group headers, hidden themes) must be skipped by your own code.
- `StyledElement.Theme` already exists: name a control property `SlideTheme`, not `Theme` (hiding it with `new` binds to the wrong property at runtime).

### Observing all property changes on a ReactiveObject

`WhenAnyPropertyChanged()` (ReactiveUI extension) may not be accessible from all projects. Use `ReactiveObject.Changed` instead — available directly on any `ReactiveObject`:

```csharp
// Subscribe to ALL property changes of a nested ReactiveObject, switching on object changes:
var innerChanges = outer
    .WhenAnyValue(o => o.InnerObject)
    .Select(inner => inner?.Changed.Select(_ => Unit.Default) ?? Observable.Never<Unit>())
    .Switch();
```

---

## SKBitmap / SkiaSharp gotchas

- **Never store a disposed measurement `SKTypeface` in a returned render element.** A spec-builder typically does `using var typeface = GetTypeface(theme);` to measure text (word-wrap, line width), then must call `GetTypeface(theme)` **again, fresh**, for every `RenderElement` it actually returns — reusing the `using`-scoped measurement instance means every returned element holds a typeface that's disposed the moment the builder method returns, and `SlideRenderer` constructs an `SKFont` from it at actual draw time. This exact bug shipped once (`ScriptureParagraphSpecBuilder`, before `SongSlideSpecBuilder`'s already-correct pattern was noticed) and was invisible to unit tests that only inspect the returned `SlideRenderSpec`'s structure rather than actually rendering it — in this project's pinned SkiaSharp build, `SKTypeface.FromFamilyName` happens to return a cached/shared instance and disposing it is inert, so even a test that renders to a bitmap can't prove the bug exists here; fix it anyway, since relying on that caching behavior would be fragile across SkiaSharp versions. `SongSlideSpecBuilder`'s existing comment ("Create a fresh SKTypeface per element (the measurement typeface is disposed above)") is the pattern to copy.
- `SKBitmap.Decode(string filename)` silently returns `null` on failure — no exception. Always null-check.
- Use stream-based decode with file-exists check + `avares://` handling:

```csharp
Stream? imgStream = path.StartsWith("avares://", StringComparison.OrdinalIgnoreCase)
    ? AssetLoader.Open(new Uri(path))
    : File.OpenRead(path);
using (imgStream) { var bmp = SKBitmap.Decode(imgStream); ... }
```

---

## MpvContext instances — keep separate

| Context | Owner | Purpose |
|---|---|---|
| `Globals.Instance.MpvContextInstance` | App startup | Regular video slides (`MpvVideoSlideRenderer`) |
| Created by `MotionBackgroundService.CreateMotionMpvContext()` | `MotionBackgroundLayer` | Motion background video |

Do not share these. Each has different config (e.g. motion bg uses `loop-file=inf`, `aid=no`).

---

## Undo / redo (`HandsLiftedApp.Core/Undo/`)

One `UndoStack` per **scope**: the playlist (`PlaylistInstance.UndoStack`, Edit menu + Ctrl+Z in `MainView`) and one per editor window (song editor, each custom slide inside a slide editor window, theme designer). Stacks never mix. UI thread only. A failed undo/redo clears that stack (a half-applied history is worse than none).

**Which mechanism to use for a new edit**

| Edit | Use |
|---|---|
| A command with a call site (add/delete/move) | `stack.Execute(new XAction(...))` |
| A value a two-way binding writes (title box, slider, checkbox) | add it to the allow-list in `PlaylistPropertyRecorder` (playlist items) — it records old→new and merges typing/slider ticks |
| An editor window with many ways to edit one object | a snapshot recorder: `SongEditRecorder`, `CustomSlideEditRecorder`, `ThemeEditRecorder` diff a whole-state snapshot and record before→after |
| Several steps that are one user action | `stack.BeginTransaction(...)` / the recorder's `BeginBatch(...)` |

**Rules learned the hard way**
- Items are found again **by UUID**, never by object: undoing a delete rebuilds a *fresh* instance from an XML snapshot (`PlaylistItemSnapshot`), so any step holding the old instance is wrong.
- Slides inside a group are found by **position** (`GroupSlideEdits`). Anything that replaces a group's whole `Items` list outside undo (Sync / re-import, group editor "Load") drops that group's position-based steps automatically (`PlaylistPropertyRecorder` → `UndoStack.DiscardStepsFor`). Undo/redo must edit `Items` in place and never swap the collection, or it would drop its own history. `MediaGroupItem` raises `Items` changed for *every* in-place edit, so compare the collection reference, not the property name.
- Object-initializer assignments made after construction **are** recorded as edits: tests must `UndoStack.Clear()` after setup.
- Snapshot comparison must ignore derived views. `BaseSlideTheme`'s `Calculated*` properties update asynchronously (and `BaseSlideTheme.CopyFrom` must skip them or it resets font weights) — never compare XML or all public properties of a theme.
- Collections owned by a shared library object (song stanzas, theme list) are mutated in place on undo so the library's own change handlers and autosave fire.
- Tests that touch `ReactiveObject`s with `ObserveOn(MainThreadScheduler)` pipelines should run inside `DispatcherTestThread.Run(...)`; otherwise the test dispatcher thread delivers derived-property notifications concurrently and a notification can occasionally be lost. Tests must not start real imports: `PlaylistItemSnapshot.StartImport` is stubbed in the assembly init.

**Deliberately NOT undoable** (don't "fix" these without a design discussion)
- Sync / re-import of PDF, PowerPoint, Google Slides and online-video items, and "Change PowerPoint file" (they refresh from an external source; generated files may be overwritten). Their effect on history is only to drop that group's position-based steps.
- Group editor "Load" (replaces slides from a file) — same treatment as a re-import.
- Files copied into the media library / playlist folder when media is added: undo removes the item, the file stays on disk.
- Downloads (online video), the Setup window, and app preferences other than the default song/scripture themes ("Set as default" in the theme designer is undoable).
- Song/theme **library file** operations (creating, renaming, deleting library files directly). Edits to a song or theme's *contents* are undoable.
- In the playlist only a song's **title and theme** are recorded (while a song editor window has that song open, its edits go to the window's history instead — `SongEditRecorder.IsEditing`). Every other song edit happens in the song editor window, which has its own history.
- Presentation state (Logo/Blank/Slides toggles) and the selected slide.

Restored items have "save and reload" fidelity: generated slides are regenerated, and the selected slide inside the item resets. The Edit menu can't undo across a playlist load/new (history is cleared there).

---

## Headless UI tests (`HandsLiftedApp.UiTests/`)

Boots the real `App` + real windows with `Avalonia.Headless` (real Skia rendering, no display), so a change can be checked by clicking through it and looking at the result. Run: `tools\test.ps1` (both test projects, output reduced to a pass/fail line plus failing tests; `-Project UiTests -Filter Name`, `-NoBuild -Repeat 10` to hunt flakes; it also applies the dotnet PATH workaround). A plain `dotnet build`/`dotnet test` prints hundreds of nullable/obsolete warnings: use `-clp:ErrorsOnly` or the script. Screenshots land in `HandsLiftedApp.UiTests/bin/Debug/net10.0/screenshots/` — **read them** after a UI change; a passing assert doesn't prove it looks right.

- Separate project from `HandsLiftedApp.Tests` on purpose: that one owns Avalonia's dispatcher via `DispatcherTestThread`; headless needs to own it here. Don't merge them.
- Test body goes in `HeadlessSession.Run(() => { ... })` (UI thread). `UiTestHelpers.OpenMainWindow()` skips `Globals.OnStartup` (libmpv, Syncfusion licence, remote-control server) and sets just `AppPreferences` + `MainViewModel`. Libmpv/NDI/WebView don't run headless.
- `HANDSLIFTED_DATA_DIR` env var redirects `Constants.APP_DATA_DIR`; the test session sets it to a temp dir so tests never touch the real `%APPDATA%\HandsLifted`. Set it before `Constants` is first touched.
- Helpers: `FindByText<T>` (visual-tree lookup by visible text), `Click` (real pointer events through hit-testing), `Screenshot`.
- **Flyout/MenuFlyout/ContextMenu content is NOT in the window's visual tree** — it lives in its own `PopupRoot`. Use `button.FindFlyoutMenuItem("Section")` then `item.ClickInPopup()`. Menu headers contain access-key underscores (`"_Section"`); the helper strips them. This is the test that would catch the "flyout MenuItem click silently does nothing" bug.
- `HeadlessUnitTestSession` re-creates the `Application` per test, re-running `App.Initialize()`; `AttachDeveloperTools()` is guarded with a static flag for that reason.
- **Async test bodies:** `HeadlessSession.Run(async () => ...)` now pumps the dispatcher like `RunAsync` (it used to bind to `Dispatch<Task>(Func<T>)` and return after the first `await`, so assertions after it could never fail: two `DevToolsApiTests` were silently false-green that way). Wait for async UI work with a bounded poll, not a single `Settle()` or a fixed sleep.
- **Headless renders at scale 1.0 only.** Layouts that fit at 1.0 can wrap at 125%/150% display scaling (layout rounding: a 158 DIP item measures 158.4 at 1.25). Pin fixed-width arithmetic with `Avalonia.Layout.LayoutHelper.RoundLayoutSizeUp` over scales 1.0-2.25 and leave slack in fixed widths.
- **Headless popups are hosted in the window's own overlay layer**, not a separate `PopupRoot`, so devtools `/windows` cannot list a headless flyout as a `popup` surface; assert on `button.Flyout.IsOpen` instead. The live app lists them.
- Debounced UI (e.g. the 250 ms `ThemePreviewImage` refresh) makes tests wall-clock dependent: poll with a timeout, keep generous upper bounds, and loop `tools\test.ps1 -NoBuild -Repeat 15` before trusting a new timing-sensitive test.

---

## Live-app devtools service (`HandsLiftedApp.DevTools/`, `tools/devtools.ps1`)

A Debug-only, in-process HTTP service for inspecting and driving the **running** app (our substitute for the Avalonia DevTools MCP). Use it after a UI change to look at and click through the real app, not just the headless tests.

```powershell
tools\devtools.ps1 start            # builds Debug, launches with an EMPTY throw-away profile, waits until ready (-RealData = your real %APPDATA%\HandsLifted; -NoBuild to skip the build)
tools\devtools.ps1 get  "/tree?depth=6"
tools\devtools.ps1 post "/click?text=New Playlist"
tools\devtools.ps1 shot             # prints a PNG path: READ the image to see the screen
tools\devtools.ps1 stop
```
Raw: `curl http://127.0.0.1:9333/` lists every endpoint; POST ones need `-X POST -H "X-DevTools: 1" -d ""` (curl needs `-d ""` or the listener answers 411).

- **Reading:** `/windows` (windows *and* open popups), `/tree` (compact; `all=1` shows layout containers; node ids are used to target things), `/find?text=…&wait=<ms>` (polls instead of sleeping), `/props`, `/a11y` (what the accessibility API exposes), `/dc` + `/vm?path=MainViewModel.Playlist…` (reflective view-model dump), `/state` (playlist, selected item, active slide, undo stack), `/logs?level=Warning` (Serilog **and** Avalonia binding errors), `/screenshot`.
- **Acting:** `/click` (default `mode=invoke`: the in-process accessibility API; falls back to raising Click + running the Command, and dismisses the menu, when a control exposes no pattern — `MenuItem` currently doesn't; `mode=mouse` = real OS mouse at the control's screen position, moves your cursor), `/type`, `/key?key=Z&mods=ctrl`, `/focus`, `/prop` (set an Avalonia property live), `/hover`, `/scroll`, `/pointer?button=right&mods=shift+ctrl` (synthetic in-process PointerPressed+Released on the element hit-tested at the node's centre: modifier clicks and right-clicks, also opens a real ContextMenu popup; no drag).
- **Locked screen / no real input:** `mode=mouse` drives the OS cursor, which goes nowhere while the workstation is locked, and posting `WM_LBUTTONDOWN` to the window does nothing either (Avalonia reads `WM_POINTER*`). Use `/pointer` and `/key` then; a real drag-and-drop (`DoDragDropAsync`, OLE) needs an unlocked desktop and a human or real mouse.
- **Nested submenus** (e.g. Add Item > Group > Blank Group) are not in `/tree`/`/find`; open them with `/prop?node=<item>&name=IsSubMenuOpen&value=true`, then `/key?key=Right&node=<item>` and `/key?key=Enter`.
- **Selectors** (click/type/key/props/…): `node=<id>` or any of `text= type= name= aid= window= index= contains=1`. Popups are searched before windows. A click on a `TextBlock` resolves up to its `Button`.
- **Safety, don't weaken:** compiled in **Debug only** (Desktop references it with `Condition="'$(Configuration)' == 'Debug'"`; Release has no copy); **off unless `HANDSLIFTED_DEVTOOLS_PORT` is set**; binds 127.0.0.1; requests with an `Origin` header are refused; mutating endpoints need POST + `X-DevTools: 1` (blocks browser CSRF). It can click anything — never enable it on a church machine's real profile.
- **Remote control is off here:** `devtools.ps1 start` sets `HANDSLIFTED_NO_REMOTE_CONTROL=1` (the app skips its 127.0.0.1:8979 WebSocket server, whose Windows Firewall prompt on a fresh build blocks real-mouse clicking). Pass `-RemoteControl` to start it anyway. If a Firewall prompt does appear, leave it for the user.
- **Gotchas:** keyboard focus inside a `TextBox` makes `MainView` ignore Ctrl+Z (by design); a still-open flyout swallows keys. Native layers (libmpv video/motion background, WebView) are **not** in `/screenshot`. The app only registers the service in `Program.cs` via `AfterSetup`. Stopping the app to rebuild is required — the exe is locked while running.
- The same `DevToolsApi.Handle(...)` entry point is exercised headless in `HandsLiftedApp.UiTests/DevToolsApiTests.cs` (set `Surfaces.WindowProvider` to the test window).

---

## `HandsLiftedApp.Data` is Avalonia-free (so the web/WASM host can share it)

`HandsLiftedApp.Data` references only `ReactiveUI` (plain, not `ReactiveUI.Avalonia`) and `Newtonsoft.Json`. Check with `dotnet list HandsLiftedApp.Data package --include-transitive` (no Avalonia); `DataTypeParityTests.DataProject_HasNoAvaloniaReference` also fails if Data's assembly references Avalonia. Never add an Avalonia type, `Design.IsDesignMode`, `Bitmap` or `IPageTransition` to a Data model: put it on the Core runtime instance instead (e.g. `VideoSlideInstance.PageTransition`).

- **Data owns its value types** (`HandsLiftedApp.Data.Data.Models.Types`): `ArgbColor` (uint ARGB, `Parse`/`ToString` mirror Avalonia's colour names and `#aarrggbb`), `SlideFontWeight`, `SlideFontStyle`, `SlideTextAlignment`, `SlideVerticalAlignment` (same names and numbers as Avalonia's, so saved XML/JSON text is unchanged; pinned by `DataTypePinningTests` / `DataTypeParityTests`). `XmlColor`, `XmlFontWeight`, `XmlFontFamily` wrap them. `default(ArgbColor)` is NOT transparent: use `ArgbColor.Transparent`.
- **Model properties** are `TextArgb`, `BackgroundArgb`, `DropShadowArgb`, `ForegroundArgb`, `ItemGroupArgb`, `FontFamilyAsText`. The old `*AvaloniaColour` / `FontFamilyAsAvalonia` views are gone.
- **Crossing into Avalonia** is `HandsLiftedApp.Controls/Extensions/DataTypeConversions.cs` (`ToAvalonia` / `ToData` / `ToArgb`). In XAML bind through `ArgbToColorConverter` (ColorPicker, two-way), `XmlColorToBrushConverter` / `ColorToBrush` (brushes), `FontFamilyTextConverter` (font family text); namespace `xmlns:dtc="clr-namespace:HandsLiftedApp.Controls.Converters;assembly=HandsLiftedApp.Controls"`. A binding with a Converter cannot use a string `FallbackValue` for a `Color`. `ArgbBindingTests` pins these bindings (a broken one only shows as a picker that does nothing).
- **Font families**: a comma list is stored as `compositefont:A, B#A, B`; it is no longer re-wrapped on every load (old behaviour grew the string). `ToAvalonia(XmlFontFamily)` strips the wrapper before `FontFamily.Parse`.
- **In WASM** (spike `spikes/RealRendererWasm`, `RESULTS.md` section 0e): the real Data model, `XmlSerializer` and Newtonsoft all work in the trimmed browser build, given: `RxAppBuilder...WithCoreServices().BuildApp()` plus `RxSchedulers.MainThreadScheduler`/`TaskpoolScheduler = ImmediateScheduler.Instance` (no threads); `<WasmStripILAfterAOT>false</WasmStripILAfterAOT>` (the default strips IL and removes reflection-only constructors; delete `obj`/`bin` after changing it, stale output hides the fix); and `<TrimmerRootAssembly Include="HandsLiftedApp.Data" />`.

## Web core (`HandsLiftedApp.WebCore/`, phase 3 vertical slice)

The real `HandsLiftedApp.Rendering` + `Portal` + `Data` compiled to WASM, plus a static page (`wwwroot/`: lyrics + theme controls + live preview with thumbnails). **Not in `HandsLiftedApp.sln`** (browser-wasm needs the wasm-tools workload and would slow desktop builds). `tools\web.ps1 publish [-Clean]` then `tools\web.ps1 serve` -> http://127.0.0.1:8124. After changing project settings or when a run misbehaves, publish with `-Clean` (stale `obj` outputs get published). Keep the project's trimming settings (`WasmStripILAfterAOT=false` + `TrimmerRootAssembly HandsLiftedApp.Data`, see `spikes/RealRendererWasm/RESULTS.md` 0e).

- **Boundary:** the page never sees a .NET type. `Api.cs` (`[JSExport]`) takes/returns Portal JSON strings and bytes (fonts in, RGBA pixels out); `wwwroot/core.js` wraps it in promises over a Web Worker (`worker.js`), so rendering never blocks typing. Slides are laid out in 1920x1080 space whatever the output size: always render through `SlideRenderer.RenderThumbnail(spec, width)` for other widths (`RenderToSKBitmap` at a smaller size draws oversized text).
- **Themes** reach the renderer as `ThemeRecord` -> `ThemeRecordSnapshot.ToSnapshot()` (mirrors Core's `BaseSlideTheme.ToSnapshot()`: `LineHeight = (int)(FontSize * LineHeightEm)`, non-Left/Right/Justify alignment is centred). A new rendering-relevant theme property must be added there too. Backgrounds from media (image / motion video) are not wired in the web slice yet.
- **Fonts:** WASM cannot see system fonts; the page fetches font files and hands them over (`FontRegistry`, picks family, then nearest weight, then italic). `wwwroot/fonts.js` points at `C:\Windows\Fonts` through the dev server only: those fonts are not redistributable, so a deployed portal needs OFL fonts served from its own origin.
- Measured (dev machine, Chrome-based pane, not AOT): ready in ~0.9 s (runtime 0.3 s, 7 MB of fonts), 1280-wide preview draw 55-130 ms, thumbnails ~20 ms each, download 13 MB raw / 4.0 MB brotli (`dotnet.native.wasm` 1.7 MB, CoreLib 0.6 MB, `System.Private.Xml` 0.4 MB from the Data root).

## Portal backend (`HandsLiftedApp.Server/`, PocketBase)

Self-hosted PocketBase with the repo's `pb_migrations/` (collections `songs`, `themes`, `plans`, `fonts` + a `role` field on `users`: admin / editor / contributor) and `pb_hooks/` (`portal.pb.js` routes, `portal_lib.js` logic). Dev: `tools\server.ps1 install` (downloads the pinned release into git-ignored `HandsLiftedApp.Server\bin`), `start` (127.0.0.1:8090, throw-away data in `bin\data`), `seed` (dev superuser + `dev@example.test` admin user, credentials in the script, local only), `test` (node `--test` against a fresh PocketBase on a random port).

- **Clients never touch the collections.** They have no API rules (superuser only); everything goes through `GET /api/portal/pull?since=&collections=` and `POST /api/portal/push`, which implement the Portal contract (`PullResponse`, `PushRequest`/`PushResult`). The record's UUID lives in `uuid` (PocketBase's own id is unused), the whole typed record in `data` (JSON), plus `version` and `deleted`.
- **Concurrency:** a push carries the version the client last saw (0 = new). It is accepted only if that equals the stored version, which then increases by 1; otherwise `Rejected` with `serverCopy`. The server rewrites `meta` (also inside `data`) from its columns; deletes are soft (`meta.deleted`). Songs, themes and fonts need role admin/editor; plans any signed-in role. Per-item failures (unknown collection, bad UUID, wrong version) reject only that item.
- **Media files** (`pb_hooks/portal_media.js`, collection `media` from `1780000001_portal_media.js`; `MediaRef` kind `Server`, `ServerFileId` = the media uuid): `POST /api/portal/media` (multipart `id` (client UUID), `name`, `md5`, `file`; admin/editor), `GET /api/portal/media?since=` (items `{id,name,mime,size,md5,updatedAt,deleted}`), `GET /api/portal/media/{id}` (bytes, Range + ETag=md5, `nosniff`, attachment), `DELETE` = soft delete (file kept). A media item is **immutable**: same id + same md5 again is a no-op, same id with other content is 409, so a reference never changes under a theme. Type is decided by an extension allow-list (images, video, audio, fonts), not the bytes. Limit `PORTAL_MEDIA_MAX_MB` (default 500; the collection field and body limit are 2 GB ceilings). **The md5 is declared by the client and not recomputed**: PocketBase's JS runtime cannot hash binary data, so every reader must verify it after download (`IMediaStore.CheckAsync`). Download serves from the local `pb_data/storage` folder (`$os.dirFS`), so it assumes PocketBase file storage is local disk, not S3. Not done: web upload UI, the Drive API lookup, referenced-by checks before delete.
- **Handlers cannot see outer variables** in PocketBase's JS runtime: logic goes in `portal_lib.js` and is `require`d inside each handler.
- **Web page side:** `wwwroot/portal-client.js` (sign in, pull, push; same origin through `serve.mjs`'s `/api/` proxy), `library.js` (panel), `song-mapping.js` (page text <-> `SongRecord`, tested in `test/song-mapping.test.mjs`: the page edits stanzas in order and keeps names/colours/other arrangements it cannot edit; arrangements are untouched while the stanza count is unchanged). `Samples/web-song.json` / `web-theme.json` in Portal.Tests were written by the page through the server: they prove browser-made records map to the Data models. Regenerate them if the contract changes.
- **Plans UI (phase 4 start):** `plan-model.js` is the pure logic (new plan, add/move/remove slots with contiguous `order`, `setSlotSong`, `syncStatus`: a slot is Ready when it holds something, Empty otherwise (no manual status; an older plan's `Draft` becomes Ready on open; the contract's `SlotStatus.Draft` stays so stored plans still load); `summarize`, `problems`), tested in `test/plan-model.test.mjs`; `plans.js` is the panel (any signed-in role may edit plans; it works on a copy and warns about unsaved edits; the same conflict confirm as songs). `library.js` returns a handle (`client`, `songs`, `onChange`, `openSong`) that `plans.js` uses. `Samples/web-plan.json` came from the page through the server and is built by `PlanBuilder` in a Portal test. Run both page test files with `tools\web.ps1 test`. Slot types other than Song/Heading/Scripture are editable on the page but `PlanBuilder` reports them as issues for now.
- **Web merge** (same C# `RecordMerge` as the desktop, through WASM): `Portal/RecordMergeJson.cs` is the reflection-free JSON bridge (`Song/Theme(base, mine, theirs, choices)` -> `{merged, conflicts, tookTheirs, keptMine}`, unit-tested without WASM), exported as `Api.MergeSong/MergeTheme`, reached by `core.merge(...)` (worker message `merge`). `merge-flow.js` (`pushWithMerge`, pure, tested with fakes in `test/merge-flow.test.mjs`) does push -> on refusal merge base/mine/theirs -> ask about clashes only (`merge-dialog.js`, a `<dialog>` with a Yours/Theirs radio per part) -> push the merge at the server's version, up to 3 rounds. **The base is the record the editor loaded or last saved**, never the refreshed list copy (`current` for songs, `loadedThemes` for themes in `library.js`); with no base (a new, never-loaded record) it falls back to the old "Overwrite?" confirm. After a merged save the editor is reloaded from the merged record. `songFromEditor` matches blocks to stanzas by unchanged text first, then in order, so inserting/moving a stanza keeps the other stanzas' ids (the id-based merge needs that); arrangements are kept as loaded only if the id list is identical, else Standard is rebuilt. Checked live in the browser: a clean merge (title here + copyright elsewhere) and a title clash with the dialog.
- **Web page gate** (`gate.js`, `body[data-stage]` = `starting | login | loading | ready`, CSS in `style.css`): the editor (`#app`) is not shown until the user is signed in AND the data has loaded. Signed out, only the sign-in form (`#gate`) shows; after sign-in `initGate` runs the steps from `main.js` one at a time (songs and themes, service plans, media library) and lists each with its progress ("done (2 songs, 3 themes)"); a failed step shows its error with Retry / Sign out, and the editor only appears when all three finish. **Loading is owned by the gate:** `library.js` / `plans.js` / `media.js` no longer refresh themselves on sign-in; each exposes `refresh()` returning a short summary (use that for any new load step, add it to the list in `main.js`). Sign out (or an expired sign-in) goes back to the form. Messages from `library.js` `say` go to both `#libraryMsg` and `#gateMsg` so sign-in errors show on the form.
- **Media slots are a media group** (desktop `MediaGroupItem`; the web page offers only `Media`, the old `Announcement` type stays in the `SlotType` enum so saved plans load, `PlanBuilder` treats it as Media and `upgradeSlot` rewrites it to Media when a plan is opened; e.g. "Church announcements" holding "Church camp", "Christmas services", "Mission spot"). Contract (`Records.cs`): `SlotRecord.MediaItems` (list of `SlotMediaItem(Id, Media, Caption?)`), `Loop`, `AutoAdvanceSeconds`; `SlotRecord.Entries` (`[JsonIgnore]`) is `MediaItems`, or the one legacy `Media` ref as a single entry. `PlanBuilder` builds one `MediaGroupItem` per slot (`UUID = slot.Id`, title blank = type name, `IsLooping`, auto-advance timer, one `MediaItem` per entry with the caption in `Meta.Text`; an entry with no file on this computer, e.g. a Drive ref when Drive is unmounted, is an issue, an empty group is an issue) and needs the `MediaPathMap` (`PlanPlaylistWriter.Write(..., media)`). `MediaRefs.ServerRefsIn` prefetches every entry of a plan. Web (`plans.js` + `plan-model.js`): one row per entry (caption, move, remove), an "Add a picture or video" picker over the media library, Loop and seconds-per-slide; `content` is team notes that are never shown and do not fill the slot (`hasContent` = has entries); `normalizeMedia` migrates a legacy `media` into `mediaItems`; switching the type away drops the group fields (`clearMediaGroup`). Text-only announcements (a `SlideItem`/CustomSlide) are deliberately not built yet, and Talk slots are still not built on the desktop.
- **Web page layout:** four tabs (Plans, Songs, Themes, Media; `#tabs`, `showTab` in `main.js`, the tab is kept in the URL hash). Each is a `section.view` shown by `main[data-tab]` in CSS; the one shared preview canvas only shows for Songs and Themes. The sign-in form and status sit above the tabs; `library.js` toggles `songLibrary` / `themeLibrary` (server lists) and `body.signedin` (hides the `.signin-hint` lines), while `plans.js` / `media.js` still toggle their own panels. Every script finds elements by id, so moving controls between tabs is an HTML-only change. Editing and previewing works signed out; only the server lists, plans and media need a sign-in.
- **Media on the web** (`media.js` panel, `media-model.js` pure helpers + `test/media-model.test.mjs`, `md5.js` + `test/md5.test.mjs`): sign-in shows a Media panel (upload = admin/editor only, server decides). The page hashes each file with an incremental **MD5 in JS** (`md5OfBlob`, streamed from `file.stream()`; Web Crypto has no MD5 and `MediaRef.Md5` is MD5 because Drive reports it), skips a file whose md5 is already in the library, uploads via XHR (progress) under a fresh UUID. `PortalClient.listMedia/uploadMedia/downloadMedia/deleteMedia` wrap the endpoints. **Picture backgrounds:** the theme editor has a "Background picture" picker (library images) + opacity; it stores a `MediaRef` kind `Server` in `backgroundGraphic`. A reference this page cannot load (Local/Drive, set on the desktop) shows as "(set on the desktop)" and is kept untouched on save. For rendering, the WASM core has `WebAssets : IAssetSource` (set in `Api.Init`): the page downloads the bytes (`media.bytesOf`, verified against the checksum, cached), hands them over with `core.addAsset(\"media://{id}\", bytes)` before the first render that needs them, and `ThemeRecordSnapshot` maps `BackgroundGraphic` to that `media://` path (a missing asset just draws the colour). Checked live: upload, pick, render in the preview, save theme, reload, load theme. Not done: video/motion backgrounds on the web, fonts upload, thumbnails smaller than the file (a list thumbnail downloads the whole image), an in-use check before delete, desktop `ServerMediaStore`.
- Not done: scripture/media pickers in plan slots, fonts upload, media (Drive) refs, real hosting (Dokploy) with HTTPS and a proper token store (the page keeps the token in `sessionStorage`), password reset / user management beyond the PocketBase dashboard (`/_/`), and the desktop sync client.

## Desktop portal sync (`HandsLiftedApp.Core/PortalSync/`, menu "Portal Sync")

The desktop signs in, pulls songs/themes/plans, opens a plan as a playlist, and (admin/editor only) sends songs and themes back.

- **Push** (`PortalSyncPusher`, the window's "Send to portal" box): `FindCandidates` lists records whose local hash differs from the applied one ("edited here", pre-ticked) and records never synced ("new here", not ticked; a library can hold hundreds, so never push "all"). A push carries the applied version (0 = new); the server refuses a stale one with `serverCopy`, which is never forced silently: it becomes a **conflict**. An accepted record becomes the applied one (new version + hash). Plans are not pushed (they are written on the web).
- **Conflicts** (`PortalConflict`, the window's "Conflicts" box): come from a pull (`Decide` = Conflict: edited here and changed on the server) or a refused push; each carries the portal's current copy. *Keep mine* (`PortalSyncPusher.BuildOverwrite` + push) sends this computer's copy carrying the **portal's current version**, so the portal accepts it (and refuses again, as a fresh conflict, if it changed once more meanwhile). *Keep the portal's* (`PortalSyncApplier.Overwrite`) replaces the local copy and marks it applied, after handing the replaced copy to a backup callback (`PortalSyncService` writes it as JSON under `<app data>/Portal conflict backups/` BEFORE anything changes). A full pull replaces the window's conflict list; a pull of changes only and a push add to it (an incremental pull does not re-see an unresolved conflict, a full "Pull everything again" does).
- **Three-way merge** (`RecordMerge` in the UI-free Portal project, so the web core can use it too): when both sides changed a song/theme, the desktop compares this computer's copy, the portal's copy and the **base** (`AppliedRecord.Base` = the portal record JSON last agreed on; set on every apply, accepted push and overwrite) part by part. State based, no change tracking or clocks. A part changed on one side only takes that change; changed on both to different values is a `PartConflict` (stable `Key`). Song parts: title, copyright, theme, flags, motion, transition, selected arrangement, each stanza matched **by id** and merged per field (name, lyrics, theme, colour) if present in all three copies else as a whole (added/deleted), the stanza order (compared over the stanzas all copies started with, additions slotted in), the main arrangement and each named arrangement (whole-list; lists pointing at deleted stanzas are cleaned). Known clash: each side adding a different stanza usually changes the song's arrangement list differently, which is reported as an `arrangement` conflict. Theme: one part per property. `PortalSyncApplier.PreviewMerge` (pure) / `ApplyMerge(kind, id, server, choices, saveBackup)` (local copy := merge, marked applied at the portal's version with hash = the portal's copy, so it shows as "edited here" and is pushable). Clean merges are applied automatically: on a pull (`PullReport.Merged`) and on a refused push (`PortalSyncPusher.Record(..., merger)` returns `Retry`; `PortalSyncService.PushAsync` re-sends up to 3 rounds). Real clashes become `PortalConflict.Parts`; the window shows a Mine / Portal's radio per part and `ResolvePartsAsync` applies the choices (backup of this computer's copy first), then sends. A record with no `Base` (synced before this existed; a "Pull everything again" fills it in) can only conflict as a whole.
- **Live sync** (`PortalLiveSync`, started in `Globals.OnStartup`, opt-in via `PortalSyncState.AutoPull` = the window's checkbox): a `DispatcherTimer` ticks every 60 s (first tick 15 s after startup) and runs an incremental pull through `PortalSyncService.PullWhileAsync`. Pull only, never push. **Never while the projector or stage display is visible**, checked before fetching AND again right before applying (`proceed` callback: the projector may come on while the request is out; a held pull leaves `LastPull` alone so the next one covers the same ground). Clean updates/merges are applied; real clashes are queued as conflicts, never decided. A toast says what changed (conflicts only if not already waiting: the 2 min overlap re-sees recent records). One app-wide `Globals.Instance.PortalSync` service owns sign-in, the shared `Conflicts` / `Plans` lists and `Changed` event (the window follows it and only rebuilds a list that really changed, so a background check never wipes a choice being made), and a gate so a background pull never interleaves with a push or conflict resolution. Not watched: an open song editor window (an edit in progress there is the same library object, so it takes the normal "edited here" path).
- **Incremental pulls** (`PortalSyncService.FetchAsync`): songs and themes are fetched `since` `State.LastPull` minus `PullOverlap` (2 min; re-seeing a record is idempotent: same hash or Skip), everything when `LastPull` is null or the button is "Pull everything again". Plans are always fetched whole (few, and the window lists them without merging). `LastPull` is left where it was if a song could not be added (no library folder), since an incremental pull would never bring it back; signing in to a different server address resets it.

- **Server media on the desktop** (`Core/Media/ServerMediaStore.cs`, `PortalClient.DownloadMediaAsync`, `Portal/MediaRefs.cs`): portal media (`MediaKind.Server`) is cached in `<app data>/Portal media/{media id}{ext}` so playback never touches the network. `EnsureLocalAsync` downloads to `.part`, **verifies the ref's MD5 before moving it into place** (the server does not recompute it), and a damaged download leaves nothing; concurrent requests for one file download once; with no signed-in session a missing file throws `FileNotFoundException` while cached files keep working (offline Sunday). Ids must be GUIDs (they become file names: no traversal). `PortalSyncService.MediaStore` is the one app-wide instance; its `CreatePathMap()` is the `MediaPathMap` the applier and pusher use: a Server ref becomes its cache path, and a cache path becomes the **exact** same ref again (name + MD5 come from `server-media-index.json` in the cache), so a pulled theme hashes the same as when applied and is not offered as "edited here". After applying a pull, `FetchMediaAsync` prefetches every Server ref in the pulled songs/themes (`MediaRefs.ServerRefsIn`; fonts too) one at a time; a failure never fails the pull, it is listed in `PullReport.MediaFailed` / Notes and retried by the next pull (it runs inside the sync gate, so a large download delays a push; live sync still never runs while the projector is on, but a download already started continues). Checked live: the background pull downloaded the web-uploaded picture, MD5 matched, the theme XML pointed at the cache path, and the theme was not flagged as edited. **Local file override** (offline insurance): per computer, never synced, keyed by media id, kept in `<app data>/portal-media-overrides.json` (NOT in the cache folder, so clearing the cache keeps it). `SetOverride(ref, path)` needs an absolute path to an existing file outside the cache; the window warns when its MD5 differs from the portal's (`CheckFileAsync`) and refuses unless "Allow a file that is not identical" is ticked. Resolution: override file if it exists > cache > download (`EnsureLocalAsync` needs no network when an override exists); if the override file vanishes the cached copy is used again. The path map sends an override path back to the same Server ref, so pushes and hashes are unchanged. `PortalSyncService.ReconcileMedia()` re-points themes (`BackgroundGraphicFilePath`, `DefaultMotionBackgroundVideoPath`) and songs (`MotionBackgroundVideoPath`) whose path maps to a Server ref but is not the path now wanted; it runs after every pull and after set/clear override (UI thread), NOT at app start. The Portal sync window's "Portal media on this computer" panel is outside the signed-in section so it works signed out. Known limit: an unrelated theme using the same local file as an override would map to the Server ref on push. **Google Drive files** (kind `Drive`, found by `DriveRelativePath` under this computer's Drive folder, `PortalSyncState.DriveRoot`, set in the Portal sync window's "Google Drive folder" row, `PortalSyncService.SetDriveRoot`): `PortalSyncService.CreateMediaMap()` is the map the applier and pusher use (Server refs via the cache/override store, Drive refs via `DriveMountMediaStore.CreatePathMap`, everything else Local). With no Drive folder set a Drive ref becomes `drive-unmounted://<relative path>` (draws as missing) and comes back as the *same* Drive ref, so it is never pushed back as a Local one; a relative path that climbs out (`..`, rooted) never becomes a real path. Changing the folder re-points the themes/songs already here (`Repoint`). On the web the theme editor has an "Or a Google Drive file" box (path under the shared Drive folder, `media-model.js` `cleanDrivePath`/`driveRefOf`); the page does not preview it (draws the colour) and a Drive ref has no checksum. Offline Sunday needs the file made available offline in Drive for desktop (the portal cannot do that), and the local override table only covers portal files. Not done: uploading a desktop file to the portal (a Local path still publishes as a Local ref), a Drive API lookup (md5, thumbnail, pasting a share link; needs an API key/OAuth on the server), a per-playlist readiness check, cache cleanup of media no theme uses any more.
- `PortalClient` (in the UI-free Portal project, also compiled into the web core: keep it free of reflection serialisation, hence the hand-written auth JSON) does sign-in / resume / pull / push over `HttpClient`. `PortalSyncService` (Core) owns the sign-in and the state file `portal-sync.json` in the app data dir (server URL, email, **token as plain text, never the password**, last pull, per-record applied version+hash).
- `PortalSyncApplier` applies a pull on the UI thread. **Rule that protects local work:** a record is replaced only if the local copy still hashes to what was last applied; a song/theme edited here *and* changed on the server is kept and reported; server deletions are reported, not applied; a song with no song-library folder configured is reported, not lost. Hash = SHA-256 of the `Portal` record (version/time zeroed) mapped back from the local object, so it is independent of the file format. A false "edited here" only ever errs toward not overwriting.
- `PlanPlaylistWriter` writes a plan as an ordinary playlist XML in `<app data>/Portal plans/` (never overwrites: numbered names, since an earlier one may have been edited) and `PortalSyncWindow` then sends the normal `LoadPlaylistAction`, so unsaved-changes prompt, autosave and item instances all come from the existing load path. Song slots whose song is not in the local library are left out and listed.
- Tests: `HandsLiftedApp.Tests/PortalSyncTests.cs` (applier rules, plan->file->`DeserializePlaylist`), `Portal.Tests/PortalClientTests.cs` (stub handler; `Live_server_sign_in_and_pull_round_trip` is opt-in via `PORTAL_LIVE_URL/EMAIL/PASSWORD` against `tools\server.ps1 start`+`seed`, otherwise Inconclusive). Checked by hand in the real app through devtools (menu > Portal Sync > sign in > pull > Open as playlist; the profile needs a Song library entry in `library.yml`, e.g. `Directory:` under the devtools profile).
- Not done: media/Drive refs in themes and songs (the default `MediaPathMap` keeps the name as the path), fonts, a new song library file only shows in the Library panel after a rescan, scripture needs a scripture library with the translation configured.

## `HandsLiftedApp.Portal` (portal contract)

UI-free project (references only `HandsLiftedApp.Data`; check `dotnet list HandsLiftedApp.Portal package --include-transitive` stays Avalonia-free) holding the records and pull/push messages shared by the desktop sync client and the web/WASM core. Wire format is JSON through **source-generated** `System.Text.Json` (`PortalJsonContext`, used via `PortalJson.Serialize/Deserialize`); XML stays only the desktop file format. A new contract type must be added to `PortalJsonContext` (a test fails otherwise; there is no reflection fallback in WASM) and needs a committed sample in `HandsLiftedApp.Portal.Tests/Samples/`. Every top-level record/message carries `SchemaVersion`; unknown JSON fields must stay tolerated. `SongMapper` / `ThemeMapper` convert `SongItem` / `BaseSlideTheme` to and from `SongRecord` / `ThemeRecord`; a new persisted property on either model must be added to the record, the mapper and `MappedMembers` (tests fail until it is, and need a mutation entry in `MapperTests.ThemeMutations`). Media paths go through `MediaPathMap`; where media actually lives is `IMediaStore` (Portal, UI-free) with `LocalDiskMediaStore` / `DriveMountMediaStore` in Core (`Core/Media/`): `TryGetLocalPath` is what the renderer/mpv use, `CheckAsync(media, verifyChecksum)` reports Missing / ChecksumMismatch, and the Drive store refuses any `DriveRelativePath` that escapes the mount root. `DriveMountMediaStore.CreatePathMap(mountRoot)` is the real path map on a machine with the Drive mount. Outside the desktop (web host, tests) call `HeadlessReactiveUI.Init()` before touching the Data models. Tests: `tools	est.ps1 -Project PortalTests`. Plan: `docs/superpowers/plans/2026-12-04-phase2-portal-contract.md`.

## A C# namespace does not tell you which project a file lives in

This codebase does not enforce folder-equals-namespace or namespace-equals-project. Several runtime classes physically live in `HandsLiftedApp.Core` (folder-wise, e.g. under `Core/Models/RuntimeData/Slides/`) but declare themselves in the `HandsLiftedApp.Data.Slides`/`HandsLiftedApp.Data.Models.*` **namespace**, matching their base class's namespace rather than their own project (`ScriptureSlideInstance`, `SongItemInstance`, etc.). Likewise `ScriptureAddDialog` physically lives under `Views/AddItem/` but declares `namespace HandsLiftedApp.Core.Views` (flat), matching its folder-sibling `AddItemWindow`'s own namespace rather than `.AddItem`.

**Why this matters:** the actual dependency-direction rule (e.g. "`HandsLiftedApp.Data` must never depend on `HandsLiftedApp.Core`") is governed by which **.csproj** a file is physically compiled into, not by its `namespace` line. Before adding a new property/type to an existing class, check the file's actual path (and that project's `.csproj` references) — don't infer safety from the namespace alone. This also means an existing `using` statement already covering a namespace may already cover a *new* file you're about to add in that same namespace, even if the new file lives in a different folder than files you'd expect that namespace to be in — check before adding a namespace you assume is missing.

---

## Tooling rule — no `find`/`grep` shellouts

Never run `find` or `grep` via Bash/PowerShell in this repo — Git-Bash `find.exe` over `.git`/`packages`/`bin`/`obj` runs long, stacks up, and eats CPU (multiple orphaned `find.exe` seen at 6%+ CPU each). Use Glob (file search) and Grep (content search) tools instead, always. Always scope `path` to project dir (or narrower subfolder) — never search unscoped from drive root or default cwd. The repo root also contains `.claude/worktrees/*` full checkouts: a root-scoped Glob/Grep returns every hit twice (once per worktree) — scope to `HandsLiftedApp.Core`, `HandsLiftedApp.Data`, etc. or add a glob that excludes `.claude`, and never edit a file under `.claude/worktrees/` by mistake.

## Slide marks (multi-select in the slides view)

- **Marks are not the selection.** The thumbnail `ListBox`'s own selection *is* the active (live) slide (`SelectedIndex` bound to `SelectedSlideIndex`). Shift/ctrl-click "marks" slides in separate state, `SlideMarks.Instance` (Core, `Models/UI/SlideMarks.cs`; one group at a time, holds `Slide` references). Marks are pruned when their slide leaves the group: `MediaGroupItemInstance` edits one `Slides` collection in place and reuses slide objects, so a reorder keeps the marks and a removal drops just those; PDF / PowerPoint / Google Slides / online-video groups return a fresh `Slides` copy per read and build **new** slide objects on every `GenerateSlides`, so `SlideMarks` also listens to the owner's `PropertyChanged(Slides)` and prunes against a fresh read - any regenerate of such a group (undo/redo touching it, a re-import/sync) clears its marks. A re-import regenerates on the import worker thread, so that prune is posted to the UI thread. Loading a playlist (Items replaced) clears the marks too. Marking never navigates or touches the projector. Only `MediaGroupItem and IItemInstance` groups take part.
- **Bridge:** `HandsLiftedApp.Controls` cannot reference Core, so `SlideThumbnailBehavior` talks to marks through `ISlideMarkHost` / `SlideMarkHost.Current` (`Controls/Behaviours/ISlideMarkHost.cs`, set in `App.axaml.cs`), and the slide menu XAML in `ListBoxItem.axaml` binds through `$parent[Window].DataContext.SlideMarks` (`MainViewModel.SlideMarks`), e.g. the "Delete 3 slides" header.
- **Right-click never navigates.** Only a left click acts on release: a plain left click navigates (and clears the marks), a shift/ctrl-left click on a media-group slide marks without navigating (on a song/scripture slide it navigates as before); right and middle clicks do nothing on release. Right-press on an unmarked slide clears the marks so the menu acts on that slide alone; on a marked slide the menu acts on all marks (Change Media / Edit hidden).
- **Gap semantics:** `MoveSlideCommand.DestSlideIndex` and `GroupSlideEdits.MoveRange(group, indices, gap)` take an insertion *gap* (0..count, in the original index space: "before the slide that is at this index now"), not a final index. Single-slide moves go through the same path (a move of one).
- Marks are **not undoable**, never restored by undo/redo (only pruned), and every executed multi action (delete, duplicate, move) clears them. Each action is one undo step (cross-group move = one transaction).
- Real drag-and-drop and the real popup need the live app: checklist `docs/superpowers/plans/2026-11-30-slide-multi-select-manual-checklist.md`.

## Custom slide editor

- **One drawer.** `CustomSlideDrawer` (in `HandsLiftedApp.Rendering`, with `CustomSlideTextLayout` for text layout and `SlideImageCache` for decoded images) draws custom slides for BOTH the projector (`CustomSlideSpecBuilder`) and the editor (`CustomSlideEditorCanvas`). Fix rendering bugs there, never in a second copy. `CustomSlideRender` (Avalonia controls) is only for slide-list thumbnails and the stage display's next-slide view (via `SlideRender`), never the projector or editor.
- **Proxy borders.** The designer draws nothing itself: `Root` holds a transparent `Border` per element so `SelectedAdorner` (drag/resize handles) keeps working; the adorner adorns a proxy, not a drawn control. Proxy rects are bound two-way to the element.
- **Z-order = list order, index 0 frontmost**. Bring forward / Send backward swap list positions.
- **Inline text editing.** `InlineTextEditor` is an overlay `TextBox` that commits `Text` exactly once (commit, Esc, LostFocus or detach); while it is open the canvas hides that element's text (`HiddenTextElement`). Don't write `Text` per keystroke - that breaks undo (one step per edit). The element stays selected while typing (outline + resize handles stay up); only the adorner's move area (`SelectedAdorner.BodyHitTestable`) goes click-through so clicks reach the box. A rebuilt adorner must get the same flag at creation (`SelectionBodyHitTestableFor`). The designer's `ZoomBorder` has `EnableDoubleClickZoom="False"`: its default double-click zoom (2x) otherwise fires together with the double-click that starts editing.
- **Toolbar buttons must stay `Focusable="False"`** (set per button and in the style), or clicking Bold etc. steals focus from the inline box and ends the edit.
- **Keyboard** lives in `CustomSlideDesigner.HandleKey` and only fires with canvas focus (not after clicking a layers-list row); that includes Ctrl+V.
- **Every custom-slide picture goes through `PortableAssetCopier`**: picked images -> `Media/Images` (`ResolveOrCopyIntoMediaLibrary`), dropped/pasted images -> `Media/Pasted` (`ResolveOrCopyIntoPastedFolder`, a dedicated folder so that clutter is easy to find and clean up; a raw clipboard picture is saved there as `Pasted yyyy-MM-dd HH-mm-ss.png` by `SavePastedImage`); a file already anywhere in the library is referenced in place.
- **Drop and Ctrl+V** enter through the designer's `ImageFilesDropped` / `PasteRequested` events, which the editor routes to `AddImagesFromFilesAsync` (one undo step for all files, fanned out 40 px from the drop point). Clipboard reading sits behind the `ReadClipboardFilePaths` and `ReadClipboardPicture` seams; `PasteAsync` prefers files, else saves a raw picture via `SavePastedImage`, and adds nothing if the slide changed during its awaits. Any new long-running add/paste step should run inside `using var busy = BeginBusy("...")` (wait cursor + status-bar progress bar; scopes nest; not while a file dialog is open).
- **Headless tests** of these controls use `HandsLiftedApp.Tests/TestSupport/AvaloniaTextRendering.cs`, whose cursor-factory stub is found by reflection on an Avalonia designer-support type: expect it to break on an Avalonia upgrade.
- Manual click-through list: `docs/superpowers/plans/2026-11-22-custom-slide-editor-manual-checklist.md`.

## Key file locations

| File | Purpose |
|---|---|
| `HandsLiftedApp.Rendering/SlideRenderer.cs` | SkiaSharp drawing engine (UI-free library) |
| `HandsLiftedApp.Rendering/ThemeSnapshot.cs`, `CustomSlideSnapshot.cs`, `RenderServices.cs` | Plain-value inputs of the builders; font/asset seams |
| `HandsLiftedApp.Rendering/Builders/` | The real Song / SongTitle / Scripture / Custom slide spec builders, custom-slide drawer and text layout |
| `HandsLiftedApp.Core/Render/Skia/Builders/` | Same-named Core adapters (runtime slide / live theme -> snapshot -> Rendering builder), `SlideSpecResolver`, `ThemePreviewSpecBuilder` |
| `HandsLiftedApp.Core/Render/Skia/*SnapshotExtensions.cs`, `AvaloniaRenderServices.cs` | `ToSnapshot()` conversions; registers the `avares://`-aware asset source |
| `HandsLiftedApp.Core/Render/Skia/SlideCanvas.cs` | Avalonia Skia host control (code-only, no AXAML) |
| `HandsLiftedApp.Core/Render/Skia/Builders/SlideSpecResolver.cs` | The one shared `Slide -> SlideRenderSpec` switch, logo path resolution |
| `HandsLiftedApp.Rendering.Tests/SlideGoldenImageTests.cs` | Golden-image tests for the renderer; baselines in `HandsLiftedApp.Rendering.Tests/Golden/` |
| `HandsLiftedApp.Core/Undo/` | `UndoStack`, recorders (`PlaylistPropertyRecorder`, `SongEditRecorder`, `CustomSlideEditRecorder`, `ThemeEditRecorder`) and actions |
| `HandsLiftedApp.Tests/TestSupport/DispatcherTestThread.cs` | Run `ReactiveObject` tests on a dispatcher thread |
| `HandsLiftedApp.Core/Render/MotionBackground/MotionBackgroundLayer.axaml.cs` | libmpv owner — LivePane only |
| `HandsLiftedApp.Core/Render/MotionBackground/MotionBackgroundObserver.axaml.cs` | Secondary windows |
| `HandsLiftedApp.Core/Services/MotionBackgroundService.cs` | Context broadcast, create/dispose helpers |
| `Libraries/LibMpv/Avalonia.Controls.LibMpv/SoftwareVideoView.cs` | Avalonia libmpv renderer (primary/secondary) |
| `Libraries/LibMpv/src/LibMpv.Context/MpvContext.Rendering.cs` | Render context lifecycle |
| `HandsLiftedApp.Core/Views/LivePane.axaml.cs` | Slide subscription, spec building (MainWindow) |
| `HandsLiftedApp.Core/Views/ProjectorWindow.axaml.cs` | Slide subscription, spec building (projector) |
| `HandsLiftedApp.Rendering/Builders/CustomSlideDrawer.cs` | The one custom-slide drawer (projector + editor canvas), drawing a `CustomSlideSnapshot`; Core's `CustomSlideDrawer` adapter takes the live model |
| `HandsLiftedApp.Core/Render/Skia/CustomSlideEditorCanvas.cs` | Editor canvas; draws via `CustomSlideDrawer` |
| `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/Parts/CustomSlideDesigner.axaml.cs` | Designer: selection proxies, keyboard (`HandleKey`), zoom |
| `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/Parts/CustomSlideToolbar.axaml` | Editor toolbar |
| `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/Parts/InlineTextEditor.cs` | Overlay TextBox for in-canvas text editing |
| `HandsLiftedApp.Core/Views/Editors/SnapCalculator.cs` | Drag snapping |
| `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/SlideElementCommands.cs` | Add/Duplicate/Delete/Bring/Send/Nudge |

# VisionScreens — Claude Steering Notes

Church presentation software (Avalonia 12 / C# / SkiaSharp / libmpv).

---

## Architecture overview

- **MainWindow** — always open. Hosts `LivePane` which owns the `MotionBackgroundLayer`.
- **ProjectorWindow** — optional, can be hidden/closed. Shows the motion background with `MotionBackgroundObserver`.
- **StageDisplayWindow** — optional. Uses `MotionBackgroundObserver`.
- `Globals.Instance.MainViewModel` — single app-wide `MainViewModel`.
- Motion background: see "Motion background (libmpv)" below.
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

- **Snapshots, not live models.** Builders and the custom-slide drawer take immutable `ThemeSnapshot` / `CustomSlideSnapshot` (own `TextAlign`/`VerticalAlign` enums, `SKColor`s). Core turns live `BaseSlideTheme` / `CustomSlide` / `TextElement` into snapshots with `.ToSnapshot()` (`Core/Render/Skia/*SnapshotExtensions.cs`) **at build/draw time, never held across edits**. A new rendering-relevant theme or element property must be added to the snapshot *and* its `ToSnapshot()` *and* the golden tests' hand-built `Theme()`; `ThemeSnapshotTests` / `CustomSlideSnapshotTests` (Core tests) catch a forgotten one; the golden tests build snapshots by hand and cannot. `ToSnapshot()` reads a theme's derived values (`LineHeight`, `CalculatedTextFontItalic`) exactly as the builders did, so tests that build themes must `Dispatcher.UIThread.RunJobs()` first. A theme's layout boxes are the exception: their line height is computed in `ToSnapshot`, never read from the async `TextElement.LineHeight`.
- **Core adapters have the same class names.** `Core/Render/Skia/Builders/SongSlideSpecBuilder` etc. are thin adapters (runtime slide instance / live theme → snapshot → the Rendering builder of the same name, referenced with a `Pure = HandsLiftedApp.Rendering.Builders.X` alias). Existing callers keep using the Core classes; code that wants the snapshot overloads aliases the Rendering one. Don't import both `Builders` namespaces in one file.
- **Seams:** `RenderServices.Fonts` (`IFontProvider`; every call returns a fresh `SKTypeface` the caller owns, see the SkiaSharp gotchas) and `RenderServices.Assets` (`IAssetSource`: `Open` + `GetStamp`). Defaults are plain system fonts / files; Core's module initializer (`AvaloniaRenderServices`) swaps in `AvaloniaAssetSource` for `avares://`. Tests that replace them must restore them. Never call `SKTypeface.FromFamilyName` or `AssetLoader` from rendering code.
- **Custom fonts:** `<media library>\Fonts\**\*.ttf|otf|ttc|otc`. `RenderServices.CustomFonts` (`CustomFontRegistry`: family/weight/slant read from the font file, bytes cached, a fresh `SKTypeface` per `Open`) is consulted first by the default `CompositeFontProvider`, so a custom family wins over an installed one. Core's `CustomFontService` (started in `Globals.OnStartup`) points it at the library's `Fonts` folder, follows `MediaLibraryPath` changes and watches the folder (debounced; `Changed` fires on a worker thread). Pickers get families/weights from `FontCatalog`, never straight from `FontManager`/`SKFontManager`. Pickers list fonts when opened (no live refresh); slides already rendered keep their cached thumbnail until re-rendered. Playlists store only the family name, so the fonts must be in the library on every machine.
- **Pure tests:** `HandsLiftedApp.Rendering.Tests/` (MSTest, no Avalonia, no dispatcher; `dotnet list HandsLiftedApp.Rendering.Tests package --include-transitive` must show no Avalonia) tests the library from hand-built snapshots: renderer, spec, seams, custom-slide drawer. New library tests go there; tests that need a live theme/model/slide instance (the Core adapters) stay in `HandsLiftedApp.Tests`. `tools	est.ps1 -Project RenderingTests` runs just this one.
- **Golden images:** `HandsLiftedApp.Rendering.Tests/SlideGoldenImageTests.cs` renders song/title/scripture/custom/transition/thumbnail specs and compares with tolerance to `HandsLiftedApp.Rendering.Tests/Golden/*.png` (baselines come from this machine's Arial; tolerance, not pixel-exact). After an intended visual change run with `UPDATE_GOLDENS=1` and **look at the PNGs**. Run them before and after any refactor of rendering code. The `theme-*.png` / `theme-*.txt` files in the same folder belong to `ThemeCharacterizationTests` (Core tests): output of unedited flat themes, which must not change. Never run `UPDATE_GOLDENS=1` to make one of them pass.

`OnActiveSlideChanged` in `LivePane.axaml.cs` and `ProjectorWindow.axaml.cs` (and the stage display's `DefaultLayout.axaml.cs`) converts the active `Slide` to a `SlideRenderSpec` via `SlideSpecResolver.Resolve(slide, logoPath)` and calls `SlideCanvas.Transition(spec, TimeSpan)`.

### NDI outputs (main and lyrics)

Neither captures a window: both are drawn in Skia and sent on threads of their own (`AvaloniaNDI/NdiSender`, one per source), so they neither wait on the UI thread nor stop when the projector window is hidden. `ProjectorWindow` owns both and tells them what is live; it is created at startup on Windows even when not shown.

**Main output**

- `Rendering`: `SlideTransition` (clock-based cross-fade, thread-safe; same semantics as `SlideCanvas`), `MainFrameRenderer` (the layer stack: black, motion video, slide, video slide).
- `Core/Render/Ndi/MainNdiOutput`: render thread. It holds its own `MpvFrameSource` of the motion context and, while a video slide is live, of the regular video context (`IVideoFrames`), and takes the motion opacity from `MotionBackgroundService.VideoOpacityNow`.
- **The projector window's layers and `MainFrameRenderer` are two copies of the same stack.** A layer added to `ProjectorWindow.axaml` (or a slide type that draws through an Avalonia view, as video does) does not appear on NDI until it is added to `MainFrameRenderer` too.

**Lyrics (lower third) output**

- `Rendering`: `LowerThirdLayout` (built where the slide changes, immutable), `LowerThirdTransition` (clock-based fade, thread-safe), `LowerThirdRenderer` (draws, and converts to straight alpha for NDI).
- `Core/Render/Ndi/`: `LowerThirdNdiOutput` (render thread; `ProjectorWindow` calls `Show`), `LowerThirdPreview` (the Designer's Captions tab, same drawer). `AvaloniaNDI/NdiSender` wraps one NDI source.
- Text is not shaped or kerned: fallback fonts cover CJK and Korean, but Arabic and Indic scripts would not join.

**Both**

- Stop them (`ProjectorWindow.DisposeNdiOutputs`) at exit before mpv is disposed: they read its frames on their own threads.
- `SlideRenderer`'s image cache disposes evicted bitmaps, so use them only under their `BitmapLease` (draws happen on several threads).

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

`new SongSlideInstance(...)` / `new ScriptureSlideInstance(...)` subscribe strongly to `theme.PropertyChanged` and queue a full-size render on `Globals.Instance.SlideRenderQueue`. Building one per preview leaked a slide per refresh, and every later edit of that theme then re-rendered all of them. Use the pure overloads `SongSlideSpecBuilder.Build(text, theme, hasMotionBackground)` / `ScriptureParagraphSpecBuilder.Build(theme, lines, effectiveFontSize)` (the instance overloads delegate to them), as `ThemePreviewSpecBuilder` does. Theme thumbnails: `ThemePreviewImage` control + `ThemeThumbnailCache` (never disposes replaced bitmaps, several controls share one); a theme's `BackgroundColour` is a plain field with no change notification, edit via `BackgroundArgb` where a change must be observed.

### Theme layouts

A theme renders from layouts: `BaseSlideTheme.SlideLayout` / `SongTitleLayout` / `StanzaLayout` / `FirstSlideLayout` / `FollowingSlidesLayout`, each an optional `CustomSlide`. A `TextElement` with a `Role` (Body, Title, Copyright, Header) is a placeholder giving position and style; everything else is drawn as it is (`ArtElement`), in z-order. Design: `docs/superpowers/specs/2026-12-31-slide-block-themes-design.md`.

- **`ThemeLayouts.Resolve(snapshot, kind)` (Rendering) is the only place** that turns the flat theme values into layouts or derives a missing layout from a saved one. Builders, `ReflowMetrics`, previews and drafts all ask it. Don't read a theme's flat font/colour/alignment/background values anywhere else to draw.
- **A General theme renders everything from its Slide layout** (`ThemeSnapshot.IsGeneral`): layouts it saved as another type are kept for switching back but not used. With no Slide layout saved, what the Slide tab shows (Stanza, else Following slides, else the flat values) is the source.
- The flat values are still loaded and saved (and drive a theme with no layouts) but have no UI. A theme with no layouts serializes as before and is not rewritten by being opened. Older app versions drop layouts when they save a theme (accepted).
- **One notification, `"Layouts"`**, is raised on the theme for any change inside any layout; re-rendering, repagination, thumbnails, undo and saving all follow it, so don't add nested watches. `SetLayouts` assigns several layouts as one change.
- **JSON carries layouts as an XML string** (`LayoutsXml`; the built-in default theme lives in `appstate.json`): Newtonsoft cannot construct the abstract `SlideElement`. `CopyFrom` copies layouts deeply and keeps the target's `CustomSlide` objects. A new layout property must be added to `BaseSlideTheme.Layouts.cs`, `ThemeSnapshotExtensions.LayoutSlides` and `ThemeLayoutSet`.
- **Designer drafts** (`ThemeLayoutDrafts`): an unsaved layout is edited as a draft made from `Resolve`. The first real change attaches it (all the type's layouts at once if the theme had none), so opening a layout saves nothing. A draft goes stale when the theme changes: ask `For` again and give the editor what it returns.
- The designer hosts the custom slide editor with the theme's history (`CustomSlideEditor.HistoryProvider`, `ISlideEditHistory`), and limits the roles offered per layout (`Toolbar.AllowedRoles`).
- **The main window's Designer panel does not edit designs**: its "Design" tab is the design gallery (see "Design gallery"), which opens `SlideDesignerWindow` on a design. `SlideThemeDesigner` is used only by that window, which opens maximized and refits the slide on every size change (the editor otherwise fits only once, at its first size).

## Design gallery (main window)

Spec: `docs/superpowers/specs/2027-01-02-design-gallery-design.md`; click-through: `docs/superpowers/plans/2027-01-02-design-gallery-manual-checklist.md`.

- **Pieces** (in Core): `Views/Designer/DesignGallery` (sections, "+", tile menus; listens to themes, playlist and preferences only while on screen) and `DesignTile` (thumbnail, hover cycling through layouts, drag start); `Controls/DesignDragData` and `DesignDropOverlay` (adorner layer); `Models/Library/DesignDrop` (what a drop would do, no UI), `DesignDropApply` (does it, one undo step in one history) and `DesignActions` (the gallery's add / duplicate (into a chosen type, via `DuplicateDesignDialog`) / remove / default / import, on the playlist's history; export and import helpers shared with the designer window).
- **A new drop target asks `DesignDrop.Plan` and calls `DesignDropApply.Execute`**, nothing else. Link (song, scripture) uses the theme pickers' setters. Apply (Slide Block, media group) copies the layout once; with the block's editor window open the step goes on that window's history.
- **Design drags have their own data format, and every other drop handler must ignore or refuse them** (outline, slides view, `AddItemButton`, `LivePane`). A handler that refuses needs `DragEnter` and `Drop` as well as `DragOver`: Avalonia raises `DragEnter`, not `DragOver`, as the pointer reaches another control.
- **Two histories change the theme library** (playlist and designer window). The gallery's changes run inside `ExternalThemeEdit`, so an open window's `ThemeEditRecorder` records nothing. A theme step of either must tolerate the theme being gone, already back, or moved by the other: skip, don't throw (a throwing step clears the stack).
- **Apply steps** (`Undo/GroupLayoutAction.cs`: `GroupLayoutAction` finds the group by UUID and slides by position, `BlockLayoutAction` finds the block's slides by object) write a slide only while it is still as the step left it; one edited since is left alone. After the playlist's history rewrites a block's slides, `SlideBlockEditorWindow.OnSlidesRewritten` drops the window's steps that would write old content back.

---

## Motion background (libmpv)

### Who does what: one player, many views

- `MotionBackgroundPlayer` (no UI) creates, starts, cross-fades, stops and disposes the motion `MpvContext`, and holds its frame source so that it renders whether or not anything shows it. It publishes through `MotionBackgroundService`.
- `MotionBackgroundService` holds what is to be shown: `ActiveContext`, `VideoOpacity` (where the fade is heading) and `VideoOpacityNow` (clock-based, any thread, for the main NDI output), plus the `IsTransitioning` gate the slide canvases wait on.
- `MotionBackgroundObserver` is the view (projector, stage display, and inside the layer): it applies `ActiveContext` and `VideoOpacity`, nothing else. Its Opacity transition must match `MotionFade`.
- `MotionBackgroundLayer` (in `LivePane.axaml`, MainWindow, always open) is the **only** driver: it owns the player and tells it the active item's video and speed. Only one must exist.

### Video frames: `MpvFrameSource` renders, views only copy

`MpvFrameSource` (`LibMpv.Context`) owns the software render context of one `MpvContext` and renders at 1920x1080 on a thread of its own into a double buffer. mpv's render call waits until the frame is due (about 33 ms for 30 fps video), so it must never run on the UI thread again.

- `MpvFrameSource.Acquire(context)` / `Release()`: one source per context, counted. The last release stops rendering, which also sends `Command("stop")`.
- **Critical**: the first `Acquire` calls `StartSoftwareRendering`, which stops whatever the context is playing. Acquire before `loadfile`.
- `CopyLatest` is safe from any thread (the main NDI output uses it). `FrameReady` is raised on the render thread: no mpv calls there.
- `SoftwareVideoView` holds a source per view and shares one `WriteableBitmap` per source.
- `MpvContext.SoftwareRender` and `StopRendering` share a lock, so disposing a context while its source is rendering is safe (shutdown does this).

### MpvContext lifecycle in MotionBackgroundPlayer

```
CreateMotionMpvContext()
→ MpvFrameSource.Acquire(ctx)         // StartSoftwareRendering: must be before loadfile
→ Command("loadfile", path)
→ PublishActiveContext(ctx)           // views acquire the same frame source
→ first VideoReconfig                 // FadeVideoTo(1)
```

On stop (after the fade-out):
```
PublishActiveContext(null)            // views release, synchronously
→ frame source Release()              // last holder: StopRendering
→ DisposeContext on a worker thread
```

Both subjects are published on the UI thread and the views subscribe without `ObserveOn`: a posted release could race the dispose.

---

### Theme background opacity over a motion video

A layout's `BackgroundOpacity` (0-100; `BaseSlideTheme.BackgroundOpacity` for a theme without layouts) blends the image/video over its background colour. For a **motion video** this is NOT done by changing the video layer's opacity (that layer is owned by `MotionBackgroundLayer` and sits below the canvas): `ThemeBackgroundSpecBuilder` returns `SolidBackground(colour, alpha = 1 - opacity)` so the canvas paints the colour *over* the video (source-over = `colour*(1-o) + video*o`). At 100 it returns `TransparentBackground`, as before. Images/video-frame thumbnails instead carry `BackColor` + `Opacity` on `ImageBackground`/`SkiaBitmapBackground`.

## avares:// path mangling

The playlist XML serializer converts `avares://Assembly/path` to a relative path on save. On deserialization, `ToAbsolutePath(playlistDir, relative)` produces a garbage Windows path like:

```
C:\VisionScreens Data\avares:\HandsLiftedApp.Core\Assets\DefaultTheme\logo-default.png
```

**Repair for already-saved files**: `SlideSpecResolver.NormalizeMediaPath` (public static, applied by `ResolveLogoPath`) turns a mangled path back into `avares://Assembly/path`. Keep it: playlists saved before the fix still contain mangled paths.

**Root cause is fixed for new saves** — `RelativeFilePathResolver.ToRelativePath` / `ToAbsolutePath` now leave `avares://` URIs alone (`IsAvaresUri` guard). Anything that stores a media path and might hold an `avares://` URI must go through those resolvers, not hand-rolled `Path` logic.

`SlideRenderer.DrawBackground` handles `avares://` URIs through `RenderServices.Assets` (the Avalonia implementation calls `AssetLoader.Open(new Uri(path))`). The path repair itself is `MediaPaths.Normalize` in the Rendering library (`SlideSpecResolver.NormalizeMediaPath` delegates to it).

---

## Avalonia 12 API traps (the app is on Avalonia 12.2.2; full history in `AVALONIA_12_UPGRADE_NOTES.md`)

Version lives in `Directory.Build.props` (`AvaloniaVersion`). Before bumping, check the third-party package floors listed in the upgrade notes. Things that compile in older Avalonia/blog-post code but not here:

- **`VisualRoot` is not the `Window`.** It resolves to an internal `TopLevelHost`, so `(Window)VisualRoot` throws at runtime with no compile error. Use `TopLevel.GetTopLevel(visual)` (or `this` when you are the window). Code outside a `Visual` subclass can't read `VisualRoot` at all.
- **Drag and drop** uses `DataTransfer` / `DataTransferItem` / `DataFormat` (`DataObject`, `DataFormats` are error-stubs); `DragDrop.DoDragDropAsync` needs the original `PointerPressedEventArgs`, not a later `PointerMoved` one.
- **Compiled bindings are stricter:** a view with `{Binding ...}` needs `x:DataType` (or `x:CompileBindings="False"`).
- Renamed or removed: `Window.SystemDecorations` -> `WindowDecorations` (also as an AXAML attribute), `ExtendClientAreaChromeHints` (removed), `PlacementMode` -> `Placement` on `Popup`/`ContextMenu`, `RadioButton.Checked`/`Unchecked` -> `IsCheckedChanged`, `OpenFileDialog` -> `StorageProvider.OpenFilePickerAsync`, `ItemContainerGenerator.IndexFromContainer/ContainerFromIndex` -> same methods on `ItemsControl`, `GotFocusEventArgs` -> `FocusChangedEventArgs`, clipboard `GetTextAsync` -> `TryGetTextAsync`.
- Package/namespace renames: `ReactiveUI.Avalonia.Reactive` (namespace `ReactiveUI.Avalonia.Reactive`, `UseReactiveUI(_ => { })`; see "ReactiveUI 29" below), `Xaml.Behaviors.*` (the C# namespaces did **not** change, only the `assembly=` in AXAML xmlns), `PanAndZoom`. `DisposeWith` now needs `System.Reactive.Disposables.Fluent`.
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

### ReactiveUI 29 (`ReactiveUI.Reactive`)

The app uses `ReactiveUI.Reactive` 29 and `ReactiveUI.Avalonia.Reactive`, not the plain `ReactiveUI` packages (those drop System.Reactive). Never reference both families. `ReactiveObject`, `ReactiveCommand`, `MessageBus` and `RxSchedulers` are in `ReactiveUI.Reactive`.

- **`WhenAny*`, `ToProperty`, `ObservableAsPropertyHelper` and `Interaction` are source-generated** (`ReactiveUI.Binding.Reactive`). A project with `ImplicitUsings` off needs `<Using Include="ReactiveUI.Binding.Reactive" />`; `HandsLiftedApp.Rendering` stays free of ReactiveUI.
- **The generator reads declared types, not runtime objects.** Every step of an observed path must be declared as a type that notifies (e.g. `IItemInstance : INotifyPropertyChanged`), or it reads once or throws at run time. `Directory.Build.props` makes the generator's warnings errors; fix the declared type, don't silence them.
- `x?.WhenAnyValue(...)` and a parenthesised lambda (`(x => x.A)`) can't be generated (error RXUIBIND021): test for null separately and drop the brackets.
- A bare `.Switch()` is ambiguous: use `.SwitchLatest()` (`Core/Utils`).
- **The main-thread scheduler is `ImmediateAvaloniaScheduler`** (`Core/Utils`), set in `App.OnFrameworkInitializationCompleted` and `DispatcherTestThread`. Don't replace it with the package's `AvaloniaScheduler`, which posts even from the UI thread: a moved or replaced slide must be live before the next statement runs.
- `RxSchedulers.MainThreadScheduler`, not `RxApp.MainThreadScheduler`.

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
    .SwitchLatest();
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
| Created by `MotionBackgroundService.CreateMotionMpvContext()` | `MotionBackgroundPlayer` | Motion background video |

Do not share these. Each has different config (e.g. motion bg uses `loop-file=inf`, `aid=no`).

---

## Undo / redo (`HandsLiftedApp.Core/Undo/`)

One `UndoStack` per **scope**: the playlist (`PlaylistInstance.UndoStack`, Edit menu + Ctrl+Z in `MainView`) and one per editor window (song editor, slide block editor, theme designer; other slide editor windows keep one per custom slide). Stacks never mix. UI thread only. A failed undo/redo clears that stack (a half-applied history is worse than none).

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
- Test body goes in `HeadlessSession.Run(() => { ... })` (UI thread). The test method must be `public Task X() => ...` (or await it): a `void` one drops the task, so its assertions can never fail it. `UiTestHelpers.OpenMainWindow()` skips `Globals.OnStartup` (libmpv, Syncfusion licence, remote-control server) and sets just `AppPreferences` + `MainViewModel`. Libmpv/NDI/WebView don't run headless.
- `HANDSLIFTED_DATA_DIR` env var redirects `Constants.APP_DATA_DIR`; the test session sets it to a temp dir so tests never touch the real `%APPDATA%\HandsLifted`. Set it before `Constants` is first touched.
- **No network ports in tests** (Windows Firewall prompts for `testhost.exe`, once per checkout path). `OpenMainWindow()` also creates the projector window and its NDI senders, and NDI listens on every interface, so `NoNdi.cs` sets `HANDSLIFTED_NO_NDI` (`NdiSender.DisableVariable`) before any test runs. NDI output tests use a fake `INdiFrameSink`.
- Helpers: `FindByText<T>` (visual-tree lookup by visible text), `Click` (real pointer events through hit-testing), `Screenshot`.
- **Flyout/MenuFlyout/ContextMenu content is NOT in the window's visual tree** — it lives in its own `PopupRoot`. Use `button.FindFlyoutMenuItem("Section")` then `item.ClickInPopup()`. Menu headers contain access-key underscores (`"_Section"`); the helper strips them. This is the test that would catch the "flyout MenuItem click silently does nothing" bug.
- One `Application` and dispatcher serve the whole run (`AvaloniaTestIsolationLevel.PerAssembly`). Don't go back to per-test: it resets `Dispatcher.UIThread` between tests and a background thread of the app can claim it ("a different thread owns it"). Never post to the dispatcher in a tight loop: nothing discards the queue.
- **Debounce with `Debouncer`** (`Core/Utils`), not DebounceThrottle's `DebounceDispatcher` (package removed): it silently drops a call made while its previous action is running.
- **Unit tests don't render slides** (`SlideRenderQueue.RendersSlides = false`, set for the whole of `HandsLiftedApp.Tests`): a test that needs background renders turns it on and restores it. Pixel behaviour belongs in the golden and UI tests.
- **`tools\test.ps1` builds once and runs the batches side by side** (`-Parallel`, default 4), so tests must not share files or folders across classes, and waits need generous upper bounds. With `-Repeat`, add `-Parallel 1`: repeats of the screenshot tests fight over the PNG files.
- **Memory builds up in testhost** (rendered slides; many GB for a whole suite), so `tools\test.ps1` runs UiTests and `HandsLiftedApp.Tests` in batches of classes; testhost kills itself over 3 GB. A plain `dotnet test` or a full run from the IDE hits that limit.
- **Slides and items must not be kept alive by what outlives them** (themes, the playlist, the parent song item): subscribe with `.Weakly()` (`Core/Utils/WeakObservable.cs`) and hold the returned subscription. A `WeakReference` inside a lambda is not enough: lambdas of one method share a closure. `SlideLeakTests` checks this.
- **Async test bodies:** `HeadlessSession.Run(async () => ...)` now pumps the dispatcher like `RunAsync` (it used to bind to `Dispatch<Task>(Func<T>)` and return after the first `await`, so assertions after it could never fail: two `DevToolsApiTests` were silently false-green that way). Wait for async UI work with a bounded poll, not a single `Settle()` or a fixed sleep.
- **Headless renders at scale 1.0 only.** Layouts that fit at 1.0 can wrap at 125%/150% display scaling (layout rounding: a 158 DIP item measures 158.4 at 1.25). Pin fixed-width arithmetic with `Avalonia.Layout.LayoutHelper.RoundLayoutSizeUp` over scales 1.0-2.25 and leave slack in fixed widths.
- **Headless popups are hosted in the window's own overlay layer**, not a separate `PopupRoot`, so devtools `/windows` cannot list a headless flyout as a `popup` surface; assert on `button.Flyout.IsOpen` instead. The live app lists them.
- Debounced UI (e.g. the 250 ms `ThemePreviewImage` refresh) makes tests wall-clock dependent: poll with a timeout, keep generous upper bounds, and loop `tools\test.ps1 -NoBuild -Repeat 15` before trusting a new timing-sensitive test.

---

## Agent sessions: run the app with NDI off

NDI listens on every network interface, so launching `HandsLiftedApp.Desktop.exe` raises a Windows Firewall prompt. In agent sessions keep NDI off for **every** launch of the real app, unless the task is actually to test NDI.

- `tools\devtools.ps1 start` turns NDI off itself (sets `HANDSLIFTED_NO_NDI=1`); pass `-Ndi` to test NDI, and leave any Firewall prompt for the user.
- `dotnet run` or starting the exe directly does not: set the variable in the same command as the launch (it may not survive between tool calls), e.g. `$env:HANDSLIFTED_NO_NDI = '1'; dotnet run --project HandsLiftedApp.Desktop`.
- UI tests set it themselves (`NoNdi.cs`).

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

`HandsLiftedApp.Data` references only `ReactiveUI.Reactive` (not `ReactiveUI.Avalonia.Reactive`) and `Newtonsoft.Json`. Check with `dotnet list HandsLiftedApp.Data package --include-transitive` (no Avalonia); `DataTypeParityTests.DataProject_HasNoAvaloniaReference` also fails if Data's assembly references Avalonia. Never add an Avalonia type, `Design.IsDesignMode`, `Bitmap` or `IPageTransition` to a Data model: put it on the Core runtime instance instead (e.g. `VideoSlideInstance.PageTransition`).

- **Data owns its value types** (`HandsLiftedApp.Data.Data.Models.Types`): `ArgbColor` (uint ARGB, `Parse`/`ToString` mirror Avalonia's colour names and `#aarrggbb`), `SlideFontWeight`, `SlideFontStyle`, `SlideTextAlignment`, `SlideVerticalAlignment` (same names and numbers as Avalonia's, so saved XML/JSON text is unchanged; pinned by `DataTypePinningTests` / `DataTypeParityTests`). `XmlColor`, `XmlFontWeight`, `XmlFontFamily` wrap them. `default(ArgbColor)` is NOT transparent: use `ArgbColor.Transparent`.
- **Model properties** are `TextArgb`, `BackgroundArgb`, `DropShadowArgb`, `ForegroundArgb`, `ItemGroupArgb`, `FontFamilyAsText`. The old `*AvaloniaColour` / `FontFamilyAsAvalonia` views are gone.
- **Crossing into Avalonia** is `HandsLiftedApp.Controls/Extensions/DataTypeConversions.cs` (`ToAvalonia` / `ToData` / `ToArgb`). In XAML bind through `ArgbToColorConverter` (ColorPicker, two-way), `XmlColorToBrushConverter` / `ColorToBrush` (brushes), `FontFamilyTextConverter` (font family text); namespace `xmlns:dtc="clr-namespace:HandsLiftedApp.Controls.Converters;assembly=HandsLiftedApp.Controls"`. A binding with a Converter cannot use a string `FallbackValue` for a `Color`. `ArgbBindingTests` pins these bindings (a broken one only shows as a picker that does nothing).
- **Font families**: a comma list is stored as `compositefont:A, B#A, B`; it is no longer re-wrapped on every load (old behaviour grew the string). `ToAvalonia(XmlFontFamily)` strips the wrapper before `FontFamily.Parse`.

## A C# namespace does not tell you which project a file lives in

This codebase does not enforce folder-equals-namespace or namespace-equals-project. Several runtime classes physically live in `HandsLiftedApp.Core` (folder-wise, e.g. under `Core/Models/RuntimeData/Slides/`) but declare themselves in the `HandsLiftedApp.Data.Slides`/`HandsLiftedApp.Data.Models.*` **namespace**, matching their base class's namespace rather than their own project (`ScriptureSlideInstance`, `SongItemInstance`, etc.). Likewise `ScriptureAddDialog` physically lives under `Views/AddItem/` but declares `namespace HandsLiftedApp.Core.Views` (flat), matching its folder-sibling `AddItemWindow`'s own namespace rather than `.AddItem`.

**Why this matters:** the actual dependency-direction rule (e.g. "`HandsLiftedApp.Data` must never depend on `HandsLiftedApp.Core`") is governed by which **.csproj** a file is physically compiled into, not by its `namespace` line. Before adding a new property/type to an existing class, check the file's actual path (and that project's `.csproj` references) — don't infer safety from the namespace alone. This also means an existing `using` statement already covering a namespace may already cover a *new* file you're about to add in that same namespace, even if the new file lives in a different folder than files you'd expect that namespace to be in — check before adding a namespace you assume is missing.

---

## Tooling rule — no `find`/`grep` shellouts

Never run `find` or `grep` via Bash/PowerShell in this repo — Git-Bash `find.exe` over `.git`/`packages`/`bin`/`obj` runs long, stacks up, and eats CPU (multiple orphaned `find.exe` seen at 6%+ CPU each). Use Glob (file search) and Grep (content search) tools instead, always. Always scope `path` to project dir (or narrower subfolder) — never search unscoped from drive root or default cwd. The repo root also contains `.claude/worktrees/*` full checkouts: a root-scoped Glob/Grep returns every hit twice (once per worktree) — scope to `HandsLiftedApp.Core`, `HandsLiftedApp.Data`, etc. or add a glob that excludes `.claude`, and never edit a file under `.claude/worktrees/` by mistake.

**No hand-written wait loops.** Don't wait for a build or test run with `until grep ...; do sleep N; done` or similar (one that read a UTF-8 log as UTF-16 never matched and ran on after its agent had finished). Run `tools\test.ps1` in the foreground with a timeout, or once in the background and wait for its completion notification. Say the same in a subagent's brief.

## Slide marks (multi-select in the slides view)

- **Marks are not the selection.** The thumbnail `ListBox`'s own selection *is* the active (live) slide (`SelectedIndex` bound to `SelectedSlideIndex`). Shift/ctrl-click "marks" slides in separate state, `SlideMarks.Instance` (Core, `Models/UI/SlideMarks.cs`; one group at a time, holds `Slide` references). Marks are pruned when their slide leaves the group: `MediaGroupItemInstance` edits one `Slides` collection in place and reuses slide objects, so a reorder keeps the marks and a removal drops just those; PDF / PowerPoint / Google Slides / online-video groups return a fresh `Slides` copy per read and build **new** slide objects on every `GenerateSlides`, so `SlideMarks` also listens to the owner's `PropertyChanged(Slides)` and prunes against a fresh read - any regenerate of such a group (undo/redo touching it, a re-import/sync) clears its marks. A re-import regenerates on the import worker thread, so that prune is posted to the UI thread. Loading a playlist (Items replaced) clears the marks too. Marking never navigates or touches the projector. Only `MediaGroupItem and IItemInstance` groups take part.
- **Bridge:** `HandsLiftedApp.Controls` cannot reference Core, so `SlideThumbnailBehavior` talks to marks through `ISlideMarkHost` / `SlideMarkHost.Current` (`Controls/Behaviours/ISlideMarkHost.cs`, set in `App.axaml.cs`), and the slide menu XAML in `ListBoxItem.axaml` binds through `$parent[Window].DataContext.SlideMarks` (`MainViewModel.SlideMarks`), e.g. the "Delete 3 slides" header.
- **Right-click never navigates.** Only a left click acts on release: a plain left click navigates (and clears the marks), a shift/ctrl-left click on a media-group slide marks without navigating (on a song/scripture slide it navigates as before); right and middle clicks do nothing on release. Right-press on an unmarked slide clears the marks so the menu acts on that slide alone; on a marked slide the menu acts on all marks (Change Media / Edit hidden).
- **Gap semantics:** `MoveSlideCommand.DestSlideIndex` and `GroupSlideEdits.MoveRange(group, indices, gap)` take an insertion *gap* (0..count, in the original index space: "before the slide that is at this index now"), not a final index. Single-slide moves go through the same path (a move of one).
- Marks are **not undoable**, never restored by undo/redo (only pruned), and every executed multi action (delete, duplicate, move) clears them. Each action is one undo step (cross-group move = one transaction).
- Real drag-and-drop and the real popup need the live app: checklist `docs/superpowers/plans/2026-11-30-slide-multi-select-manual-checklist.md`.

## Custom slide editor

- **One drawer.** `CustomSlideDrawer` (in `HandsLiftedApp.Rendering`, with `CustomSlideTextLayout` for text layout and `SlideImageCache` for decoded images) draws custom slides for the projector (`CustomSlideSpecBuilder`), the editor (`CustomSlideEditorCanvas`) AND every thumbnail: `CustomSlideThumbnail` (`Core/Render/CustomSlide/`, an `Image` whose DataContext is the `CustomSlide`) is used in the slide list, the group editors' strips and the stage display's next-slide view (`RenderWidth` set there; otherwise it follows `ThumbnailRenderSize`). It snapshots on the UI thread, draws on the `SlideRenderQueue`, and redraws (150 ms debounce) when the slide, its element list or any element changes. Fix rendering bugs in the drawer, never in a second copy: the old Avalonia-control copy (`CustomSlideRender`) silently dropped bold/italic/font/alignment, and is gone.
- **Proxy borders.** The designer draws nothing itself: `Root` holds a transparent `Border` per element so `SelectedAdorner` (drag/resize handles) keeps working; the adorner adorns a proxy, not a drawn control. Proxy rects are bound two-way to the element.
- **Z-order = list order, index 0 frontmost**. Bring forward / Send backward swap list positions.
- **Text styling.** A text element has a `Role` (at most one box per role: set Body through `SlideElementCommands.SetBody`, and duplicates drop the role). Shadow and autofit settings live on the text element; autofit follows the song rule (shrink until the typed lines fit without wrapping, never below the minimum ratio, then wrap). Every new element property also goes into `CustomSlideEditRecorder`, or it is not undoable.
- **Inline text editing.** `InlineTextEditor` is an overlay `TextBox` that commits `Text` exactly once (commit, Esc, LostFocus or detach); while it is open the canvas hides that element's text (`HiddenTextElement`). Don't write `Text` per keystroke - that breaks undo (one step per edit). The element stays selected while typing (outline + resize handles stay up); only the adorner's move area (`SelectedAdorner.BodyHitTestable`) goes click-through so clicks reach the box. A rebuilt adorner must get the same flag at creation (`SelectionBodyHitTestableFor`). The designer's `ZoomBorder` has `EnableDoubleClickZoom="False"`: its default double-click zoom (2x) otherwise fires together with the double-click that starts editing.
- **Toolbar buttons must stay `Focusable="False"`** (set per button and in the style), or clicking Bold etc. steals focus from the inline box and ends the edit.
- **Font weight** is picked from a flyout list (`WeightButton`), built on opening from `FontCatalog.Weights` plus the box's own weight, so a weight the font lacks is never silently changed. Only named `SlideFontWeight` values are offered (XML stores the name). A pick is its own undo step and leaves inline editing open; Bold is just the 700 case of the same property.
- **Keyboard** lives in `CustomSlideDesigner.HandleKey` and only fires with canvas focus (not after clicking a layers-list row); that includes Ctrl+V.
- **Every custom-slide picture goes through `PortableAssetCopier`**: picked images -> `Media/Images` (`ResolveOrCopyIntoMediaLibrary`), dropped/pasted images -> `Media/Pasted` (`ResolveOrCopyIntoPastedFolder`, a dedicated folder so that clutter is easy to find and clean up; a raw clipboard picture is saved there as `Pasted yyyy-MM-dd HH-mm-ss.png` by `SavePastedImage`); a file already anywhere in the library is referenced in place.
- **Drop and Ctrl+V** enter through the designer's `ImageFilesDropped` / `PasteRequested` events, which the editor routes to `AddImagesFromFilesAsync` (one undo step for all files, fanned out 40 px from the drop point). Clipboard reading sits behind the `ReadClipboardFilePaths` and `ReadClipboardPicture` seams; `PasteAsync` prefers files, else saves a raw picture via `SavePastedImage`, and adds nothing if the slide changed during its awaits. Any new long-running add/paste step should run inside `using var busy = BeginBusy("...")` (wait cursor + status-bar progress bar; scopes nest; not while a file dialog is open).
- **Headless tests** of these controls use `HandsLiftedApp.Tests/TestSupport/AvaloniaTextRendering.cs`, whose cursor-factory stub is found by reflection on an Avalonia designer-support type: expect it to break on an Avalonia upgrade.
- Manual click-through list: `docs/superpowers/plans/2026-11-22-custom-slide-editor-manual-checklist.md`.

## Slide blocks (library media groups)

A **slide block** is a media group saved as a library file (`*.slideblock.xml`, root `<SlideBlock>`, `SlideBlockItem : MediaGroupItem`, `LibraryType.SlideBlock`, `SlideBlockLibrary`). Playlists hold a **reference**, never a copy: edit the block once and every playlist shows it (the way songs work).

- **Index.** `LibraryItemIndex<T>` (Core, generic; `SongLibraryIndex` and `SlideBlockIndex` derive) keeps the UUID-keyed live objects, debounced write-through saves, `Changed` / `Registered` / `Removed`. `Globals.SlideBlockIndex` also watches each registered block itself (title, loop, fade, `ContentChanged`, and a custom slide's elements via `NestedSlideWatch`: those nested edits do NOT raise `ContentChanged`), so any edit path is saved without calling `NotifyChanged`. Saves write a rewritten **clone** (`SerializableCopy`), never the live object.
- **Reference / instance split.** The playlist stores `SlideBlockReference { UUID, SlideBlockId, SlideTransitionDurationMs }`; `SlideBlockItemInstance : MediaGroupItemInstance` resolves it through the index, shares the block's `Items` collection and builds its own slide objects (custom slide data objects are shared, as in any media group). It follows `Changed` / `Registered` / `Removed`; an unresolved or deleted block shows "(Missing slide block)" and recovers when the file comes back. `ItemInstanceFactory` and `HandsLiftedDocXmlSerializer.SerializeItem` need the block arms **before** the `MediaGroupItem` arms (the instance derives from it). A bare `SlideBlockItem` is never a playlist item: add-from-library makes a fresh instance (own UUID) and imports the file into the index if unknown. `MediaGroupItemInstance.ChangesMarkItemModified` is false for it: a block edit never dirties a playlist.
- **Media paths** in block files are relative to `AppPreferences.MediaLibraryPath` on disk, absolute in memory (same rule as the playlist, `ToRelativePathIfUnderMediaLibrary`); paths outside the library stay absolute.
- **Editing.** `SlideBlockEditorWindow.Open(block)` (one window per block id) hosts `MediaGroupItemEditor` on a `SlideBlockEditingInstance : IUndoScope` with the window's own `UndoStack`; `GroupSlideEdits.UndoStackOf` picks the scope's stack, else the playlist's. `PlaylistOf` returns null for a `SlideBlockItemInstance` and `PlaylistPropertyRecorder` skips its title/timer, so block edits never enter a playlist's history. Title/loop edits in the window are not undoable. In a playlist, the item's Edit button and the slide menu's "Edit..." open this window. Everything else edits the block directly: the slide menu's Delete/Duplicate/Hide/Change Media, the hover "+" and dropped files go through `SlideBlockEdits` (steps of the playlist's history that find slides by object, not position; with the editor window open each change, undo included, goes through the window's history, whose steps are position-based). Any new playlist-side edit of a block must go through `SlideBlockEdits` too, never straight to `GroupSlideEdits`. The one exception is applying a layout by design drop, which has its own step (see "Design gallery").
- **Library UI.** One `LibraryQueryView`: `IsSlideBlockLibrary` switches the button ("New slide block", title prompt reuses `RenameDialog`) and the right pane (`SlideBlockPreview`). Duplicate clones with a new UUID (a copied file would share the id).
- **Apply theme** (block editor button; slide menu "Apply layout") copies a theme layout onto slides once, no link (`SlideThemeApplier`, entry point `SlideThemeApply.Execute`). Elements it adds are `FromTheme`, so a re-apply replaces them; duplicating or giving a role clears the mark. Each apply is one `SlideEditsAction` on the window's history.
- **Playlist media group editors** have the slide menu's "Apply layout" too (not the "Apply theme" button). There the apply is a batch on that slide's own history in the window (`MediaGroupItemEditor.ApplyToGroupSlide`), not on the playlist's history as a design drop is; Ctrl+Z / Ctrl+Y on the thumbnail strip act on the shown slide's history.
- **Changing a slide from outside its editor:** wrap it in `ExternalSlideEdit.Begin`, or an open `CustomSlideEditRecorder` records it as its own edit (inside the scope it drops its history instead; this is for per-slide histories only). `SlideEditsAction.Run` leaves unchanged slides (and their editor history) untouched; it tries the edit on a copy first, so it runs twice on changed slides and must be repeatable, with no side effects.
- **One history.** The block window calls `CustomSlideEditHistories.UseSharedStack`, so slide editor edits and window steps are on one stack. Any step that changes a slide from outside the editor must write inside `ExternalSlideEdit.Begin` (the recorder then only refreshes its baseline), or the recorder records it a second time or against a stale state. `UndoStack.Stepping` / `Stepped` drive "undo selects the changed slide" (`SlideStepSelection`).
- **Menus filled from code:** a `MenuFlyout` declared with no items shows none added in `Opening` (keep a placeholder item). A `ContextMenu` shared by several controls has the clicked item as its `DataContext` only once open: fill anything that depends on it in `Opened`, not `Opening`.
- **Reflow view** ("Slides / Reflow" in the block window): `SlideReflow` (pure edits), `ReflowViewModel` (drafts; the slide is written only when its box is left or something else acts), `ReflowView`. Anything new in the window that reads or changes slides must call `CommitTyping()` first. Rows refresh on `Items` changes and on undo/redo only: after changing slide *content* from elsewhere, call `Refresh()`. The main box is `SlideThemeApplier.FindBody(slide, ThemeLayoutKind.Slide)`. Overflow flags, "Split to fit" and "Fit" are `ReflowFit` (Core `Models/Library`, no UI): it measures with `CustomSlideTextLayout`, so a change to how custom slide text is drawn changes the flags and Fit with it, and it computes the line height itself (`TextElement.LineHeight` is filled in asynchronously). `ReflowFit.Pages` repeats its pass until the slide breaks stop moving, over the untouched source text.
- The existing Import/Export buttons in `MediaGroupItemEditor` (root `MediaGroupItem`, not `SlideBlock`) are unchanged and unrelated.
- Manual checklists: `docs/superpowers/plans/2026-12-31-slide-block-manual-checklist.md`, `2026-12-31-apply-theme-manual-checklist.md`.

## Global library search

- **Three pieces, host-agnostic.** `GlobalLibrarySearch` (Core `Models/Library`, one per app via `LibraryViewModel.GlobalSearch`, no UI types) searches every library; `GlobalSearchViewModel` holds one search box's state; `GlobalSearchResultsView` lists results and raises `ResultChosen`. The Add Item Find tab (`StartView`) is the only host so far: it owns the search box and Escape/Down keys, and decides what choosing a result does. A second host (e.g. MainView) creates its own view model over the same service.
- **Media files** are listed at any depth into memory on the first search (`MediaFileScanner`, off the UI thread), kept for the app's life and rescanned on the first search of each view model. `Search` itself never touches the disk. `Media/Pasted` under Home is skipped. Songs and slide blocks come from their libraries' own lists.
- A library's own search (library pane, Add Item results page) is unchanged and still top-level only for media.
- A listed file may be gone by the time it is chosen: hosts check `File.Exists` and call `Forget(result)`.
- A long-lived host needs no reset: emptying the box makes the next search rescan, and the service follows `LibraryViewModel.Libraries` being rebuilt.
- A `ListBox` handles Enter itself: act on it from a tunnelling `KeyDown` handler.

## Key file locations

| File | Purpose |
|---|---|
| `HandsLiftedApp.Rendering/SlideRenderer.cs` | SkiaSharp drawing engine (UI-free library) |
| `HandsLiftedApp.Rendering/ThemeSnapshot.cs`, `CustomSlideSnapshot.cs`, `RenderServices.cs` | Plain-value inputs of the builders; font/asset seams |
| `HandsLiftedApp.Rendering/ThemeLayouts.cs` | Layout snapshots, legacy theme conversion and derived layouts |
| `HandsLiftedApp.Data/Models/SlideTheme/BaseSlideTheme.Layouts.cs` | A theme's layout slides, their serialization and change notification |
| `HandsLiftedApp.Core/Views/Designer/` | `SlideThemeDesigner` (tab per layout), `ThemeLayoutDrafts` |
| `HandsLiftedApp.Rendering/Builders/` | The real Song / SongTitle / Scripture / Custom slide spec builders, custom-slide drawer and text layout |
| `HandsLiftedApp.Core/Render/Skia/Builders/` | Same-named Core adapters (runtime slide / live theme -> snapshot -> Rendering builder), `SlideSpecResolver`, `ThemePreviewSpecBuilder` |
| `HandsLiftedApp.Core/Render/Skia/*SnapshotExtensions.cs`, `AvaloniaRenderServices.cs` | `ToSnapshot()` conversions; registers the `avares://`-aware asset source |
| `HandsLiftedApp.Core/Render/Skia/SlideCanvas.cs` | Avalonia Skia host control (code-only, no AXAML) |
| `HandsLiftedApp.Core/Render/Skia/Builders/SlideSpecResolver.cs` | The one shared `Slide -> SlideRenderSpec` switch, logo path resolution |
| `HandsLiftedApp.Rendering.Tests/SlideGoldenImageTests.cs` | Golden-image tests for the renderer; baselines in `HandsLiftedApp.Rendering.Tests/Golden/` |
| `HandsLiftedApp.Core/Undo/` | `UndoStack`, recorders (`PlaylistPropertyRecorder`, `SongEditRecorder`, `CustomSlideEditRecorder`, `ThemeEditRecorder`) and actions |
| `HandsLiftedApp.Tests/TestSupport/DispatcherTestThread.cs` | Run `ReactiveObject` tests on a dispatcher thread |
| `HandsLiftedApp.Core/Render/MotionBackground/MotionBackgroundPlayer.cs` | Motion background playback and cross-fades (no UI) |
| `HandsLiftedApp.Core/Render/MotionBackground/MotionBackgroundLayer.axaml.cs` | Drives the player from the active item (LivePane only) |
| `HandsLiftedApp.Core/Render/MotionBackground/MotionBackgroundObserver.axaml.cs` | The motion background view |
| `HandsLiftedApp.Core/Services/MotionBackgroundService.cs` | What is showing and how faded; create/dispose helpers |
| `Libraries/LibMpv/src/LibMpv.Context/MpvFrameSource.cs` | Renders one context's video on its own thread |
| `Libraries/LibMpv/Avalonia.Controls.LibMpv/SoftwareVideoView.cs` | Avalonia view of a frame source |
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

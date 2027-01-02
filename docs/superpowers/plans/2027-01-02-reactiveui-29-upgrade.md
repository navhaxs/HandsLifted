# Upgrade to ReactiveUI 29

Written 2027-01-02. Steps 1 to 5 are done (branch `reactiveui-29-prep`, not committed; master has moved on since it was cut). The sections
up to "Steps" are the analysis made before building; "What step 3 found" says where it was wrong or short.

## Target

| Package | Now | Target |
|---|---|---|
| `ReactiveUI` | 23.2.28 | replaced by `ReactiveUI.Reactive` 29.0.1 |
| `ReactiveUI.Avalonia` | 12.0.3 | replaced by `ReactiveUI.Avalonia.Reactive` 12.2.0 |
| `Avalonia` (`AvaloniaVersion`) | 12.1.1 | 12.2.2 (floor of `ReactiveUI.Avalonia.Reactive` 12.2.0) |
| `System.Reactive` | 6.1.0 | 7.0.0 (floor of `ReactiveUI.Reactive`) |
| `SkiaSharp` | 3.119.4 | unchanged (matches Avalonia.Skia 12.2.2's floor) |
| `Splat`, `DynamicData.ReactiveUI` pins | 19.4.1, 6.11 | delete (no project references them) |

### Why the `.Reactive` packages

From 24.0 the plain `ReactiveUI` package no longer uses System.Reactive: `Unit` becomes `RxVoid`,
`IScheduler` becomes `ISequencer`, subjects become signals. This code base uses System.Reactive throughout
(Core, Controls, Data, tests, LibVLCSharp). `ReactiveUI.Reactive` keeps `Unit` and `IScheduler` and is the
same engine; the cost is a namespace rename. Moving to the lean package can be a later, separate job.

## What changes between 23 and 29 that matters here

1. **Observation is source-generated (25.0).** `WhenAny*`, `ToProperty`, `ObservableAsPropertyHelper` and
   `Interaction` move to `ReactiveUI.Binding.Reactive`. The generator works from **declared** types; the old
   engine inspected runtime objects. A path it cannot follow is a build warning and then either reads once
   or throws at run time.
2. **Namespaces.** `ReactiveObject`, `ReactiveCommand`, `MessageBus`, `RxSchedulers` are in
   `ReactiveUI.Reactive`; the Avalonia integration is in `ReactiveUI.Avalonia.Reactive`.
3. **Implicit usings (27.0).** The package adds its global usings only where `ImplicitUsings` is on. It is
   off in Core, Data and Controls.
4. **`ToProperty` errors** with no `ThrownExceptions` subscriber are thrown on the producing thread.
5. **Cross-thread delivery** of observed changes is serialised and may skip to the latest value.
6. Not relevant here: `.Unsafe` package split (28), `[RegisterView]` changes (29), routing changes, .NET 8/9
   removal. No XAML references a ReactiveUI namespace.

## Risk found already: `IItemInstance` has no change notification

`Core/Models/RuntimeData/IItemInstance.cs` does not extend `INotifyPropertyChanged`, but `PlaylistInstance`
observes through it:

- line 115: `x => x.SelectedItemAsIItemInstance.ActiveSlide` (the **live slide**)
- lines 308-309: `.SelectedSlideIndex`, `.Slides.Count` (stage display slide count)

By the generator's rules these would stop updating. Fix: `interface IItemInstance : INotifyPropertyChanged`
(the implementers are all `ReactiveObject`s). Expect other cases like this; step 3 makes the build find them.

## Steps

Start after `worktree-design-gallery` is on master (it is over 100 commits ahead), in a new worktree.
Each step is one commit with a green `tools\test.ps1`.

### 1. Preparation, on current versions (done)

- `IItemInstance : INotifyPropertyChanged`.
- Add tests that pin behaviour the generator could change: live slide and slide count follow
  `SelectedSlideIndex`; `LogoBitmap` follows playlist and app preference; `WhenAnyValue` does not re-emit an
  unchanged reference; theme `Calculated*` properties arrive after `RunJobs()`.
- Delete the unused `Splat` and `DynamicData.ReactiveUI` pins.
- Reference `DynamicData` directly (Core, Controls, the LibMpv sample). It only arrived through
  `ReactiveUI` 23, and 24 moved it out. The resolved version is unchanged (9.4.31).

The pinning tests are in `HandsLiftedApp.Tests/Models/ReactiveBehaviourPinningTests.cs`.

### 2. Avalonia 12.2.2 alone (done)

Result, 2027-01-02: only `AvaloniaVersion` changed; `PanAndZoom` and `Xaml.Behaviors.*` did not need
bumping. Full rebuild with no errors and no new warning messages, all tests and golden images pass unchanged,
and a click-through of the running app showed no difference from 12.1.1. Not covered by the click-through:
slide right-click menus, drag and drop, file pickers, video and motion backgrounds, the projector and stage
windows, NDI.

- `Directory.Build.props`: `AvaloniaVersion`. Keep `ReactiveUI.Avalonia` 12.0.3.
- Optional, if restore or behaviour asks for it: `PanAndZoom` and `Xaml.Behaviors.*` to 12.2.0.
- Full rebuild, tests, golden images, a click-through. This keeps Avalonia regressions apart from
  ReactiveUI ones. Follow the checks in `AVALONIA_12_UPGRADE_NOTES.md`.

### 3. The switch (done)

#### What step 3 found

- **The new `AvaloniaScheduler` always posts; the old one ran inline on the UI thread.** This changed behaviour
  (a moved slide flashed others, a Sync lost the held slide). `ImmediateAvaloniaScheduler` (Core `Utils`)
  restores it; `App.OnFrameworkInitializationCompleted` and `DispatcherTestThread` install it. Only tests
  caught this.
- The generator cannot follow `x?.WhenAnyValue(...)` or a parenthesised lambda (`(x => x.A)`). It is error
  RXUIBIND021, whether or not it is listed in the guard.
- `Switch()` is ambiguous with the generator's own: use `SwitchLatest()` (Core `Utils`).
- `AvaloniaScheduler` moved to `ReactiveUI.Primitives.Reactive.Concurrency`.
- View-model `WhenActivated` no longer passes a `CompositeDisposable`.
- `ReactiveObject.PropertyChangedHandler` is now `_propertyChangedHandler` (two tests reflect on it).
- `SlideEditorStandalone` lost its state saving (the untyped helpers are gone, and the loaded state was unused).
- `HandsLifted.FetchBible`, `SongSelectImporter`, `Browser`: references and usings renamed, not built
  (the first two already fail to restore on a missing `Avalonia.Diagnostics` version).
- `tools\test.ps1 -Repeat` with screenshot tests needs `-Parallel 1`, or runs fight over the PNG files.

#### The plan as written


Packages
- `Directory.Packages.props`: as in the table.
- Change every reference in one commit; the two families must not be mixed. In the solution: Controls,
  Core, Data, Importer.GoogleSlides, Importer.OnlineSongLyrics, PropertyGridControl, UiTests, Common,
  XTransitioningContentControl, AvaloniaNDI (+ Sample), Avalonia.Controls.LibMpv (+ Sample),
  LibVLCSharp.Avalonia (+ Sample), PowerPointConverterSampleApp. Drop references that are unused.
- Outside the solution: FetchBible, SongSelectImporter, the Android sample. Update or leave; they are not
  built. `*- Backup.*.csproj`: ignore.

Code
- `using ReactiveUI;` to `using ReactiveUI.Reactive;` (about 150 directives);
  `ReactiveUI.Avalonia` to `ReactiveUI.Avalonia.Reactive`.
- `<Using Include="ReactiveUI.Binding.Reactive" />` in the projects without implicit usings that observe or
  use `ToProperty` / `Interaction`. Per project, not in `Directory.Build.props`: `Rendering` must stay free
  of ReactiveUI.
- `HandsLiftedApp.Tests/TestSupport/DispatcherTestThread.cs`: fully qualified `RxAppBuilder`,
  `RxSchedulers`, `AvaloniaScheduler`.
- `InteractionContext<,>` parameters in `GroupItemsEditor` and `SongEditorWindow`: these look like dead
  handlers; delete them if unregistered.

Guard (add before the first build, in `Directory.Build.props`)

```xml
<WarningsAsErrors>$(WarningsAsErrors);RXUIBIND003;RXUIBIND006;RXUIBIND010;RXUIBIND012;RXUIBIND013;RXUIBIND015;RXUIBIND016</WarningsAsErrors>
```

Without it these disappear among the existing warnings (`-clp:ErrorsOnly` hides them). Fix each at the call
site (make the declared type notify, make a nested type `internal`). Do not silence them; use an `Unsafe`
overload only where there is no typed path.

### 4. Verify

Result, 2027-01-02: full rebuild with no errors; all tests pass once; golden images unchanged. With
`-Repeat 15 -Parallel 1`, 224 of 225 batches passed. The failure was
`SlideBlockIndexTests.EditingARegisteredBlock_...`: its `ParseFile` opens the file without write sharing, so a
poll can lock out the debounced save, which is not retried (see `TestSupport/SharedFile.cs`). The test and the
save code are unchanged by this branch. Fixed afterwards in the test (`ParseFile` now reads through
`SharedFile`); the class then passed 30 runs in a row. In the running app these behaved: slide navigation, live pane, projector,
stage display, logo change, motion background change and speed, undo / redo, slide marks, the file dialogs for
Add Item, PDF import, logo and motion video, theme designer list, thumbnail zoom, library search, PDF import.
The warning log held only XAML binding messages, no exceptions.

Not checked: output window names (NDI was off), moving slides (needs a real drag), "Change file" on a
PowerPoint (no test file; it uses the same dialog handler as the others), PowerPoint import, NDI. The
SongSelect browser window is not opened anywhere in the app, only by `Demos/AvaloniaWebDemo`.

Found on the way, not caused by the upgrade: a PDF page with no background of its own exports as transparent
except its top left ninth (`HandsLiftedApp.Importer.PDF/ConvertPDF.cs`, `FPDFBitmapFillRect` uses the
unscaled page size), so black text is unreadable on the projector.

- Clean rebuild of the whole solution; `tools\test.ps1`, then `-NoBuild -Repeat 15` (timing).
- Golden images unchanged.
- Live app (`tools\devtools.ps1 start`), checking `/logs?level=Warning` too:
  - slide navigation, live pane, projector, stage display slide count and next slide
  - logo change, motion background change and speed, output window names
  - undo / redo, slide marks, moving slides
  - file dialogs (Add Item, import, replace presentation): these go through `Interaction`
  - theme designer list, thumbnail zoom, library search, SongSelect browser window
  - a PowerPoint or PDF import (notifications from a worker thread)
- Observation of Avalonia properties (`Bounds`, `IsVisible`, `ItemsSource`, `Text`) is the part tests are
  least likely to cover; check those views by eye.

### 5. Tidy

- `CLAUDE.md`: the `WhenAnyValue` 7-property note, the Avalonia version, the ReactiveUI package names and a
  note that observed paths need notifying declared types.

## Unknowns the first build settles

- Extension method ambiguities between `ReactiveUI.Primitives`, ReactiveUI and `System.Reactive`
  (`DisposeWith` is the likely one).
- Whether the new `AvaloniaScheduler` runs inline or posts when already on the UI thread; several tests
  depend on `RunJobs()` timing.
- Whether `WhenAnyValue` still suppresses unchanged values (the guide does not say).

## Timing

29.0.0 (2026-12-31) had a regression fixed by 29.0.1 a day later, and `ReactiveUI.Avalonia` 12.2.0 was
published on 2027-01-02. Steps 1 and 2 can go now. Wait a week or two before step 3 and take the newest
29.x and 12.2.x then.

## Sources

- https://github.com/reactiveui/ReactiveUI/releases (24.0.0 to 29.0.1)
- https://github.com/reactiveui/ReactiveUI.Avalonia/releases/tag/v12.2.0
- https://reactiveui.net/documentation/upgrading/reactiveui-binding-migration

# Apply a Theme to a Slide Block Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The slide block editor window can copy one of the open playlist's theme layouts onto its slides, once, as one undo step.

**Architecture:** A pure applier turns a `LayoutSnapshot` (from `ThemeLayouts.Resolve`, the only place that derives layouts) into edits of a `CustomSlide`, using `ThemeLayoutDrafts.FromSnapshot` to materialise the layout. Elements it adds carry a new persisted flag, `SlideElement.FromTheme`, so a re-apply can replace them. An `ApplyThemeAction` on the window's `UndoStack` holds before/after `SlideSnapshot`s per slide, and tells any open `CustomSlideEditRecorder` that the change is not its own.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, SkiaSharp, ReactiveUI, MSTest

**Spec:** `docs/superpowers/specs/2026-12-31-slide-block-themes-design.md`, section "Applying a theme to a slide block" (stage 3).

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shellouts.
- `HandsLiftedApp.Data` stays Avalonia-free. No rendering code changes in this stage; never run `UPDATE_GOLDENS=1`.
- Slide element list: index 0 is frontmost. `LayoutSnapshot.Items` is back to front.
- Every new element property goes into `ElementState` (Key and CopyTo), or undo loses it.
- Buttons in editor windows are `Focusable="False"`.
- Before building: `$env:NUGET_PACKAGES='E:\RiderProjects\HandsLifted\global-packages'`.
- Tests: `tools\test.ps1 -Project <Tests|UiTests|RenderingTests> -Filter <name>`, in the foreground with a timeout. No unfiltered `dotnet test`, no `2>&1` on the script, no hand-written wait loops.
- Never write to `H:` or `D:`. Launch the app only through `tools\devtools.ps1` with its empty profile.

## Readings of the spec this plan assumes (confirmed by the user)

1. A box the theme *creates* (Copyright, Header) is marked `FromTheme`. On re-apply it is removed only if still empty and the new layout has no such box; if you typed into it, it stays.
2. A theme-added image or fixed text that you have since moved or edited is still replaced on re-apply. Duplicating it, or giving it a role, makes it yours.
3. Body text is looked for in this order: the box with the target role, then the Body/Title box, then the largest box with no role that the theme did not add. A slide whose only text boxes are Header/Copyright is left alone.
4. If the chosen layout has no Body (or Title) box, background and images are still applied and your text is not moved.
5. "Right-clicking a slide offers any other layout" = every theme, each with the layouts of its type (a General theme offers only Slide).
6. Motion themes are offered; only their still background colour and image are copied.
7. Applying clears the slide editor's own undo history for the slides it changed (its steps are whole-slide states and would silently revert the theme).

---

### Task 1: Mark elements that came from a theme

**Files:**
- Modify: `HandsLiftedApp.Data/Models/SlideElement/SlideElement.cs`
- Modify: `HandsLiftedApp.Core/Undo/CustomSlideEditRecorder.cs`
- Modify: `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/SlideElementCommands.cs`
- Test: `HandsLiftedApp.Tests/Undo/SlideElementFromThemeTests.cs` (new)

**Produces:** `bool SlideElement.FromTheme`; `ElementState.FromTheme`.

- [ ] **Step 1: Write failing tests** (run bodies in `DispatcherTestThread.Run`):
  - a `CustomSlide` with a `FromTheme` text and image element round-trips through `XmlSerializer(typeof(CustomSlide))`;
  - XML of an element with `FromTheme == false` does not contain `FromTheme`;
  - with a `CustomSlideEditRecorder`, delete a `FromTheme` element, undo, and it is still `FromTheme`;
  - `SlideElementCommands.Duplicate` gives `FromTheme == false`; `SetRole` clears it on the box it is given.
- [ ] **Step 2: Implement.** In `SlideElement` (add `using System.ComponentModel;`):

```csharp
private bool _fromTheme;

/// <summary>Added by "Apply theme": the next apply replaces it.</summary>
[DefaultValue(false)]
public bool FromTheme { get => _fromTheme; set => this.RaiseAndSetIfChanged(ref _fromTheme, value); }
```

`DefaultValue` keeps unmarked elements' XML (including themes' `LayoutsXml`) unchanged.

In `ElementState`: add `public bool FromTheme { get; init; }`; in `CopyTo` add `if (element.FromTheme != FromTheme) element.FromTheme = FromTheme;`; set `FromTheme = t.FromTheme` / `i.FromTheme` in `Of`; append `|{FromTheme}` to both `TextState.Key` and `ImageState.Key`.

In `Duplicate`: `copy.FromTheme = false;`. In `SetRole`: `element.FromTheme = false;`.
- [ ] **Step 3: Run** `tools\test.ps1 -Project Tests -Filter "SlideElement|CustomSlideEdit|ThemeEdit|ThemeLayout"`. Expected: pass.
- [ ] **Step 4: Commit** `feat: mark slide elements added by a theme` (end with `Co-Authored-By: Claude Sonnet 5.6 <noreply@anthropic.com>`; same for every commit below).

### Task 2: The applier

**Files:**
- Create: `HandsLiftedApp.Core/Models/Library/SlideThemeApplier.cs`
- Test: `HandsLiftedApp.Tests/Models/Library/SlideThemeApplierTests.cs`

**Consumes:** `ThemeLayoutDrafts.FromSnapshot(LayoutSnapshot)`, `ThemeLayouts.Resolve`.
**Produces:** `SlideThemeApplier.DefaultKind`, `.FindBody`, `.Apply(CustomSlide, LayoutSnapshot, ThemeLayoutKind) : bool`.

- [ ] **Step 1: Write failing tests.** Build layouts as theme layouts (`theme.SetLayouts(slide, songTitle, stanza, first, following)`), then `ThemeLayouts.Resolve(theme.ToSnapshot(), kind)`. Cases:
  - Body-role box wins over a larger unmarked box; else the largest unmarked; a `FromTheme` unmarked box is never chosen; image-only slide returns false and is unchanged;
  - body keeps its text and takes X/Y/Width/Height, font, size, alignment, colours, shadow, autofit;
  - SongTitle: body becomes `Title`, an empty `FromTheme` Copyright box appears; Stanza afterwards: box is `Body` again and the empty Copyright box is gone; with text typed into Copyright it stays;
  - FirstSlide adds an empty Header;
  - art in front of the placeholder ends up in front of the user's elements, art behind ends up behind, all `FromTheme`;
  - applying twice gives an equal `SlideSnapshot` (no duplicates);
  - the user's other text and image are unchanged; background colour, image and opacity are copied.
- [ ] **Step 2: Implement.**

```csharp
using System;
using System.Linq;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>Copies a theme layout onto a free custom slide, once. No link to the theme is kept.</summary>
public static class SlideThemeApplier
{
    public static ThemeLayoutKind DefaultKind(SlideThemeType type) => type switch
    {
        SlideThemeType.SongTheme => ThemeLayoutKind.Stanza,
        SlideThemeType.ScriptureTheme => ThemeLayoutKind.FollowingSlides,
        _ => ThemeLayoutKind.Slide,
    };

    private static TextRole BodyRole(ThemeLayoutKind kind) =>
        kind == ThemeLayoutKind.SongTitle ? TextRole.Title : TextRole.Body;

    /// <summary>The box holding the slide's own main text, or null.</summary>
    public static TextElement? FindBody(CustomSlide slide, ThemeLayoutKind kind)
    {
        var wanted = BodyRole(kind);
        var other = wanted == TextRole.Title ? TextRole.Body : TextRole.Title;
        var texts = slide.SlideElements.OfType<TextElement>().ToList();
        return texts.FirstOrDefault(t => t.Role == wanted)
               ?? texts.FirstOrDefault(t => t.Role == other)
               // stable sort: of equal boxes the frontmost wins
               ?? texts.Where(t => t.Role == TextRole.None && !t.FromTheme)
                   .OrderByDescending(t => (long)t.Width * t.Height).FirstOrDefault();
    }

    /// <summary>False, changing nothing, for a slide with no text of its own to lay out.</summary>
    public static bool Apply(CustomSlide slide, LayoutSnapshot layout, ThemeLayoutKind kind)
    {
        var body = FindBody(slide, kind);
        if (body == null) return false;

        var source = ThemeLayoutDrafts.FromSnapshot(layout); // fresh element objects for every slide
        var items = source.SlideElements.ToList();           // index 0 is frontmost
        static bool IsPlaceholder(SlideElement e) => e is TextElement { Role: not TextRole.None };

        var first = items.FindIndex(IsPlaceholder);
        var front = items.Take(Math.Max(first, 0)).ToList();
        var behind = items.Skip(front.Count).Where(e => !IsPlaceholder(e)).ToList();
        var placeholders = items.OfType<TextElement>().Where(t => t.Role != TextRole.None).ToList();

        var elements = slide.SlideElements;
        for (var i = elements.Count - 1; i >= 0; i--)
        {
            var element = elements[i];
            if (!element.FromTheme || ReferenceEquals(element, body)) continue;
            // a box the theme made for you to fill: kept once filled, or when this layout has it too
            if (element is TextElement { Role: not TextRole.None } box
                && (box.Text.Length > 0 || placeholders.Any(p => p.Role == box.Role))) continue;
            elements.RemoveAt(i);
        }

        foreach (var placeholder in placeholders)
        {
            var isBody = placeholder.Role == BodyRole(kind);
            if (!isBody && placeholder.Role is TextRole.Body or TextRole.Title) continue;

            var target = isBody
                ? body
                : elements.OfType<TextElement>().FirstOrDefault(t => t.Role == placeholder.Role && !ReferenceEquals(t, body));
            if (target != null)
            {
                Restyle(target, placeholder);
            }
            else
            {
                placeholder.FromTheme = true;
                elements.Add(placeholder);
            }
        }

        var at = 0;
        foreach (var art in front)
        {
            art.FromTheme = true;
            elements.Insert(at++, art);
        }

        foreach (var art in behind)
        {
            art.FromTheme = true;
            elements.Add(art);
        }

        slide.BackgroundArgb = source.BackgroundArgb;
        slide.BackgroundGraphicFilePath = source.BackgroundGraphicFilePath;
        slide.BackgroundOpacity = source.BackgroundOpacity;
        return true;
    }

    // position, style and role from the placeholder; the text and the mark stay the box's own
    private static void Restyle(TextElement box, TextElement placeholder)
    {
        var text = box.Text;
        var fromTheme = box.FromTheme;
        ElementState.Of(placeholder).CopyTo(box);
        box.Text = text;
        box.FromTheme = fromTheme;
    }
}
```

- [ ] **Step 3: Run** `tools\test.ps1 -Project Tests -Filter SlideThemeApplier`. Expected: pass.
- [ ] **Step 4: Commit** `feat: copy a theme layout onto a custom slide`.

### Task 3: One undo step, invisible to slide editors, portable images

**Files:**
- Create: `HandsLiftedApp.Core/Undo/ApplyThemeAction.cs` (with `ExternalSlideEdit`)
- Create: `HandsLiftedApp.Core/Models/Library/SlideThemeApply.cs`
- Modify: `HandsLiftedApp.Core/Undo/CustomSlideEditRecorder.cs`
- Test: `HandsLiftedApp.Tests/Undo/ApplyThemeTests.cs`

**Produces:** `SlideThemeApply.Execute(UndoStack, IReadOnlyList<CustomSlide>, BaseSlideTheme, ThemeLayoutKind, string? mediaLibraryPath) : int` (slides changed).

- [ ] **Step 1: Write failing tests** (`DispatcherTestThread.Run`; `Dispatcher.UIThread.RunJobs()` after building themes; temp directory as media library):
  - apply to three slides (one image only) returns 2, `CanUndo`; one `Undo` restores every slide's `SlideSnapshot`; `Redo` re-applies; a second apply returns 0 and records nothing;
  - with a `CustomSlideEditRecorder` on a slide (its own stack, with one earlier text edit): after apply its stack has no steps, and no step appears on block Undo/Redo; a later manual edit is recorded normally;
  - text typed after applying survives block Undo then Redo;
  - a theme image outside the library is copied under `Media\Images` and referenced there; an `avares://` path is left alone; with no library configured, `MediaLibraryNotConfiguredException` is thrown and no slide changed.
- [ ] **Step 2: Refactor the recorder.** Move the body of `CustomSlideEditRecorder.Write` (except the final `_last =` line) into `public void SlideSnapshot.WriteTo(CustomSlide slide)`; `Write` becomes `target.WriteTo(_slide); _last = SlideSnapshot.Of(_slide);`. Replace `OnChanged` with:

```csharp
private void OnChanged()
{
    if (ExternalSlideEdit.IsEditing(_slide))
    {
        // Not this editor's edit. Its steps hold whole-slide states and would take it back: drop them.
        _last = SlideSnapshot.Of(_slide);
        _stack.Clear();
        return;
    }

    if (_stack.IsApplying || _batchDepth > 0) return;
    Flush(null);
}
```

- [ ] **Step 3: Implement the action.**

```csharp
namespace HandsLiftedApp.Core.Undo
{
    /// <summary>Marks a slide as being changed from outside its editor. UI thread only.</summary>
    internal static class ExternalSlideEdit
    {
        private static readonly HashSet<CustomSlide> Slides = new();

        public static bool IsEditing(CustomSlide slide) => Slides.Contains(slide);

        public static IDisposable Begin(CustomSlide slide) => new Scope(slide);

        private sealed class Scope : IDisposable
        {
            private readonly CustomSlide _slide;
            private readonly bool _added;
            public Scope(CustomSlide slide) { _slide = slide; _added = Slides.Add(slide); }
            public void Dispose() { if (_added) Slides.Remove(_slide); }
        }
    }

    internal sealed class ApplyThemeAction : IUndoableAction
    {
        private sealed class Change
        {
            public CustomSlide Slide = null!;
            public SlideSnapshot Before = null!;
            public SlideSnapshot After = null!;
        }

        private readonly List<Change> _changes;

        private ApplyThemeAction(List<Change> changes) => _changes = changes;

        public string Description => "Apply Theme";

        /// <summary>Applies <paramref name="edit"/> to each slide; null if nothing changed.</summary>
        public static ApplyThemeAction? Run(IEnumerable<CustomSlide> slides, Action<CustomSlide> edit, out int changed)
        {
            var changes = new List<Change>();
            foreach (var slide in slides)
            {
                var before = SlideSnapshot.Of(slide);
                using (ExternalSlideEdit.Begin(slide)) edit(slide);
                var after = SlideSnapshot.Of(slide);
                if (!before.Equals(after)) changes.Add(new Change { Slide = slide, Before = before, After = after });
            }

            changed = changes.Count;
            return changed == 0 ? null : new ApplyThemeAction(changes);
        }

        // Each direction remembers what it replaces, so later edits in a slide editor come back with the other one.
        public void Do()
        {
            foreach (var c in _changes)
            {
                c.Before = SlideSnapshot.Of(c.Slide);
                Write(c.Slide, c.After);
            }
        }

        public void Undo()
        {
            foreach (var c in _changes)
            {
                c.After = SlideSnapshot.Of(c.Slide);
                Write(c.Slide, c.Before);
            }
        }

        private static void Write(CustomSlide slide, SlideSnapshot state)
        {
            using (ExternalSlideEdit.Begin(slide)) state.WriteTo(slide);
        }

        public bool TryMerge(IUndoableAction next) => false;
    }
}
```

The action is `Record`ed (already applied), not `Execute`d. Slides are held by reference: group slide delete/undo puts the same object back.

- [ ] **Step 4: Implement the entry point.** Images are localised once, before any slide is touched. Built-in `avares://` images stay as they are (block files can reference them on any machine).

```csharp
public static class SlideThemeApply
{
    public static int Execute(UndoStack stack, IReadOnlyList<CustomSlide> slides, BaseSlideTheme theme,
        ThemeLayoutKind kind, string? mediaLibraryPath)
    {
        var targets = slides.Where(s => SlideThemeApplier.FindBody(s, kind) != null).ToList();
        if (targets.Count == 0) return 0;

        var layout = ThemeLayouts.Resolve(theme.ToSnapshot(), kind);
        layout = layout with
        {
            BackgroundGraphicPath = Localise(layout.BackgroundGraphicPath, mediaLibraryPath),
            Items = layout.Items.Select(item => item is ArtItem { Element: ImageElementSnapshot image }
                ? new ArtItem(image with { FilePath = Localise(image.FilePath, mediaLibraryPath) ?? "" })
                : item).ToList(),
        };

        var action = ApplyThemeAction.Run(targets, s => SlideThemeApplier.Apply(s, layout, kind), out var changed);
        if (action != null) stack.Record(action);
        return changed;
    }

    private static string? Localise(string? path, string? library) =>
        !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && File.Exists(path)
            ? PortableAssetCopier.ImportIntoMediaLibrary(path, library)
            : path;
}
```

(`avares://` is not fully qualified, so it passes through.)
- [ ] **Step 5: Run** `tools\test.ps1 -Project Tests -Filter "ApplyTheme|CustomSlideEdit|SlideBlock|ThemeEdit"`. Expected: pass.
- [ ] **Step 6: Commit** `feat: apply a theme to slides as one undo step`.

### Task 4: "Apply theme" button in the block editor

**Files:**
- Modify: `HandsLiftedApp.Core/Views/Editors/SlideBlockEditorWindow.axaml(.cs)`
- Test: `HandsLiftedApp.UiTests/SlideBlockEditorUiTests.cs`

**Produces:** `internal void SlideBlockEditorWindow.ApplyTheme(BaseSlideTheme theme, ThemeLayoutKind kind, IReadOnlyList<CustomSlide> slides)`.

`ThemePickerComboBox` is not used: its targets filter to song or scripture themes, and this is an action, not a selection. Reuse `ThemePickerItems.GroupOrder` and `GroupTitle`.

- [ ] **Step 1: Write a failing UI test.** Add a General theme with a distinctive Slide layout to `Globals.Instance.MainViewModel!.Playlist.Designs` (remove it afterwards), open a two-slide block, pick it with `FindFlyoutMenuItem(name)` / `ClickInPopup()`. Assert both slides' boxes moved, the status says `Applied to 2 slides`, `Undo` restores both, and the library file is written (poll with the file's `WaitFor`). Also: with a text box being edited inline, applying keeps the typed text. Take a screenshot and read it.
- [ ] **Step 2: XAML.** In the banner's right-hand `StackPanel`, before `SaveStatus`:

```xml
<TextBlock Name="ApplyStatus" VerticalAlignment="Center" Opacity="0.7" Margin="0,0,6,0" />
<Button Name="ApplyThemeButton" Content="Apply theme" Focusable="False">
    <Button.Flyout>
        <MenuFlyout Placement="BottomEdgeAlignedRight" Opening="ApplyThemeFlyout_OnOpening" />
    </Button.Flyout>
</Button>
```

- [ ] **Step 3: Code.**

```csharp
private void ApplyThemeFlyout_OnOpening(object? sender, EventArgs e)
{
    var flyout = (MenuFlyout)sender!;
    flyout.Items.Clear();
    var themes = Globals.Instance.MainViewModel?.Playlist?.Designs.ToList() ?? new List<BaseSlideTheme>();
    foreach (var type in ThemePickerItems.GroupOrder)
    {
        var group = themes.Where(t => t.Type == type).ToList();
        if (group.Count == 0) continue;
        flyout.Items.Add(new MenuItem { Header = ThemePickerItems.GroupTitle(type), IsEnabled = false });
        foreach (var theme in group)
        {
            var item = new MenuItem { Header = theme.Name.Replace("_", "__") };
            item.Click += (_, _) => ApplyTheme(theme, SlideThemeApplier.DefaultKind(theme.Type), AllSlides());
            flyout.Items.Add(item);
        }
    }
}

private IReadOnlyList<CustomSlide> AllSlides() =>
    DataContext is SlideBlockEditorViewModel vm
        ? vm.Block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToList()
        : new List<CustomSlide>();

internal void ApplyTheme(BaseSlideTheme theme, ThemeLayoutKind kind, IReadOnlyList<CustomSlide> slides)
{
    if (DataContext is not SlideBlockEditorViewModel vm) return;

    // commit what is being typed, so it is part of the "before" state
    foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.EndEditing();

    try
    {
        var changed = SlideThemeApply.Execute(vm.UndoStack, slides, theme, kind,
            Globals.Instance.AppPreferences?.MediaLibraryPath);
        ApplyStatus.Text = changed switch
        {
            0 => "Nothing to change",
            1 => "Applied to 1 slide",
            _ => $"Applied to {changed} slides",
        };
    }
    catch (Exception ex) when (ex is MediaLibraryNotConfiguredException or IOException or UnauthorizedAccessException)
    {
        Log.Error(ex, "Could not apply theme {Theme}", theme.Name);
        MessageBus.Current.SendMessage(new MessageWindowViewModel { Title = "Couldn't apply the theme", Content = ex.Message });
    }

    // so that Ctrl+Z reaches this window's history, not the slide editor's (just emptied)
    // (the ListBox itself takes no focus; its selected item does)
    var strip = Editor.FindControl<ListBox>("Thumbstrip");
    strip?.ContainerFromIndex(strip.SelectedIndex)?.Focus();
}
```

- [ ] **Step 4: Add a UI assertion** that Ctrl+Z right after applying undoes it.
- [ ] **Step 5: Run** `tools\test.ps1 -Project UiTests -Filter SlideBlockEditor`. Expected: pass.
- [ ] **Step 6: Commit** `feat: apply theme from the slide block editor`.

### Task 5: Any layout from a slide's context menu

**Files:**
- Modify: `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/MediaGroupItemEditor.axaml(.cs)`
- Test: `HandsLiftedApp.UiTests/SlideBlockEditorUiTests.cs`

- [ ] **Step 1: Write failing UI tests:** right-click slide 2, "Apply layout" > a Song theme > "Song title" changes only slide 2 and adds Copyright; the menu item is hidden on a media slide and in a non-block group editor.
- [ ] **Step 2: XAML.** Add `Opening="SlideMenu_OnOpening"` to the `ContextMenu` and, as its last child, `<MenuItem Header="Apply layout" Tag="ApplyLayout" />`.
- [ ] **Step 3: Code.**

```csharp
private void SlideMenu_OnOpening(object? sender, CancelEventArgs e)
{
    if (sender is not ContextMenu menu) return;
    var parent = menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "ApplyLayout"));
    if (parent == null) return;

    var slide = (menu.DataContext as MediaGroupItem.SlideItem ?? Thumbstrip.SelectedItem as MediaGroupItem.SlideItem)?.SlideData;
    var window = TopLevel.GetTopLevel(this) as SlideBlockEditorWindow;
    parent.IsVisible = window != null && slide != null;
    if (window == null || slide == null) return;

    var themes = Globals.Instance.MainViewModel?.Playlist?.Designs.ToList() ?? new List<BaseSlideTheme>();
    parent.ItemsSource = ThemePickerItems.GroupOrder
        .SelectMany(type => themes.Where(t => t.Type == type))
        .Select(theme => new MenuItem
        {
            Header = theme.Name.Replace("_", "__"),
            ItemsSource = ThemeLayoutDrafts.KindsOf(theme.Type).Select(kind =>
            {
                var item = new MenuItem { Header = LayoutName(kind) };
                item.Click += (_, _) => window.ApplyTheme(theme, kind, new[] { slide });
                return item;
            }).ToList(),
        }).ToList();
}
```

Make `SlideThemeDesigner.TabHeader` `internal static` and use it as `LayoutName` (do not copy the names). If `menu.DataContext` turns out not to be the slide, the selected item is (right-press selects); assert that in the test.
- [ ] **Step 4: Run** `tools\test.ps1 -Project UiTests -Filter SlideBlockEditor`. Expected: pass. For the nested submenu in headless, raise `MenuItem.ClickEvent` on the leaf after opening the menu.
- [ ] **Step 5: Commit** `feat: apply any theme layout to one block slide`.

### Task 6: Docs and a check in the running app

**Files:**
- Modify: `CLAUDE.md` (under "Slide blocks"), the spec's status line
- Create: `docs/superpowers/plans/2026-12-31-apply-theme-manual-checklist.md`

- [ ] **Step 1: CLAUDE.md:** add a bullet: Apply theme is a one-time copy (`SlideThemeApplier`), theme-added elements carry `FromTheme`, one `ApplyThemeAction` per apply; any code changing a slide from outside its editor wraps it in `ExternalSlideEdit.Begin`, or open slide recorders record it.
- [ ] **Step 2: Run** `tools\test.ps1` (all projects, timeout 600000). Expected: pass.
- [ ] **Step 3: In the running app** (`tools\devtools.ps1 start`; open submenus with `IsSubMenuOpen`, see CLAUDE.md): make a block with two text slides and one media slide, apply a theme with a fixed image, re-apply, right-click > Song title, Undo/Redo, add the block to the playlist and check the slide. `shot` and read each step; `stop` afterwards. Note in the checklist what needs a real mouse.
- [ ] **Step 4: Commit** `docs: apply theme to slide blocks`.

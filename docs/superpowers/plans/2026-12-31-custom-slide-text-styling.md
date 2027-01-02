# Custom slide text styling (themes stage 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans, task by task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Give custom slides what theme layouts will need: text roles, drop shadow, autofit, numeric font weight and background opacity.

**Architecture:** New properties on the Data models, carried through immutable snapshots to the one drawer (`CustomSlideDrawer`), recorded by `CustomSlideEditRecorder`, edited from `CustomSlideToolbar`. Every default reproduces today's look.

**Tech Stack:** C#, Avalonia 12.1, SkiaSharp, ReactiveUI, MSTest.

**Spec:** `docs/superpowers/specs/2026-12-31-slide-block-themes-design.md` (stage 1).

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shell commands.
- Work in this worktree only (`.claude/worktrees/slide-block-themes`).
- `HandsLiftedApp.Data` stays Avalonia-free; `HandsLiftedApp.Rendering` depends only on SkiaSharp and Serilog.
- Existing saved files and existing golden images must be unchanged. Never run `UPDATE_GOLDENS=1` to make an existing golden pass.
- Toolbar buttons set `Focusable="False"`.
- Tests: `tools\test.ps1 -Project <RenderingTests|Tests|UiTests> -Filter <name>`.
- Before Task 1, run `tools\test.ps1` once and record any failures that already exist.

---

### Task 1: Model properties, saved format and undo

**Files:**
- Modify: `HandsLiftedApp.Data/Models/SlideElement/SlideElement.cs`, `HandsLiftedApp.Data/Models/Slides/CustomSlide.cs`, `HandsLiftedApp.Core/Undo/CustomSlideEditRecorder.cs`
- Test: `HandsLiftedApp.Tests/Models/TextElementStyleTests.cs`, `HandsLiftedApp.Tests/Undo/CustomSlideEditRecorderTests.cs`

**Produces:** `TextRole { None, Body, Title, Copyright, Header }`; `TextElement.Role`, `ShadowEnabled`, `ShadowOffsetX`, `ShadowOffsetY`, `ShadowBlurRadius`, `ShadowArgb`, `AutofitEnabled`, `AutofitMinFontSizeRatio`; `CustomSlide.BackgroundOpacity`.

- [ ] **Step 1: Failing tests**

```csharp
// TextElementStyleTests
[TestMethod]
public Task NewStyleProperties_RoundTrip_AndDefaultOff() => DispatcherTestThread.Run(() =>
{
    var fresh = new TextElement();
    Assert.AreEqual(TextRole.None, fresh.Role);
    Assert.IsFalse(fresh.ShadowEnabled);
    Assert.IsFalse(fresh.AutofitEnabled);
    Assert.AreEqual(100, new CustomSlide().BackgroundOpacity);

    var slide = new CustomSlide { BackgroundOpacity = 40 };
    slide.SlideElements.Add(new TextElement
    {
        Role = TextRole.Body, ShadowEnabled = true, ShadowOffsetX = 3, ShadowOffsetY = 4, ShadowBlurRadius = 5,
        ShadowArgb = ArgbColor.Parse("#ff0000"), AutofitEnabled = true, AutofitMinFontSizeRatio = 0.7M,
    });
    var serializer = new XmlSerializer(typeof(CustomSlide));
    var writer = new StringWriter();
    serializer.Serialize(writer, slide);
    var loaded = (CustomSlide)serializer.Deserialize(new StringReader(writer.ToString()))!;

    Assert.AreEqual(40, loaded.BackgroundOpacity);
    var t = (TextElement)loaded.SlideElements[0];
    Assert.AreEqual(TextRole.Body, t.Role);
    Assert.IsTrue(t.ShadowEnabled);
    Assert.AreEqual(3M, t.ShadowOffsetX);
    Assert.AreEqual(4M, t.ShadowOffsetY);
    Assert.AreEqual(5M, t.ShadowBlurRadius);
    Assert.AreEqual(ArgbColor.Parse("#ff0000"), t.ShadowArgb);
    Assert.IsTrue(t.AutofitEnabled);
    Assert.AreEqual(0.7M, t.AutofitMinFontSizeRatio);
    return Task.CompletedTask;
});

// CustomSlideEditRecorderTests
[TestMethod]
public Task NewStyleProperties_AreUndoable() => DispatcherTestThread.Run(() =>
{
    var (slide, stack, _) = Open();
    var el = (TextElement)slide.SlideElements[0];
    var changes = new Action[]
    {
        () => el.Role = TextRole.Title, () => el.ShadowEnabled = true, () => el.ShadowOffsetX = 9,
        () => el.ShadowOffsetY = 1, () => el.ShadowBlurRadius = 2, () => el.ShadowArgb = ArgbColor.Parse("#00ff00"),
        () => el.AutofitEnabled = true, () => el.AutofitMinFontSizeRatio = 0.8M, () => slide.BackgroundOpacity = 30,
    };
    foreach (var change in changes) change();
    while (stack.CanUndo) stack.Undo();

    Assert.AreEqual(TextRole.None, el.Role);
    Assert.IsFalse(el.ShadowEnabled);
    Assert.AreEqual(0M, el.ShadowOffsetX);
    Assert.AreEqual(8M, el.ShadowOffsetY);
    Assert.AreEqual(20M, el.ShadowBlurRadius);
    Assert.AreEqual(ArgbColor.Black, el.ShadowArgb);
    Assert.IsFalse(el.AutofitEnabled);
    Assert.AreEqual(0.5M, el.AutofitMinFontSizeRatio);
    Assert.AreEqual(100, slide.BackgroundOpacity);
    return Task.CompletedTask;
});
```

- [ ] **Step 2:** `tools\test.ps1 -Project Tests -Filter NewStyleProperties` fails to compile.

- [ ] **Step 3: Implement.** In `SlideElement.cs`, above `TextElement`:

```csharp
/// <summary>Which theme placeholder a text box is. A slide or layout has at most one box per role.</summary>
public enum TextRole { None, Body, Title, Copyright, Header }
```

In `TextElement`:

```csharp
private TextRole _role;
public TextRole Role { get => _role; set => this.RaiseAndSetIfChanged(ref _role, value); }

private bool _shadowEnabled;
public bool ShadowEnabled { get => _shadowEnabled; set => this.RaiseAndSetIfChanged(ref _shadowEnabled, value); }

private decimal _shadowOffsetX;
public decimal ShadowOffsetX { get => _shadowOffsetX; set => this.RaiseAndSetIfChanged(ref _shadowOffsetX, value); }

private decimal _shadowOffsetY = 8M;
public decimal ShadowOffsetY { get => _shadowOffsetY; set => this.RaiseAndSetIfChanged(ref _shadowOffsetY, value); }

private decimal _shadowBlurRadius = 20M;
public decimal ShadowBlurRadius { get => _shadowBlurRadius; set => this.RaiseAndSetIfChanged(ref _shadowBlurRadius, value); }

[DataMember]
public XmlColor ShadowColour = ArgbColor.Black;

[XmlIgnore]
public ArgbColor ShadowArgb
{
    get => ShadowColour;
    set => this.RaiseAndSetIfChanged(ref ShadowColour, value);
}

private bool _autofitEnabled;
public bool AutofitEnabled { get => _autofitEnabled; set => this.RaiseAndSetIfChanged(ref _autofitEnabled, value); }

private decimal _autofitMinFontSizeRatio = 0.5M;
public decimal AutofitMinFontSizeRatio { get => _autofitMinFontSizeRatio; set => this.RaiseAndSetIfChanged(ref _autofitMinFontSizeRatio, value); }
```

In `CustomSlide`:

```csharp
private int _backgroundOpacity = 100;

/// <summary>How strongly the background graphic shows over the background colour, 0-100.</summary>
[DataMember]
public int BackgroundOpacity
{
    get => _backgroundOpacity;
    set => this.RaiseAndSetIfChanged(ref _backgroundOpacity, Math.Clamp(value, 0, 100));
}
```

In `CustomSlideEditRecorder.cs`:
- `TextState`: add `Role`, `ShadowEnabled`, `ShadowOffsetX`, `ShadowOffsetY`, `ShadowBlurRadius`, `Shadow` (ArgbColor), `AutofitEnabled`, `AutofitMinRatio`; fill them in `ElementState.Of`; append all eight to `Key`; set each in `CopyTo` with the existing `if (different)` pattern.
- `ElementState.Describe`: add the eight to the "Format Text" condition.
- `SlideSnapshot`: add `int BackgroundOpacity` (constructor, `Of`, `_key`), compare it in the "Change Background" condition of `Describe`, and write it in `CustomSlideEditRecorder.Write`.

- [ ] **Step 4:** `tools\test.ps1 -Project Tests -Filter "NewStyleProperties"` and `-Filter CustomSlideEditRecorder` pass.
- [ ] **Step 5:** Commit `feat: text roles, shadow, autofit and background opacity on the custom slide model`.

---

### Task 2: Numeric font weight in the snapshot

**Files:**
- Modify: `HandsLiftedApp.Rendering/CustomSlideSnapshot.cs`, `Builders/CustomSlideTextLayout.cs`, `HandsLiftedApp.Core/Render/Skia/CustomSlideSnapshotExtensions.cs`
- Test: `HandsLiftedApp.Tests/Render/Skia/CustomSlideSnapshotTests.cs`, `HandsLiftedApp.Rendering.Tests/CustomSlideDrawerTests.cs`, `SlideGoldenImageTests.cs`

**Produces:** `TextElementSnapshot.FontWeight` (int, 100-900) replacing `Bold`.

- [ ] **Step 1:** Change `ToSnapshot_OnlyBoldIsBold_...` to assert `600`, `400` for SemiBold and Normal (rename it `ToSnapshot_KeepsFontWeight_...`), and `Assert.AreEqual(700, text.FontWeight)` in the order test.
- [ ] **Step 2:** Run it; it fails to compile.
- [ ] **Step 3:** Rename the record parameter to `int FontWeight`; map `FontWeight: (int)el.FontWeight`; in `CreateFont` pass `el.FontWeight` to `RenderServices.Fonts.Get`. In the hand-built snapshots replace `Bold: true` with `FontWeight: 700` and `Bold: false` with `FontWeight: 400`.
- [ ] **Step 4:** `tools\test.ps1 -Project RenderingTests` and `-Project Tests -Filter CustomSlide` pass with no golden changes.
- [ ] **Step 5:** Commit `feat: custom slide text keeps its font weight`.

---

### Task 3: Drop shadow

**Files:**
- Create: `HandsLiftedApp.Rendering/ShadowPaint.cs`
- Modify: `SlideRenderer.cs` (both text draw methods), `CustomSlideSnapshot.cs`, `Builders/CustomSlideDrawer.cs`, `CustomSlideSnapshotExtensions.cs`
- Test: `CustomSlideDrawerTests.cs` (Rendering), `SlideGoldenImageTests.cs`, `CustomSlideSnapshotTests.cs`

**Produces:** trailing parameter `DropShadowSpec? Shadow = null` on `TextElementSnapshot`; `ShadowPaint.Apply(SKPaint paint, DropShadowSpec? shadow, float alpha)`.

- [ ] **Step 1: Failing test** (Rendering):

```csharp
[TestMethod]
public void Shadow_DrawsBeyondTheGlyphs_AndIsNotCutAtTheBoxEdge()
{
    var clear = new SKColor(0, 0, 0, 0);
    var el = Text("Shadow", 100, 100, 600, 80) with
    {
        Background = clear, VerticalAlign = VerticalAlign.Top,
        Shadow = new DropShadowSpec(0, 60, 0, SKColors.Red),
    };

    using var bmp = Render(new CustomSlideSnapshot(Bg, null, new ElementSnapshot[] { el }));

    Assert.IsTrue(CountNot(bmp, 100, 185, 600, 50, Bg) > 0, "the shadow is visible below the box");
}
```

- [ ] **Step 2:** Run; fails to compile.
- [ ] **Step 3:** Move the filter code from `SlideRenderer` into the helper and call it from both places there:

```csharp
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

internal static class ShadowPaint
{
    /// <summary>BlurRadius is turned into a Gaussian sigma of half its value.</summary>
    public static void Apply(SKPaint paint, DropShadowSpec? shadow, float alpha)
    {
        if (shadow == null) return;
        float sigma = shadow.BlurRadius / 2f;
        paint.ImageFilter = SKImageFilter.CreateDropShadow(shadow.OffsetX, shadow.OffsetY, sigma, sigma,
            shadow.Color.WithAlpha((byte)(shadow.Color.Alpha * alpha)));
    }
}
```

In `DrawText` call `ShadowPaint.Apply(paint, el.Shadow, 1f)` and widen the clip so the shadow is not cut:

```csharp
var clip = new SKRect(el.X, el.Y, el.X + el.Width, el.Y + el.Height);
if (el.Shadow is { } s)
{
    float reach = s.BlurRadius * 1.5f;
    clip = new SKRect(clip.Left + Math.Min(0, s.OffsetX - reach), clip.Top + Math.Min(0, s.OffsetY - reach),
        clip.Right + Math.Max(0, s.OffsetX + reach), clip.Bottom + Math.Max(0, s.OffsetY + reach));
}
canvas.ClipRect(clip);
```

In `ToSnapshot(TextElement)`:

```csharp
Shadow: el.ShadowEnabled
    ? new DropShadowSpec((float)el.ShadowOffsetX, (float)el.ShadowOffsetY, (float)el.ShadowBlurRadius,
        ThemeSnapshotExtensions.ToSkColor(el.ShadowArgb))
    : null
```

Add a snapshot-mapping assertion (enabled gives the four values, disabled gives null), and a golden test `CustomSlide_Shadow` with one large line and `new DropShadowSpec(5, 8, 20, SKColors.Black)`.

- [ ] **Step 4:** Run RenderingTests once with `$env:UPDATE_GOLDENS=1` filtered to `CustomSlide_Shadow` only, unset it, **read the PNG**, then run RenderingTests and `Tests -Filter CustomSlide` in full.
- [ ] **Step 5:** Commit `feat: drop shadow on custom slide text`.

---

### Task 4: Autofit

**Files:**
- Modify: `CustomSlideSnapshot.cs`, `Builders/CustomSlideTextLayout.cs`, `CustomSlideSnapshotExtensions.cs`
- Test: `HandsLiftedApp.Rendering.Tests/CustomSlideTextFitTests.cs` (create), `SlideGoldenImageTests.cs`

**Produces:** trailing parameter `float AutofitMinRatio = 0` (0 = off) on `TextElementSnapshot`; `public static float CustomSlideTextLayout.FitFontSize(TextElementSnapshot el, SKTypeface typeface)`.

- [ ] **Step 1: Failing tests**

```csharp
using HandsLiftedApp.Rendering.Builders;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class CustomSlideTextFitTests
{
    private static TextElementSnapshot Text(string text, int w, int h, float ratio) => new(
        0, 0, w, h, text, "Arial", FontWeight: 400, Italic: false, Underline: false, FontSize: 100, LineHeight: 120,
        TextAlign.Left, VerticalAlign.Top, SKColors.White, SKColors.Transparent, AutofitMinRatio: ratio);

    private static (float Size, IReadOnlyList<LayoutLine> Lines) Fit(TextElementSnapshot el)
    {
        using var font = CustomSlideTextLayout.CreateFont(el);
        using var typeface = font.Typeface;
        return (font.Size, CustomSlideTextLayout.Layout(el, font));
    }

    [TestMethod]
    public void Off_KeepsTheSize() =>
        Assert.AreEqual(100f, Fit(Text("A fairly long line of words here", 400, 100, ratio: 0)).Size);

    [TestMethod]
    public void TooWideLine_ShrinksUntilItNoLongerWraps()
    {
        var (size, lines) = Fit(Text("A fairly long line of words", 900, 600, ratio: 0.3f));
        Assert.IsTrue(size < 100f);
        Assert.AreEqual(1, lines.Count);
    }

    [TestMethod]
    public void TooManyLines_ShrinksToTheBoxHeight_AndScalesLineHeight()
    {
        var (size, lines) = Fit(Text("one\ntwo\nthree\nfour", 900, 300, ratio: 0.3f));
        Assert.IsTrue(4 * size * 1.2f <= 300);
        Assert.AreEqual(size * 1.2f, lines[1].Baseline - lines[0].Baseline, 0.5f);
    }

    [TestMethod]
    public void NeverBelowTheMinimum_ThenWraps()
    {
        var (size, lines) = Fit(Text("A very long line that cannot possibly fit in this narrow box", 300, 900, ratio: 0.8f));
        Assert.AreEqual(80f, size);
        Assert.IsTrue(lines.Count > 1);
    }
}
```

- [ ] **Step 2:** Run; fails to compile.
- [ ] **Step 3:** In `CustomSlideTextLayout`:

```csharp
/// <summary>The size the element's text is drawn at: its own, or shrunk (never below the autofit minimum) until the
/// typed lines fit the box without wrapping, as song slides do.</summary>
public static float FitFontSize(TextElementSnapshot el, SKTypeface typeface)
{
    if (el.AutofitMinRatio <= 0 || el.FontSize <= 0 || string.IsNullOrEmpty(el.Text)) return el.FontSize;

    float floor = el.FontSize * Math.Min(1f, el.AutofitMinRatio);
    var lines = el.Text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
    for (float size = el.FontSize; size > floor; size -= 4f)
    {
        if (lines.Length * LineHeightAt(el, size) > el.Height) continue;
        using var font = new SKFont(typeface, size);
        if (Array.TrueForAll(lines, l => font.MeasureText(l) <= el.Width)) return size;
    }
    return floor;
}

private static float LineHeightAt(TextElementSnapshot el, float size) =>
    el.LineHeight > 0 ? el.LineHeight * size / el.FontSize : size * 1.2f;
```

`CreateFont` uses `new SKFont(typeface, FitFontSize(el, typeface))`. `Layout` uses `float lineHeight = LineHeightAt(el, font.Size);`. In `CustomSlideDrawer.DrawText` the underline fallbacks use `font.Size` instead of `el.FontSize`. Map `AutofitMinRatio: el.AutofitEnabled ? (float)el.AutofitMinFontSizeRatio : 0`, with a mapping assertion. Add golden `CustomSlide_Autofit` and view the PNG as in Task 3.

- [ ] **Step 4:** RenderingTests and `Tests -Filter CustomSlide` pass; existing goldens unchanged.
- [ ] **Step 5:** Commit `feat: autofit on custom slide text`.

---

### Task 5: Background opacity

**Files:**
- Modify: `CustomSlideSnapshot.cs`, `Builders/CustomSlideDrawer.cs`, `CustomSlideSnapshotExtensions.cs`
- Test: `CustomSlideDrawerTests.cs` (Rendering), `CustomSlideSnapshotTests.cs`

**Produces:** trailing parameter `int BackgroundOpacity = 100` on `CustomSlideSnapshot`.

- [ ] **Step 1:** Failing test: a 4x4 pure white PNG written to a temp file as background graphic, colour black, opacity 50; `bmp.GetPixel(10, 10).Red` is within 126..129. At 0 it is exactly the background colour. Plus a mapping assertion.
- [ ] **Step 2:** Run; fails to compile.
- [ ] **Step 3:** `DrawBackground` always paints the colour first, then the graphic:

```csharp
private static void DrawBackground(SKCanvas canvas, CustomSlideSnapshot slide)
{
    using var colour = new SKPaint { Color = slide.Background };
    canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, colour);

    if (string.IsNullOrWhiteSpace(slide.BackgroundGraphicPath)) return;
    var bmp = SlideImageCache.Get(slide.BackgroundGraphicPath);
    if (bmp == null) return;

    byte alpha = (byte)Math.Round(255 * Math.Clamp(slide.BackgroundOpacity, 0, 100) / 100f);
    using var paint = new SKPaint { Color = SKColors.White.WithAlpha(alpha) };
    canvas.DrawBitmap(bmp, new SKRect(0, 0, CanvasWidth, CanvasHeight), paint);
}
```

A graphic with transparent areas now shows the slide's background colour through them (before, whatever was under the slide). Run the goldens; if one changes, stop and report.

- [ ] **Step 4:** RenderingTests and `Tests -Filter CustomSlide` pass.
- [ ] **Step 5:** Commit `feat: background opacity on custom slides`.

---

### Task 6: Inline text editor matches autofit

**Files:**
- Modify: `HandsLiftedApp.Core/Views/Editors/MediaGroupItemEditor/SlideItemEditor/Parts/InlineTextEditor.cs`
- Test: `HandsLiftedApp.Tests/Views/InlineTextEditorTests.cs`

- [ ] **Step 1:** Failing test: element 900x600, `FontSize = 100`, `AutofitEnabled = true`, `AutofitMinFontSizeRatio = 0.3M`, long single-line text. After `ApplyStyle`, `box.FontSize < 100` and equals `CustomSlideTextLayout.CreateFont(el).Size`. Second test: after `Begin`, setting `editor.Text` to a short word restores `FontSize` to 100.
- [ ] **Step 2:** Run; fails.
- [ ] **Step 3:** Give `ApplyStyle` an optional `string? typedText = null`. Compute the size from a snapshot with the typed text:

```csharp
var snapshot = el.ToSnapshot() with { Text = typedText ?? el.Text ?? "" };
double size;
using (var font = HandsLiftedApp.Rendering.Builders.CustomSlideTextLayout.CreateFont(snapshot))
using (font.Typeface)
    size = font.Size;
```

Use `size` for `FontSize`, line height (`LineHeightOf(el) * size / el.FontSize`) and `HalfLeadingShift`. `FontWeight` already follows the element. Override `OnPropertyChanged` for `TextProperty`: while editing and `el.AutofitEnabled`, call `ApplyStyle(this, el, Text)` (it must not assign `Text`). Add `ShadowEnabled`, `AutofitEnabled` and `AutofitMinFontSizeRatio` to the watched names and pass `Text` there too. The shadow is not shown while typing, like underline.

- [ ] **Step 4:** `tools\test.ps1 -Project Tests -Filter InlineTextEditor` passes.
- [ ] **Step 5:** Commit `feat: inline editor follows autofit`.

---

### Task 7: Toolbar controls

**Files:**
- Modify: `Parts/CustomSlideToolbar.axaml`, `.axaml.cs`, `SlideItemEditor/SlideElementCommands.cs`
- Test: `HandsLiftedApp.Tests/Views/CustomSlideToolbarTests.cs`, `SlideElementCommandsTests.cs`

**Produces:** `SlideElementCommands.SetBody(CustomSlide slide, TextElement element, bool body)`.

The full role selector (Title, Copyright, Header) arrives with the theme designer in stage 2.

- [ ] **Step 1: Failing tests.** `SetBody(slide, b, true)` leaves exactly `b` with `Role == Body` when `a` had it; `false` sets `None`. `Duplicate` of a box with a role gives a copy with `Role == None`. Toolbar: with a text element selected, `BodyToggle`, `ShadowToggle`, `AutofitToggle` are shown and checking each changes the element; with nothing selected, `BackgroundOpacityBox` is shown.
- [ ] **Step 2:** Run; fails.
- [ ] **Step 3:**

```csharp
/// <summary>Marks (or unmarks) a slide's body box; a slide has at most one.</summary>
public static void SetBody(CustomSlide slide, TextElement element, bool body)
{
    if (body)
        foreach (var other in slide.SlideElements.OfType<TextElement>())
            if (!ReferenceEquals(other, element) && other.Role == TextRole.Body) other.Role = TextRole.None;
    element.Role = body ? TextRole.Body : TextRole.None;
}
```

In `Duplicate`, before inserting: `if (copy is TextElement t) t.Role = TextRole.None;`.

In the toolbar, a new `toolbarGroup` in `TextSection`:
- `ToggleButton Name="BodyToggle"` (icon `TextBoxOutline`, tooltip "Body text (used by themes)"), not bound: code-behind sets `IsChecked` on selection and on the element's `Role` change, and `IsCheckedChanged` calls `SetBody(Slide, element, checked)`. Setting two roles is two property changes; the editor must record one undo step, so raise a `BodyChangeRequested` event and have `CustomSlideEditor` run it inside `recorder.BeginBatch("Format Text")`. In the toolbar test without a host, subscribe and call `SetBody`.
- `ToggleButton Name="ShadowToggle"` bound to `ShadowEnabled` (icon `BoxShadow`), followed by a `Button Name="ShadowSettingsButton"` with a flyout: `NumericSliderBox` for `ShadowOffsetX` and `ShadowOffsetY` (-100..100) and `ShadowBlurRadius` (0..100), and a `ColorPicker` bound to `ShadowArgb` through `ArgbToColorConverter`. Set the flyout content's `DataContext` in `SyncSections` (flyouts are a separate popup).
- `ToggleButton Name="AutofitToggle"` bound to `AutofitEnabled` (icon `FitToPageOutline`, tooltip "Shrink to fit the box").

In `SlideSection`, `controls:NumericSliderBox Name="BackgroundOpacityBox"`, `Text="{Binding BackgroundOpacity}"`, 0..100.

- [ ] **Step 4:** `Tests -Filter "CustomSlide"` and `-Filter SlideElementCommands` pass.
- [ ] **Step 5:** Commit `feat: toolbar controls for body, shadow, autofit and background opacity`.

---

### Task 8: Check in the running app, document

- [ ] **Step 1:** `tools\test.ps1` in full; compare with the baseline taken before Task 1.
- [ ] **Step 2:** `tools\devtools.ps1 start`, make a slide block with one custom slide, then check with screenshots: shadow and its flyout, autofit while typing, body toggle, background opacity with a graphic, undo of each, thumbnail matches editor. Check the flyout numbers really change the element (a click-through, not just a test). `tools\devtools.ps1 stop`.
- [ ] **Step 3:** In `CLAUDE.md`, "Custom slide editor", add one bullet: text roles (at most one box per role, duplicates drop it), shadow/autofit live on the text element, autofit follows the song rule, every new element property also goes into `CustomSlideEditRecorder`.
- [ ] **Step 4:** Commit `docs: custom slide text styling`.

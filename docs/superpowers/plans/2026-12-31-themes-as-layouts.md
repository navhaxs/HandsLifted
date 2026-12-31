# Themes as Layouts (Stage 2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A slide theme is a set of layouts (each a `CustomSlide` with placeholder boxes), edited in the theme designer with the custom slide editor, and songs and scripture draw from those boxes.

**Architecture:** The Rendering library gets `LayoutSnapshot` (background + ordered items: placeholders and art) and `ThemeLayouts.Resolve`, which is the **only** place that converts today's flat theme values into layouts and derives missing layouts. The builders draw from a `LayoutSnapshot`, so an unedited theme goes through conversion in floats and looks as before. `BaseSlideTheme` gains five optional `CustomSlide` properties; nothing is stored until a layout is edited.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.1, SkiaSharp, ReactiveUI, MSTest.

**Spec:** `docs/superpowers/specs/2026-12-31-slide-block-themes-design.md` (stage 2)

## Global Constraints

- Read `CLAUDE.md` first. Use Grep/Glob, never `find`/`grep` shell commands. Work only in this worktree.
- `HandsLiftedApp.Data` stays Avalonia-free; `HandsLiftedApp.Rendering` references only SkiaSharp and Serilog.
- A theme file that is opened and not edited is not rewritten. Old flat theme values are never removed or rewritten by the new code.
- **Never run `UPDATE_GOLDENS=1` to make an existing golden or characterization file pass.** New baselines only, and look at the PNGs.
- Decided by the user: older app versions may drop layouts when they save a theme (all machines are updated together, no extra compatibility work); long scripture headers shrink to fit; scripture derived from a saved Slide layout keeps the 80 px side margins unless its Body box was moved.
- Previews use pure builder overloads; never construct slide instances for a preview.
- Toolbar buttons stay `Focusable="False"`.
- Tests: `tools\test.ps1 -Project <RenderingTests|Tests|UiTests> -Filter <name>`. No unfiltered `dotnet test`, no `2>&1` on the script. Run the full script before Task 1 and after every task.
- Set `$env:NUGET_PACKAGES='E:\RiderProjects\HandsLifted\global-packages'` before building.

---

### Task 1: Characterization tests of today's output from live themes

Taken before any other change. They record element geometry as text (exact to 0.01 px) plus a PNG.

**Files:**
- Create: `HandsLiftedApp.Tests/Render/Skia/ThemeCharacterizationTests.cs`
- Modify: `HandsLiftedApp.Tests/HandsLiftedApp.Tests.csproj` (link the golden helper, so PNGs land in `HandsLiftedApp.Rendering.Tests/Golden/`)

**Produces:** `HandsLiftedApp.Rendering.Tests/Golden/theme-*.png` and `theme-*.txt`.

- [ ] **Step 1: Link the helper**

```xml
<ItemGroup>
  <Compile Include="..\HandsLiftedApp.Rendering.Tests\GoldenImage.cs" Link="TestSupport\GoldenImage.cs" />
</ItemGroup>
```

- [ ] **Step 2: Write the tests**

```csharp
[TestClass]
public class ThemeCharacterizationTests
{
    private static string Dir([CallerFilePath] string p = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p)!, "..", "..", "..", "HandsLiftedApp.Rendering.Tests", "Golden"));

    private static BaseSlideTheme Theme(Action<BaseSlideTheme>? configure = null)
    {
        var theme = new BaseSlideTheme { FontFamilyAsText = "Arial", FontSize = 90, BackgroundColour = ArgbColor.Parse("#14213d") };
        configure?.Invoke(theme);
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static string Dump(SlideRenderSpec spec)
    {
        var sb = new StringBuilder().AppendLine(spec.Background.ToString());
        foreach (var e in spec.Elements)
        {
            var b = e.Bounds;
            var (text, size) = e switch
            {
                TextLineElement t => (t.Text, t.FontSize.ToString("0.##", CultureInfo.InvariantCulture)),
                MultiRunTextLineElement m => (string.Concat(m.Runs.Select(r => r.Text)),
                    string.Join("/", m.Runs.Select(r => r.FontSize.ToString("0.##", CultureInfo.InvariantCulture)))),
                _ => (e.GetType().Name, ""),
            };
            sb.AppendLine(FormattableString.Invariant($"{b.Left:0.##},{b.Top:0.##},{b.Right:0.##},{b.Bottom:0.##} {size} {text}"));
        }
        return sb.ToString().ReplaceLineEndings("\n");
    }

    private static void Check(string name, SlideRenderSpec spec)
    {
        using var bitmap = SlideRenderer.RenderToSKBitmap(spec);
        GoldenImage.AssertMatches(name, bitmap);
        var path = Path.Combine(Dir(), name + ".txt");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDENS") == "1") { File.WriteAllText(path, Dump(spec)); return; }
        Assert.AreEqual(File.ReadAllText(path).ReplaceLineEndings("\n"), Dump(spec), name);
    }
}
```

Cases (one `[TestMethod]` each, inside `DispatcherTestThread.Run`, using the Core builder overloads `SongSlideSpecBuilder.Build(text, theme, false)`, the pure `HandsLiftedApp.Rendering.Builders.SongTitleSlideSpecBuilder.Build(title, copyright, theme.ToSnapshot(), false)`, and `ScriptureParagraphLayoutEngine.Paginate` + `ScriptureParagraphSpecBuilder.Build(theme, page.Lines, page.FontSize)` for **every** page):

| name | theme / input |
|---|---|
| `theme-song-center` | defaults, two lines |
| `theme-song-left-shadow` | Left, shadow 5/5/8 |
| `theme-song-autofit` | six long lines |
| `theme-song-noautofit-em115` | autofit off, FontSize 87, LineHeightEm 1.15 (truncated line height) |
| `theme-title-long-copyright` | title wrapping to 3 lines, 4 copyright lines with one blank |
| `theme-title-bottom-copyright` | TitleVerticalAlignment Bottom, same text; and a second case with no copyright |
| `theme-title-top-right` | Top, title Right, copyright Left |
| `theme-scripture-2pages` | John 3:16-21 text, header "John 3:16-21" |
| `theme-scripture-shrunk` | a reading that today shrinks (assert `page.FontSize < 90` so the case stays meaningful) |
| `theme-scripture-em115-shadow` | LineHeightEm 1.15, FontSize 87 |
| `theme-scripture-long-header` | a header that wraps to 2 lines (this one is expected to change in Task 5) |

- [ ] **Step 3:** Run once with `$env:UPDATE_GOLDENS='1'`, unset it, look at every PNG, run again, expect PASS.
- [ ] **Step 4: Commit** `test: characterize theme slide output before themes become layouts`

---

### Task 2: Layout snapshots, legacy conversion and derived layouts (Rendering, not yet used)

**Files:**
- Create: `HandsLiftedApp.Rendering/ThemeLayouts.cs`
- Modify: `HandsLiftedApp.Rendering/ThemeSnapshot.cs` (add `ThemeLayoutSet? Layouts = null`)
- Test: `HandsLiftedApp.Rendering.Tests/ThemeLayoutsTests.cs`

**Produces:**

```csharp
namespace HandsLiftedApp.Rendering;

public enum ThemeLayoutKind { Slide, SongTitle, Stanza, FirstSlide, FollowingSlides }
public enum PlaceholderRole { Body, Title, Copyright, Header }

public abstract record LayoutItem;
/// <summary>A role box. <paramref name="Rect"/> is the geometry and <paramref name="FontSize"/> the size (both floats);
/// Style's X/Y/Width/Height and FontSize are rounded copies, used only when the box is drawn or materialized.</summary>
public sealed record PlaceholderItem(PlaceholderRole Role, SKRect Rect, TextElementSnapshot Style,
    float FontSize, float LineHeightEm) : LayoutItem;
public sealed record ArtItem(ElementSnapshot Element) : LayoutItem;

/// <summary>Items are in draw order (back to front).</summary>
public sealed record LayoutSnapshot(SKColor BackgroundColor, int BackgroundOpacity, string? BackgroundGraphicPath,
    IReadOnlyList<LayoutItem> Items)
{
    public PlaceholderItem? Find(PlaceholderRole role) =>
        Items.OfType<PlaceholderItem>().FirstOrDefault(p => p.Role == role);
}

public sealed record ThemeLayoutSet(LayoutSnapshot? Slide = null, LayoutSnapshot? SongTitle = null,
    LayoutSnapshot? Stanza = null, LayoutSnapshot? FirstSlide = null, LayoutSnapshot? FollowingSlides = null)
{
    public bool IsEmpty => Slide == null && SongTitle == null && Stanza == null && FirstSlide == null && FollowingSlides == null;
}
```

`TextElementSnapshot.LineHeight` holds the truncated `(int)(FontSize * LineHeightEm)`; `PlaceholderItem.LineHeightEm` carries the exact multiplier, because the builders use `size * em` when autofitting and the truncated value when not.

- [ ] **Step 1: Failing tests** — assert: (a) legacy rects are Stanza/Slide `50,80,1820,920` Center; SongTitle Title `80,80,1760,920`, Copyright `80,780,1760,240` Bottom, LineHeightEm 1.2; FollowingSlides `80,80,1760,920` Top; FirstSlide Header `Top=80, Height=1.3*size*em`, Body `Top=80+headerH+20, Bottom=1000`; (b) `Resolve(theme, FirstSlide, scale: 0.9f)` moves the legacy body top to `80 + 1.3*(FontSize*0.9)*em + 20`; (c) Justify maps to Center; (d) with only `Slide` saved: Stanza is it; FollowingSlides is it with Body `VerticalAlign.Top`, and when that Body is still at the default `50,80,1820,920` both FollowingSlides and FirstSlide use `80..1840` horizontally (a moved or resized Body is used as is); SongTitle keeps its background and art items and has Title/Copyright boxes; FirstSlide keeps them, with a Header and the body shortened; (e) with only `Stanza` saved, `Slide` is it.

- [ ] **Step 2: Implement**

```csharp
public static class ThemeLayouts
{
    private const float HeaderRatio = ScriptureLayoutConstants.HeaderFontSizeRatio;
    private const float HeaderGap = ScriptureLayoutConstants.HeaderSpacingBelow;

    /// <param name="scale">Scripture shrink: only the converted (legacy) geometry depends on it, so that an unedited
    /// theme keeps today's flowing body position at a shrunk size.</param>
    public static LayoutSnapshot Resolve(ThemeSnapshot theme, ThemeLayoutKind kind, float scale = 1f)
    {
        var set = theme.Layouts;
        if (set == null || set.IsEmpty) return Legacy(theme, kind, scale);

        return kind switch
        {
            ThemeLayoutKind.Slide => set.Slide ?? set.Stanza ?? set.FollowingSlides ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.Stanza => set.Stanza ?? set.Slide ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.FollowingSlides => set.FollowingSlides ?? TopAligned(ScriptureMargins(set.Slide)) ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.SongTitle => set.SongTitle ?? DeriveTitle(theme, Resolve(theme, ThemeLayoutKind.Slide)),
            ThemeLayoutKind.FirstSlide => set.FirstSlide ?? DeriveFirst(ScriptureMargins(Resolve(theme, ThemeLayoutKind.Slide))!),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static LayoutSnapshot Legacy(ThemeSnapshot t, ThemeLayoutKind kind, float scale)
    {
        PlaceholderItem Box(PlaceholderRole role, SKRect r, float size, float em, TextAlign align, VerticalAlign v,
            bool autofit = false, int? weight = null, int? lineHeight = null) =>
            new(role, r, new TextElementSnapshot(/* fill every member: rect rounded to ints, Text "", t.FontFamily,
                weight ?? t.FontWeight, t.Italic, underline false, (int)size, lineHeight ?? (int)(size * em),
                align == TextAlign.Justify ? TextAlign.Center : align, v, t.TextColor, SKColors.Transparent,
                t.Shadow, autofit ? t.AutofitMinFontSizeRatio : 0f */), size, em);

        var body = t.FontSize * scale;
        var items = new List<LayoutItem>();
        switch (kind)
        {
            case ThemeLayoutKind.Slide:
            case ThemeLayoutKind.Stanza:
                items.Add(Box(PlaceholderRole.Body, SKRect.Create(50, 80, 1820, 920), t.FontSize, t.LineHeightEm,
                    t.TextAlign, VerticalAlign.Center, t.AutofitEnabled, lineHeight: (int)t.LineHeight));
                break;
            case ThemeLayoutKind.SongTitle:
                items.Add(Box(PlaceholderRole.Title, SKRect.Create(80, 80, 1760, 920), t.TitleFontSize, t.LineHeightEm,
                    t.TitleTextAlign, t.TitleVerticalAlign));
                items.Add(Box(PlaceholderRole.Copyright, SKRect.Create(80, 780, 1760, 240), t.CopyrightFontSize, 1.2f,
                    t.CopyrightTextAlign, VerticalAlign.Bottom));
                break;
            case ThemeLayoutKind.FollowingSlides:
                items.Add(Box(PlaceholderRole.Body, SKRect.Create(80, 80, 1760, 920), t.FontSize, t.LineHeightEm,
                    t.TextAlign, VerticalAlign.Top));
                break;
            case ThemeLayoutKind.FirstSlide:
                var headerHeight = body * HeaderRatio * t.LineHeightEm;
                items.Add(Box(PlaceholderRole.Header, SKRect.Create(80, 80, 1760, headerHeight), t.FontSize * HeaderRatio,
                    t.LineHeightEm, t.TextAlign, VerticalAlign.Top, weight: 700));
                items.Add(Box(PlaceholderRole.Body, new SKRect(80, 80 + headerHeight + HeaderGap, 1840, 1000),
                    t.FontSize, t.LineHeightEm, t.TextAlign, VerticalAlign.Top));
                break;
        }
        return new LayoutSnapshot(t.BackgroundColor, t.BackgroundOpacity, t.BackgroundGraphicPath, items);
    }

    // Scripture has 80 px side margins, the Slide Body 50. An unmoved Body keeps scripture's margins, so editing
    // something else on a General theme does not re-wrap readings.
    private static LayoutSnapshot? ScriptureMargins(LayoutSnapshot? s) => s == null ? null : s with
    {
        Items = s.Items.Select(i => i is PlaceholderItem { Role: PlaceholderRole.Body } p
                && p.Rect == SKRect.Create(50, 80, 1820, 920)
            ? p with { Rect = SKRect.Create(80, 80, 1760, 920) }
            : i).ToList()
    };

    private static LayoutSnapshot? TopAligned(LayoutSnapshot? s) => s == null ? null : s with
    {
        Items = s.Items.Select(i => i is PlaceholderItem { Role: PlaceholderRole.Body } p
            ? p with { Style = p.Style with { VerticalAlign = VerticalAlign.Top } }
            : i).ToList()
    };

    // Default boxes: geometry, size and alignment from the theme's (kept) title settings; font, colour and shadow
    // from the Slide layout's Body, which is what the user can edit.
    private static LayoutSnapshot DeriveTitle(ThemeSnapshot t, LayoutSnapshot slide)
    {
        var body = slide.Find(PlaceholderRole.Body);
        var boxes = Legacy(t, ThemeLayoutKind.SongTitle, 1f).Items.Cast<PlaceholderItem>()
            .Select(p => body == null ? p : p with
            {
                Style = p.Style with
                {
                    FontFamily = body.Style.FontFamily, FontWeight = body.Style.FontWeight, Italic = body.Style.Italic,
                    Foreground = body.Style.Foreground, Shadow = body.Style.Shadow
                }
            });
        return slide with
        {
            Items = slide.Items.Where(i => i is not PlaceholderItem { Role: PlaceholderRole.Body }).Concat(boxes).ToList()
        };
    }

    private static LayoutSnapshot DeriveFirst(LayoutSnapshot slide)
    {
        var body = slide.Find(PlaceholderRole.Body);
        if (body == null) return slide;
        var size = body.FontSize * HeaderRatio;
        var height = size * body.LineHeightEm;
        var header = body with
        {
            Role = PlaceholderRole.Header,
            FontSize = size,
            Rect = SKRect.Create(body.Rect.Left, body.Rect.Top, body.Rect.Width, height),
            Style = body.Style with { FontSize = (int)size, LineHeight = (int)height, FontWeight = 700,
                VerticalAlign = VerticalAlign.Top, AutofitMinRatio = 0 }
        };
        var shortened = body with
        {
            Rect = new SKRect(body.Rect.Left, body.Rect.Top + height + HeaderGap, body.Rect.Right, body.Rect.Bottom),
            Style = body.Style with { VerticalAlign = VerticalAlign.Top }
        };
        return slide with { Items = slide.Items.SelectMany(i => i == body ? new LayoutItem[] { shortened, header } : new[] { i }).ToList() };
    }
}
```

- [ ] **Step 3:** Run `-Project RenderingTests -Filter ThemeLayouts`, then `-Project Tests -Filter ThemeSnapshot` (add `Layouts: null` only if the record comparison needs it). PASS.
- [ ] **Step 4: Commit** `feat: layout snapshots, legacy theme conversion and derived layouts`

---

### Task 3: Render elements for layout art and underline

**Files:**
- Modify: `HandsLiftedApp.Rendering/SlideRenderSpec.cs`, `SlideRenderer.cs` (`Draw`, `Preload`), `Builders/CustomSlideDrawer.cs`
- Test: `HandsLiftedApp.Rendering.Tests/ArtElementTests.cs`, two new goldens (`layout-art-below-text`, `layout-art-transition`)

**Produces:**

```csharp
/// <summary>A static picture or text box of a theme layout, drawn exactly as on a custom slide.
/// Record equality of <paramref name="Element"/> is its identity across a transition.</summary>
public sealed record ArtElement(ElementSnapshot Element)
    : RenderElement(SKRect.Create(Element.X, Element.Y, Element.Width, Element.Height));
```
`TextLineElement` and `MultiRunTextLineElement` gain `bool Underline = false` (last parameter).

- [ ] **Step 1: Failing tests:** an image `ArtElement` present in both specs stays fully opaque mid-transition; one only in `previous` is drawn **under** the current text while fading; a box with fill and no text paints its fill; underline paints a line under the text.
- [ ] **Step 2: Implement.** In `CustomSlideDrawer` move the switch body into `internal static void DrawElement(SKCanvas canvas, ElementSnapshot element, bool hidden = false)`. In `SlideRenderer.Draw`, after the backgrounds and **before** the current elements:

```csharp
var currentArt = current?.Elements.OfType<ArtElement>().Select(a => a.Element).ToHashSet() ?? new();
var previousArt = previous?.Elements.OfType<ArtElement>().Select(a => a.Element).ToHashSet() ?? new();
if (previous != null && progress < 1f)
    foreach (var a in previous.Elements.OfType<ArtElement>())
        if (!currentArt.Contains(a.Element)) DrawArt(canvas, a, 1f - progress);
```
and in the current-elements loop:
```csharp
else if (element is ArtElement art)
    DrawArt(canvas, art, previousArt.Contains(art.Element) ? 1f : progress);
```
```csharp
private static void DrawArt(SKCanvas canvas, ArtElement art, float alpha)
{
    if (alpha <= 0f) return;
    if (alpha >= 1f) { CustomSlideDrawer.DrawElement(canvas, art.Element); return; }
    using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
    canvas.SaveLayer(paint);
    CustomSlideDrawer.DrawElement(canvas, art.Element);
    canvas.Restore();
}
```
`Preload` also calls `SlideImageCache.Get` for every `ArtElement` holding an `ImageElementSnapshot`. Underline uses the same metrics code as `CustomSlideDrawer.DrawText`.

- [ ] **Step 3:** RenderingTests and characterization tests PASS; look at the two new PNGs.
- [ ] **Step 4: Commit** `feat: render layout pictures, static boxes and underline`

---

### Task 4: Song and song title builders draw from layouts

**Files:**
- Modify: `HandsLiftedApp.Rendering/Builders/SongSlideSpecBuilder.cs`, `SongTitleSlideSpecBuilder.cs`, `ThemeBackgroundSpecBuilder.cs`
- Test: `HandsLiftedApp.Rendering.Tests/LayoutBuilderTests.cs`

**Interfaces:** public signatures and `MaxTextWidth`/`MaxTextHeight` are unchanged. `ThemeBackgroundSpecBuilder` gains `Build(LayoutSnapshot?, bool hasMotionBackground, SKBitmap? videoFrame = null)`; the `ThemeSnapshot` overload's logic moves there.

- [ ] **Step 1: Failing tests:** Stanza layout with a Body box at `100,100,800,400` Bottom/Left wraps inside 800 and ends at y=500; art listed after the Body draws after the text; a layout without a Body still shows the lyrics (legacy box); bottom-aligned title stops 20 px above the copyright block when copyright is below it, and ignores it when the copyright box is above the title box.
- [ ] **Step 2: Implement the shared helper**

```csharp
internal static class LayoutRender
{
    /// <summary>Art in layout order around the placeholders; each placeholder's lines go where its box sits in that order.</summary>
    public static List<RenderElement> Compose(LayoutSnapshot layout, Func<PlaceholderItem, IEnumerable<RenderElement>> text,
        params PlaceholderItem[] fallbacks)
    {
        var result = new List<RenderElement>();
        foreach (var item in layout.Items)
        {
            if (item is ArtItem art) result.Add(new ArtElement(art.Element));
            else if (item is PlaceholderItem p)
            {
                if (p.Style.Background.Alpha > 0) result.Add(new ArtElement(Filled(p)));
                result.AddRange(text(p));
            }
        }
        foreach (var f in fallbacks)
            if (layout.Find(f.Role) == null) result.AddRange(text(f));
        return result;
    }

    private static TextElementSnapshot Filled(PlaceholderItem p) => p.Style with
    {
        Text = "", X = (int)p.Rect.Left, Y = (int)p.Rect.Top, Width = (int)p.Rect.Width, Height = (int)p.Rect.Height
    };

    public static float X(PlaceholderItem p, float textWidth) => p.Style.TextAlign switch
    {
        TextAlign.Right => p.Rect.Right - textWidth,
        TextAlign.Left => p.Rect.Left,
        _ => p.Rect.Left + (p.Rect.Width - textWidth) / 2f,
    };

    public static float Top(PlaceholderItem p, float blockHeight) => p.Style.VerticalAlign switch
    {
        VerticalAlign.Top => p.Rect.Top,
        VerticalAlign.Bottom => p.Rect.Bottom - blockHeight,
        _ => p.Rect.Top + (p.Rect.Height - blockHeight) / 2f,
    };
}
```

Song builder: `var layout = ThemeLayouts.Resolve(theme, ThemeLayoutKind.Stanza);` then the existing code with: typeface from `p.Style` (a fresh one per element, as now), `maxWidth = p.Rect.Width`, `maxHeight = p.Rect.Height`, autofit when `p.Style.AutofitMinRatio > 0`, starting size `p.FontSize`, line height `candidate * p.LineHeightEm` when autofit else `p.Style.LineHeight`, `startY = LayoutRender.Top(...)`, `x = LayoutRender.X(...)`, colour/shadow/underline from `p.Style`.

Title builder: resolve `SongTitle`; compute the copyright lines and `copyrightTop = LayoutRender.Top(copyrightBox, n * lh)` with `lh = size * em`; title lines as today inside the title box, except:

```csharp
float top = LayoutRender.Top(title, blockHeight);
if (title.Style.VerticalAlign == VerticalAlign.Bottom && hasCopyright && copyrightTop > title.Rect.Top)
    top = Math.Min(title.Rect.Bottom, copyrightTop - TitleCopyrightGap) - blockHeight;
```
Title and copyright boxes with `AutofitMinRatio > 0` shrink in 4 px steps until the wrapped lines fit the box height (put `FitWrapped` in `LayoutRender`; converted themes have it off).

- [ ] **Step 3:** All song/title goldens and `theme-song-*` / `theme-title-*` **unchanged**. PASS.
- [ ] **Step 4: Commit** `refactor: song and title slides take geometry from layout boxes`

---

### Task 5: Scripture draws from First and Following layouts

**Files:**
- Create: `HandsLiftedApp.Rendering/Builders/ScriptureHeaderFit.cs`
- Modify: `HandsLiftedApp.Rendering/Builders/ScriptureParagraphSpecBuilder.cs`, `HandsLiftedApp.Core/Models/RuntimeData/Items/ScriptureParagraphLayoutEngine.cs`
- Test: `ScriptureParagraphLayoutEngineTests.cs` (add), `LayoutBuilderTests.cs` (add)

**Produces:** `ScriptureHeaderFit.Fit(string text, PlaceholderItem box, float scale) -> (float Size, IReadOnlyList<string> Lines)`, used by both the paginator and the builder so they agree.

- [ ] **Step 1: Failing tests:** two body widths (First Body 600 wide, Following 1760) wrap page 1 narrow and page 2 wide with no word lost; a long header comes back smaller and fitting its box; shrink scales both layouts by one factor.
- [ ] **Step 2: Header fit**

```csharp
public static (float Size, IReadOnlyList<string> Lines) Fit(string text, PlaceholderItem box, float scale)
{
    float start = box.FontSize * scale, floor = start * 0.5f, max = box.Rect.Height * scale + 0.5f;
    using var typeface = RenderServices.Fonts.Get(box.Style.FontFamily, box.Style.FontWeight, box.Style.Italic);
    for (float size = start; ; size = Math.Max(floor, size - 2f))
    {
        using var font = new SKFont(typeface, size);
        using var paint = new SKPaint(font);
        var lines = Wrap(text, paint, box.Rect.Width);          // greedy, split on ' '
        if (size <= floor || lines.Count * size * box.LineHeightEm <= max) return (size, lines);
    }
}
```
- [ ] **Step 3: Paginator.** Take `var snapshot = theme.ToSnapshot();` once. Replace `WrapUnits` with a one-line-at-a-time wrapper and paginate:

```csharp
private static ScriptureParagraphLine NextLine(List<WrapUnit> units, ref int i, SKPaint body, SKPaint sup, float maxWidth, bool isHeader)
{
    var runs = new List<ScriptureParagraphRun>();
    float width = 0f;
    for (; i < units.Count; i++)
    {
        var add = runs.Count == 0 ? units[i].Runs : PrependSpace(units[i].Runs);
        var w = MeasureRuns(add, body, sup);
        if (runs.Count > 0 && width + w > maxWidth) break;
        runs.AddRange(add);
        width += w;
    }
    return new ScriptureParagraphLine(runs, isHeader);
}
```
In `PaginateAtFontSize(verses, header, snapshot, bodySize)`: `scale = bodySize / snapshot.FontSize`; `first = ThemeLayouts.Resolve(snapshot, FirstSlide, scale)`, `rest = ...FollowingSlides`; each page uses its layout's Body: `size = body.FontSize * scale`, its width, `lineHeight = size * body.LineHeightEm`, `maxHeight = body.Rect.Height`, paints built from that box's font. Page 1 begins with the header lines from `ScriptureHeaderFit` (they do not count against the body height). Loop `while (i < units.Count)`: take a line at the current page's width; if the page already has a body line and `used + lineHeight > maxHeight + 0.5f`, rewind `i`, close the page and continue with the Following box. The page's `FontSize` stays `bodySize` (the theme's scale); the shrink loop in `Paginate` is unchanged, with `theme.FontSize` as the nominal size.

- [ ] **Step 4: Builder.** `bool isFirst = lines.Any(l => l.IsHeader);` `scale = bodyFontSize / theme.FontSize;` resolve that layout at that scale; `LayoutRender.Compose` with header lines placed from `LayoutRender.Top(headerBox, ...)` at the fitted size, and body lines from `LayoutRender.Top(bodyBox, ...)` with today's superscript ratios.
- [ ] **Step 5:** `theme-scripture-*` unchanged except `theme-scripture-long-header`; delete its two files, regenerate only that case (`-Filter` plus `UPDATE_GOLDENS=1`), look at it.
- [ ] **Step 6: Commit** `feat: scripture slides use first and following layouts; long headers shrink to fit`

---

### Task 6: Theme model carries layouts

**Files:**
- Modify: `HandsLiftedApp.Data/Models/SlideTheme/BaseSlideTheme.cs`
- Create: `HandsLiftedApp.Data/Models/SlideTheme/BaseSlideTheme.Layouts.cs` (make the class `partial`)
- Test: `HandsLiftedApp.Tests/Models/SlideTheme/BaseSlideThemeLayoutTests.cs`

**Produces:** `SlideLayout`, `SongTitleLayout`, `StanzaLayout`, `FirstSlideLayout`, `FollowingSlidesLayout` (`CustomSlide?`), `[XmlIgnore] string? LayoutsXml` (the JSON form), change notification `"Layouts"`.

- [ ] **Step 1: Failing tests** (inside `DispatcherTestThread.Run`): XML without layouts loads with all null and serializes with no layout elements; layouts round-trip through `SlideThemeXmlSerializer` and through `JsonConvert` (the built-in default theme lives in `appstate.json`); `CopyFrom` produces independent copies and, when both sides have a layout, keeps the target's `CustomSlide` object; editing an element's text, adding an element and changing a layout's background each raise the theme's `Changed`.
- [ ] **Step 2: Implement.**
  - Five `[DataMember, JsonIgnore]` properties; each setter calls `Rewatch()` and raises `"Layouts"`. `XmlSerializer` omits null reference members, so old-style files stay byte-identical.
  - `LayoutsXml`: get = null when all five are null, else `XmlSerializer` of a small `ThemeLayoutsDocument { SlideLayout ... }` class; set = deserialize and assign. `[JsonProperty("Layouts")]`. JSON must not serialize `CustomSlide` directly: Newtonsoft cannot construct the abstract `SlideElement`, and the two-way `Calculated*` setters could overwrite real values.
  - `Rewatch()`: unhook all, then hook each layout's `PropertyChanged`, its `SlideElements.CollectionChanged` (rehook) and each element's `PropertyChanged`; skip names starting `Calculated` and `LineHeight`; raise `this.RaisePropertyChanged("Layouts")`. This single event is what makes slide instances re-render, scripture repaginate, thumbnails refresh and the library save; no other consumer needs a nested watch.
  - `CopyFrom`: exclude the five properties and `LayoutsXml` from the reflection loop, then for each layout:

```csharp
private static CustomSlide? CopyLayout(CustomSlide? from, CustomSlide? into)
{
    if (from == null) return null;
    var clone = CloneLayout(from);                       // XmlSerializer round trip
    if (into == null) return clone;
    into.BackgroundArgb = clone.BackgroundArgb;
    into.BackgroundGraphicFilePath = clone.BackgroundGraphicFilePath;
    into.BackgroundOpacity = clone.BackgroundOpacity;
    into.SlideElements.Clear();
    foreach (var e in clone.SlideElements) into.SlideElements.Add(e);
    return into;
}
```
- [ ] **Step 3:** Full `Tests` run PASS (`ThemeEditRecorderTests`, `SlideThemeLibraryTests` especially).
- [ ] **Step 4: Commit** `feat: themes can hold layouts`

---

### Task 7: Core plumbing: snapshots, media paths, undo comparison, reflow, previews

**Files:**
- Modify: `Core/Render/Skia/ThemeSnapshotExtensions.cs`, `Core/Models/Library/SlideThemeLibrary.cs` (`LoadFile`, `RenderBytes`), `Core/Models/Library/SlideBlockIndex.cs` (move `PathSlots` for one slide into `Core/Utils/CustomSlidePaths.cs`), `Core/Undo/ThemeEditRecorder.cs`, `Core/Models/Library/ReflowMetrics.cs`, `Core/Render/Skia/Builders/ThemePreviewSpecBuilder.cs`
- Test: extend `ThemeSnapshotTests`, `SlideThemeLibraryTests`, `ThemeEditRecorderTests`, `ReflowMetrics` tests, `ThemePreviewSpecBuilderTests`

- [ ] **Step 1: Failing tests:** a theme with a `StanzaLayout` maps to `Layouts.Stanza` with placeholders by role, art in draw order (`SlideElements` reversed, index 0 frontmost) and `TextAlign` Justify as Center for placeholders; a second box with the same role is art; layout image paths are stored relative and loaded absolute; a layout edit is one undo step labelled "Edit Text"/"Move Element" and undo removes a first-attached layout; `ReflowMetrics.FromTheme` uses the Stanza Body box; a theme with a picture in its layout shows it in the preview.
- [ ] **Step 2: Implement.**
  - `ToSnapshot(this BaseSlideTheme)` adds `Layouts:` mapping each non-null layout. `LineHeight` for boxes is computed `(int)(FontSize * LineHeightEm)`, never read from the async `TextElement.LineHeight`. Render threads call this while the UI may edit: copy `SlideElements.ToArray()` inside a retry loop (3 tries, `InvalidOperationException`/`ArgumentException`).
  - `CustomSlidePaths.Slots(CustomSlide)`; apply to all five layouts after `ToAbsolute`/`ToStored`. `RenderBytes` already works on a `CopyFrom` copy, which is now deep.
  - `ThemeEditRecorder`: `KeyProperties` excludes the five layout properties (`LayoutsXml` stays, and is the comparison key). `Label` compares `LayoutsXml`; when only layouts differ, describe with `SlideSnapshot.Describe` of the one layout that changed (else "Edit Layout"). `ThemeEditAction.TryMerge` also requires the same layout kind and `SlideSnapshot.ChangedElements` result, as `SlideStateAction` does. Add `BeginBatch(string)` with the same nesting logic as `CustomSlideEditRecorder`.
  - `ReflowMetrics.FromTheme`: `var box = ThemeLayouts.Resolve(theme.ToSnapshot(), ThemeLayoutKind.Stanza).Find(PlaceholderRole.Body)`; widths, height, size, em and ratio from it; `Default` when there is no box or no autofit.
  - `ThemePreviewSpecBuilder`: delete the background override (`spec with { Background = ... }`); `hasMotionBackground: false` already yields the layout's colour/image.
- [ ] **Step 3:** Full script PASS. Grep `theme\.(TextArgb|BackgroundGraphicFilePath|BackgroundArgb|FontFamilyAsText|FontSize)` in Core: every remaining hit must be the legacy designer panel.
- [ ] **Step 4: Commit** `feat: theme layouts are saved, undone, previewed and rendered`

## Checkpoint A: no visible change

The app looks and behaves as before (except long scripture headers). Run it with `tools\devtools.ps1 start`, open the designer, a song and a reading. This is a safe point to merge or pause.

---

### Task 8: Role selector on the toolbar (themes and slide blocks)

**Files:** `Parts/CustomSlideToolbar.axaml(.cs)`, `CustomSlideEditor.axaml.cs`, `SlideElementCommands.cs`; tests beside the existing `SetBody` tests and a UI test.

**Produces:** `SlideElementCommands.SetRole(CustomSlide, TextElement, TextRole)` (clears the role from any other box; `SetBody` calls it); toolbar `RoleChangeRequested` replacing `BodyToggle`; `Toolbar.AllowedRoles` (slide blocks: None, Body; themes set it per layout).

- [ ] **Step 1:** Failing tests: assigning Title moves it from the other box in one undo step; the box lists only `AllowedRoles`.
- [ ] **Step 2:** Implement with a non-focusable flyout button listing the roles (a focusable `ComboBox` would end inline editing).
- [ ] **Step 3:** PASS. **Commit** `feat: pick a placeholder role for a text box`

---

### Task 9: The custom slide editor can edit a theme layout

**Files:**
- Create: `Core/Undo/ISlideEditHistory.cs`, `Core/Views/Designer/ThemeLayoutDrafts.cs`
- Modify: `CustomSlideEditHistories`, `ThemeEditHistories.cs`, `CustomSlideEditor.axaml.cs`

**Produces:**

```csharp
public interface ISlideEditHistory { UndoStack Stack { get; } IDisposable BeginBatch(string description); }
// CustomSlideEditor:
public Func<CustomSlide, ISlideEditHistory?>? HistoryProvider { get; set; }   // default: CustomSlideEditHistories
// ThemeLayoutDrafts:
public CustomSlide For(BaseSlideTheme theme, ThemeLayoutKind kind);   // the saved layout, or a cached draft
public static CustomSlide FromSnapshot(LayoutSnapshot layout);        // boxes rounded to ints, items reversed, roles set
```
Drafts carry sample text (`ThemePreviewSpecBuilder.SampleLyrics`, a title, copyright, header, verse). A draft is watched; its **first** real change (not `Calculated*`/`LineHeight`) attaches it: if the theme has no layouts at all, attach a draft for **every** layout of its type (General: Slide; Song: SongTitle, Stanza; Scripture: FirstSlide, FollowingSlides), else just this one. Attaching happens before any theme notification, so the recorder sees one step (inside the editor's batch when there is one). Drafts are dropped when the theme's `LayoutsXml`, type or flat values change.

- [ ] **Step 1: Failing tests:** opening a layout changes nothing on the theme and writes no file; moving a box attaches all layouts of the type in one undo step and keeps the rendered legacy output within 1 px; undo returns to no layouts; `FromSnapshot(Resolve(theme, kind))` for each kind renders, through the builders, within the golden tolerance.
- [ ] **Step 2:** Implement; replace `_activeHistory`'s type with `ISlideEditHistory`. The editor re-reads `DataContext` when the designer hands it a different object (after undo removes a layout).
- [ ] **Step 3:** PASS. **Commit** `feat: custom slide editor can edit a theme layout`

---

### Task 10: The new theme designer

**Files:** `SlideThemeDesigner.axaml(.cs)`; delete preview code that constructs `SongSlideInstance`/`SongTitleSlideInstance`/`ScriptureSlideInstance`; `HandsLiftedApp.UiTests/ThemeDesignerUiTests.cs`.

Layout of the window: theme list (unchanged, with its menus) | tabs per layout for the type (General: "Slide"; Song: "Song title", "Stanza"; Scripture: "First slide", "Following slides") hosting one `CustomSlideEditor`, with a "Preview" toggle and a "Copy from the other layout" button above | settings panel: Name, Type, Background mode, motion video, motion speed, Scripture max shrink.

- [ ] **Step 1: Failing UI tests** (poll, no fixed sleeps; screenshots, and read them): tabs follow the type; editing the stanza box changes the list thumbnail; preview toggle shows builder output; undo/redo buttons work after switching tabs; changing Type keeps saved layouts; "Copy from the other layout" copies background and elements and keeps this layout's role boxes' roles; the designer creates no slide instances.
- [ ] **Step 2:** Implement. Preview is one `SlideCanvas` fed by `SongSlideSpecBuilder.Build(sample, theme, false)`, the pure title builder, or `Paginate` + scripture builder (page 1 for First, page 2 for Following with a longer sample). `HistoryProvider = _ => _history`. Keep Ctrl+Z routing in one place: the designer's `OnKeyDown` must see `e.Handled` from the editor. Remove the flat font/alignment/shadow/background panels and `ChangeThemeBgGraphic_OnClick`; keep Import/Export/Duplicate/Set default.
- [ ] **Step 3:** Full script PASS. **Commit** `feat: theme designer edits layouts`

---

### Task 11: Documentation and live check

- [ ] Update `CLAUDE.md` (a "Theme layouts" section: `ThemeLayouts.Resolve` is the only conversion/derivation; `"Layouts"` notification; drafts; JSON as XML string).
- [ ] Write `docs/superpowers/plans/2026-12-31-themes-as-layouts-manual-checklist.md`: open an old library, confirm no theme file's timestamp changed; edit each layout; add a logo; check projector, stage display, main NDI, thumbnails; motion theme at 70% opacity; export/import; built-in default theme survives a restart.
- [ ] Run the checklist items that devtools can drive (`tools\devtools.ps1 start`, throw-away profile) and record which need a human.
- [ ] **Commit** `docs: theme layouts`

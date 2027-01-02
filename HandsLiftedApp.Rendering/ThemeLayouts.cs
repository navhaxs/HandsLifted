// The layouts of a slide theme as plain values, and the only place that turns a theme's flat values into layouts or
// derives a missing layout from a saved one.
using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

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

/// <summary>The layouts a theme has saved; the others are derived by <see cref="ThemeLayouts.Resolve"/>.</summary>
public sealed record ThemeLayoutSet(LayoutSnapshot? Slide = null, LayoutSnapshot? SongTitle = null,
    LayoutSnapshot? Stanza = null, LayoutSnapshot? FirstSlide = null, LayoutSnapshot? FollowingSlides = null)
{
    public bool IsEmpty => Slide == null && SongTitle == null && Stanza == null && FirstSlide == null && FollowingSlides == null;
}

public static class ThemeLayouts
{
    private const float HeaderRatio = ScriptureLayoutConstants.HeaderFontSizeRatio;
    private const float HeaderGap = ScriptureLayoutConstants.HeaderSpacingBelow;

    private static readonly SKRect SlideBodyRect = SKRect.Create(50, 80, 1820, 920);
    private static readonly SKRect ScriptureBodyRect = SKRect.Create(80, 80, 1760, 920);

    /// <param name="scale">Scripture shrink: only the converted (legacy) geometry depends on it, so that an unedited
    /// theme keeps today's flowing body position at a shrunk size. Font sizes and the header box are not scaled here;
    /// the caller scales them, as it does for saved layouts.</param>
    public static LayoutSnapshot Resolve(ThemeSnapshot theme, ThemeLayoutKind kind, float scale = 1f)
    {
        var set = theme.Layouts;
        // A General theme has one editable layout, so songs and readings follow it: the others it may have saved as
        // another type are kept but not used. Its source is what the Slide layout shows.
        if (theme.IsGeneral && set != null)
            set = new ThemeLayoutSet(Slide: set.Slide ?? set.Stanza ?? set.FollowingSlides);
        if (set == null || set.IsEmpty) return Legacy(theme, kind, scale);

        // A theme's one-body layout: what songs and scripture derive from.
        var slide = set.Slide ?? set.Stanza;

        return kind switch
        {
            ThemeLayoutKind.Slide => slide ?? set.FollowingSlides ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.Stanza => set.Stanza ?? set.Slide ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.FollowingSlides =>
                set.FollowingSlides ?? TopAligned(ScriptureMargins(slide)) ?? Legacy(theme, kind, scale),
            ThemeLayoutKind.SongTitle => set.SongTitle ?? DeriveTitle(theme, Resolve(theme, ThemeLayoutKind.Slide)),
            ThemeLayoutKind.FirstSlide => set.FirstSlide
                // Nothing to derive from: stay the converted layout, which follows the shrink scale.
                ?? ((slide ?? set.FollowingSlides) is { } source
                    ? DeriveFirst(ScriptureMargins(source)!)
                    : Legacy(theme, kind, scale)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static LayoutSnapshot Legacy(ThemeSnapshot t, ThemeLayoutKind kind, float scale)
    {
        PlaceholderItem Box(PlaceholderRole role, SKRect rect, float size, float em, TextAlign align,
            VerticalAlign vertical, float autofitMinRatio = 0f, int? weight = null, int? lineHeight = null)
        {
            var style = new TextElementSnapshot(0, 0, 0, 0, "", t.FontFamily, weight ?? t.FontWeight, t.Italic,
                Underline: false, FontSize: 0, lineHeight ?? (int)(size * em),
                align == TextAlign.Justify ? TextAlign.Center : align, vertical, t.TextColor, SKColors.Transparent,
                t.Shadow, autofitMinRatio);
            return Sized(new PlaceholderItem(role, rect, style, size, em));
        }

        var items = new List<LayoutItem>();
        switch (kind)
        {
            case ThemeLayoutKind.Slide:
            case ThemeLayoutKind.Stanza:
                // On a box a ratio of 0 means autofit is off, but a theme with autofit on may have a ratio of 0.
                var ratio = t.AutofitEnabled ? Math.Max(t.AutofitMinFontSizeRatio, float.Epsilon) : 0f;
                items.Add(Box(PlaceholderRole.Body, SlideBodyRect, t.FontSize, t.LineHeightEm, t.TextAlign,
                    VerticalAlign.Center, ratio, lineHeight: (int)t.LineHeight));
                break;
            case ThemeLayoutKind.SongTitle:
                items.Add(Box(PlaceholderRole.Title, SKRect.Create(80, 80, 1760, 920), t.TitleFontSize, t.LineHeightEm,
                    t.TitleTextAlign, t.TitleVerticalAlign));
                items.Add(Box(PlaceholderRole.Copyright, SKRect.Create(80, 780, 1760, 240), t.CopyrightFontSize, 1.2f,
                    t.CopyrightTextAlign, VerticalAlign.Bottom));
                break;
            case ThemeLayoutKind.FollowingSlides:
                items.Add(Box(PlaceholderRole.Body, ScriptureBodyRect, t.FontSize, t.LineHeightEm, t.TextAlign,
                    VerticalAlign.Top));
                break;
            case ThemeLayoutKind.FirstSlide:
                // The header box is one header line at the theme's size; the body starts below the header as shrunk.
                var headerSize = t.FontSize * HeaderRatio;
                var shrunkHeaderHeight = t.FontSize * scale * HeaderRatio * t.LineHeightEm;
                items.Add(Box(PlaceholderRole.Header, SKRect.Create(80, 80, 1760, headerSize * t.LineHeightEm),
                    headerSize, t.LineHeightEm, t.TextAlign, VerticalAlign.Top, weight: (int)SKFontStyleWeight.Bold));
                items.Add(Box(PlaceholderRole.Body, new SKRect(80, 80 + shrunkHeaderHeight + HeaderGap, 1840, 1000),
                    t.FontSize, t.LineHeightEm, t.TextAlign, VerticalAlign.Top));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        return new LayoutSnapshot(t.BackgroundColor, t.BackgroundOpacity, t.BackgroundGraphicPath, items);
    }

    // Brings the style's rounded copies in step with the box's float geometry and size.
    private static PlaceholderItem Sized(PlaceholderItem p) => p with
    {
        Style = p.Style with
        {
            X = (int)MathF.Round(p.Rect.Left),
            Y = (int)MathF.Round(p.Rect.Top),
            Width = (int)MathF.Round(p.Rect.Width),
            Height = (int)MathF.Round(p.Rect.Height),
            FontSize = (int)MathF.Round(p.FontSize)
        }
    };

    private static LayoutSnapshot ReplaceBody(LayoutSnapshot layout, Func<PlaceholderItem, PlaceholderItem> change) =>
        layout with
        {
            Items = layout.Items
                .Select(i => i is PlaceholderItem { Role: PlaceholderRole.Body } body ? change(body) : i)
                .ToList()
        };

    // Scripture has 80 px side margins, the Slide Body 50. An unmoved Body keeps scripture's margins, so editing
    // something else on a General theme does not re-wrap readings.
    private static LayoutSnapshot? ScriptureMargins(LayoutSnapshot? layout) => layout == null
        ? null
        : ReplaceBody(layout, p => p.Rect == SlideBodyRect ? Sized(p with { Rect = ScriptureBodyRect }) : p);

    private static LayoutSnapshot? TopAligned(LayoutSnapshot? layout) => layout == null
        ? null
        : ReplaceBody(layout, p => p with { Style = p.Style with { VerticalAlign = VerticalAlign.Top } });

    // Default boxes: geometry, size and alignment from the theme's (kept) title settings; font, colour and shadow
    // from the Slide layout's Body, which is what the user can edit. They take the Body's place in the draw order.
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
            })
            .ToList<LayoutItem>();

        var items = slide.Items
            .Where(i => i is not PlaceholderItem p || ReferenceEquals(p, body))
            .ToList();
        var at = body == null ? items.Count : items.IndexOf(body);
        if (body != null) items.RemoveAt(at);
        items.InsertRange(at, boxes);
        return slide with { Items = items };
    }

    // A Header box where the Body starts, one header line high, and the Body shortened to begin below it.
    private static LayoutSnapshot DeriveFirst(LayoutSnapshot slide)
    {
        var body = slide.Find(PlaceholderRole.Body);
        if (body == null) return slide;

        var size = body.FontSize * HeaderRatio;
        var height = size * body.LineHeightEm;
        var header = Sized(body with
        {
            Role = PlaceholderRole.Header,
            Rect = SKRect.Create(body.Rect.Left, body.Rect.Top, body.Rect.Width, height),
            FontSize = size,
            Style = body.Style with
            {
                FontWeight = (int)SKFontStyleWeight.Bold, LineHeight = (int)height,
                VerticalAlign = VerticalAlign.Top, AutofitMinRatio = 0
            }
        });
        var shortened = Sized(body with
        {
            Rect = new SKRect(body.Rect.Left, Math.Min(body.Rect.Bottom, body.Rect.Top + height + HeaderGap),
                body.Rect.Right, body.Rect.Bottom),
            Style = body.Style with { VerticalAlign = VerticalAlign.Top }
        });

        return slide with
        {
            Items = slide.Items
                .SelectMany(i => ReferenceEquals(i, body) ? new LayoutItem[] { shortened, header } : new[] { i })
                .ToList()
        };
    }
}

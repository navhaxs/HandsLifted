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
    /// <summary>The layout used when only a theme is chosen.</summary>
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
                : elements.OfType<TextElement>()
                    .FirstOrDefault(t => t.Role == placeholder.Role && !ReferenceEquals(t, body));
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

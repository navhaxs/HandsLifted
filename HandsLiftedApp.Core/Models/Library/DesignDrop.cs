using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Models.Library;

public enum DesignDropEffect
{
    Link,
    Apply,
}

/// <summary>What a drop would do. <c>Kind</c> and <c>Slides</c> are set for an apply only.</summary>
public sealed record DesignDropPlan(
    DesignDropEffect Effect,
    ThemeLayoutKind? Kind,
    IReadOnlyList<CustomSlide> Slides,
    string Text);

/// <summary>Whether a design can be dropped on something, and what that does. No UI.</summary>
public static class DesignDrop
{
    /// <summary>Null when the drop is refused.</summary>
    /// <param name="slide">The thumbnail pointed at, null for the whole item.</param>
    /// <param name="marked">That group's marked custom slides.</param>
    public static DesignDropPlan? Plan(BaseSlideTheme theme, Item item,
        CustomSlide? slide = null, IReadOnlyCollection<CustomSlide>? marked = null) => item switch
    {
        SongItemInstance { ResolvedSong: not null } when theme.AppliesToSongs() => Link(theme, "song"),
        ScriptureItemInstance when theme.AppliesToScripture() => Link(theme, "scripture"),
        MediaGroupItemInstance group => Apply(theme, group, slide, marked),
        _ => null,
    };

    private static DesignDropPlan Link(BaseSlideTheme theme, string target) =>
        new(DesignDropEffect.Link, null, Array.Empty<CustomSlide>(), $"Link \"{theme.Name}\" to {target}");

    private static DesignDropPlan? Apply(BaseSlideTheme theme, MediaGroupItemInstance group,
        CustomSlide? slide, IReadOnlyCollection<CustomSlide>? marked)
    {
        var kind = SlideThemeApplier.DefaultKind(theme.Type);
        var eligible = group.Items.OfType<MediaGroupItem.SlideItem>()
            .Select(i => i.SlideData)
            .Where(s => SlideThemeApplier.FindBody(s, kind) != null)
            .ToList();

        if (slide != null)
        {
            if (!eligible.Contains(slide)) return null;
            eligible = marked != null && marked.Contains(slide)
                ? eligible.Where(marked.Contains).ToList()
                : new List<CustomSlide> { slide };
        }

        if (eligible.Count == 0) return null;

        var what = eligible.Count > 1 ? $"{eligible.Count} slides"
            : slide != null ? "slide"
            : "1 slide";
        return new DesignDropPlan(DesignDropEffect.Apply, kind, eligible, $"Apply \"{theme.Name}\" to {what}");
    }
}

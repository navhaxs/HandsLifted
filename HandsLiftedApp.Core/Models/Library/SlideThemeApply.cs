using System.Collections.Generic;
using System.IO;
using System.Linq;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>"Apply theme": copies one theme layout onto slides, as one undo step.</summary>
public static class SlideThemeApply
{
    /// <returns>How many slides changed.</returns>
    /// <exception cref="MediaLibraryNotConfiguredException">
    /// The layout has a picture file and there is no Media Library to copy it into. No slide is changed.
    /// </exception>
    public static int Execute(UndoStack stack, IReadOnlyList<CustomSlide> slides, BaseSlideTheme theme,
        ThemeLayoutKind kind, string? mediaLibraryPath)
    {
        var targets = slides.Where(s => SlideThemeApplier.FindBody(s, kind) != null).ToList();
        if (targets.Count == 0) return 0;

        // pictures are copied once, before any slide is touched
        var layout = LocalisedLayout(theme, kind, mediaLibraryPath);

        var action = SlideEditsAction.Run(targets, s => SlideThemeApplier.Apply(s, layout, kind), "Apply Theme",
            out var changed);
        if (action != null) stack.Record(action);
        return changed;
    }

    /// <summary>The theme's layout, with its picture files copied into the Media Library.</summary>
    /// <exception cref="MediaLibraryNotConfiguredException">There is a picture file and no Media Library.</exception>
    internal static LayoutSnapshot LocalisedLayout(BaseSlideTheme theme, ThemeLayoutKind kind,
        string? mediaLibraryPath)
    {
        var layout = ThemeLayouts.Resolve(theme.ToSnapshot(), kind);
        return layout with
        {
            BackgroundGraphicPath = Localise(layout.BackgroundGraphicPath, mediaLibraryPath),
            Items = layout.Items.Select(item => item is ArtItem { Element: ImageElementSnapshot image }
                ? new ArtItem(image with { FilePath = Localise(image.FilePath, mediaLibraryPath) ?? "" })
                : item).ToList(),
        };
    }

    // built-in avares:// pictures (not fully qualified) and missing files stay as they are
    private static string? Localise(string? path, string? library) =>
        !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && File.Exists(path)
            ? PortableAssetCopier.ImportIntoMediaLibrary(path, library)
            : path;
}

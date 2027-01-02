using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>Performs a drop planned by <see cref="DesignDrop"/>, as one undo step in one history.</summary>
public static class DesignDropApply
{
    /// <returns>False if nothing changed.</returns>
    public static bool Execute(PlaylistInstance playlist, Item item, BaseSlideTheme theme, DesignDropPlan plan)
    {
        if (plan.Effect == DesignDropEffect.Link) return Link(playlist, item, theme);

        try
        {
            return item switch
            {
                SlideBlockItemInstance block => ApplyToBlock(playlist, block, theme, plan),
                MediaGroupItemInstance group => ApplyToGroup(playlist, group, theme, plan),
                _ => false,
            };
        }
        catch (Exception ex) when (ex is MediaLibraryNotConfiguredException or IOException
                                       or UnauthorizedAccessException)
        {
            Log.Error(ex, "Could not apply theme {Theme}", theme.Name);
            MessageBus.Current.SendMessage(new MessageWindowViewModel
                { Title = "Couldn't apply the theme", Content = ex.Message });
            return false;
        }
    }

    // The same setters as the theme pickers use: the existing recorders make the step.
    private static bool Link(PlaylistInstance playlist, Item item, BaseSlideTheme theme)
    {
        // a drop is a step of its own, however soon after the last one it comes
        playlist.UndoStack.EndMerge();
        switch (item)
        {
            case SongItemInstance song when song.Design != theme.Id:
                song.Design = theme.Id;
                break;
            case ScriptureItemInstance scripture when scripture.Design != theme.Id:
                scripture.ResolvedDesignTheme = theme;
                break;
            default:
                return false;
        }

        playlist.UndoStack.EndMerge();
        return true;
    }

    private static bool ApplyToBlock(PlaylistInstance playlist, SlideBlockItemInstance item, BaseSlideTheme theme,
        DesignDropPlan plan)
    {
        var kind = plan.Kind!.Value;

        // with the block's editor open the step belongs to that window's history
        var window = SlideBlockEditorWindow.Find(item.SlideBlockId);
        if (window?.DataContext is SlideBlockEditorViewModel)
            return window.ApplyTheme(theme, kind, InWindow(window.AllSlides(), item, plan.Slides)) > 0;

        if (Edit(theme, kind, plan.Slides) is not var (targets, edit)) return false;

        var step = BlockLayoutAction.Run(item, targets, edit);
        if (step == null) return false;

        playlist.UndoStack.Record(step);
        return true;
    }

    // Null if none of the slides can take the layout. Pictures are copied once, before any slide is touched.
    private static (IReadOnlyList<CustomSlide>, Action<CustomSlide>)? Edit(BaseSlideTheme theme, ThemeLayoutKind kind,
        IReadOnlyList<CustomSlide> slides)
    {
        var targets = slides.Where(s => SlideThemeApplier.FindBody(s, kind) != null).ToList();
        if (targets.Count == 0) return null;

        var layout = SlideThemeApply.LocalisedLayout(theme, kind, Globals.Instance.AppPreferences?.MediaLibraryPath);
        return (targets, s => SlideThemeApplier.Apply(s, layout, kind));
    }

    // The window normally holds the same slide objects. If not, they are matched by position.
    private static IReadOnlyList<CustomSlide> InWindow(IReadOnlyList<CustomSlide> windowSlides,
        SlideBlockItemInstance item, IReadOnlyList<CustomSlide> planned)
    {
        if (planned.All(windowSlides.Contains)) return planned;

        var own = item.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToList();
        return planned.Select(s => own.IndexOf(s))
            .Where(i => i >= 0 && i < windowSlides.Count)
            .Select(i => windowSlides[i])
            .ToList();
    }

    private static bool ApplyToGroup(PlaylistInstance playlist, MediaGroupItemInstance group, BaseSlideTheme theme,
        DesignDropPlan plan)
    {
        if (Edit(theme, plan.Kind!.Value, plan.Slides) is not var (targets, edit)) return false;

        var step = GroupLayoutAction.Run(playlist, group, targets, edit);
        if (step == null) return false;

        playlist.UndoStack.Record(step);
        return true;
    }
}

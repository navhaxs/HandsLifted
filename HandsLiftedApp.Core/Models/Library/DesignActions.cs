using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.SlideTheme;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Models.Library;

/// <summary>
/// The design gallery's changes to the theme library, each one step on the playlist's history. An open designer
/// window does not record them too (<see cref="ExternalThemeEdit"/>). The static helpers are shared with it.
/// </summary>
public sealed class DesignActions
{
    private readonly PlaylistInstance _playlist;

    public DesignActions(PlaylistInstance playlist) => _playlist = playlist;

    public BaseSlideTheme Add(SlideThemeType type) => AddTheme(new BaseSlideTheme { Type = type });

    public BaseSlideTheme Duplicate(BaseSlideTheme theme) => AddTheme(CopyOf(theme));

    public void AddImported(BaseSlideTheme theme)
    {
        EnsureUniqueId(_playlist.Designs, theme);
        AddTheme(theme);
    }

    /// <returns>Null if the theme was removed, else why it cannot be.</returns>
    public string? Remove(BaseSlideTheme theme)
    {
        if (RemoveRefusal(theme, _playlist, Globals.Instance.AppPreferences) is { } refusal) return refusal;

        var index = _playlist.Designs.IndexOf(theme);
        if (index >= 0)
            _playlist.UndoStack.Execute(StructureStep(_playlist.Designs, theme, index, add: false, "Delete Theme"));
        return null;
    }

    public void MoveTo(BaseSlideTheme theme, SlideThemeType type)
    {
        if (theme.Type == type) return;
        _playlist.UndoStack.Execute(new ExternalThemeAction(
            new ThemeTypeAction(_playlist, theme.Id, theme.Type, type)));
    }

    public void SetDefault(BaseSlideTheme theme, DefaultThemeKind kind) =>
        _playlist.UndoStack.Execute(new SetDefaultThemeAction(Globals.Instance.AppPreferences, _playlist, kind,
            theme.Id, Globals.Instance.SaveAppPreferences));

    public static string? RemoveRefusal(BaseSlideTheme theme, PlaylistInstance playlist,
        AppPreferencesViewModel? prefs)
    {
        var id = theme.Id;
        if (id == prefs?.DefaultTheme?.Id
            || id == prefs?.DefaultSongThemeId
            || id == prefs?.DefaultSongMotionThemeId
            || id == prefs?.DefaultScriptureThemeId
            || id == playlist.DefaultSongThemeId
            || id == playlist.DefaultSongMotionThemeId
            || id == playlist.DefaultScriptureThemeId)
            return "Cannot remove a theme that is set as a default";

        return playlist.Designs.Count > 1 ? null : "Must have at least one slide theme";
    }

    public static BaseSlideTheme CopyOf(BaseSlideTheme theme)
    {
        var copy = new BaseSlideTheme();
        copy.CopyFrom(theme);
        copy.Id = Guid.NewGuid();
        copy.Name = $"{theme.Name} (Copy)";
        return copy;
    }

    public static void EnsureUniqueId(IEnumerable<BaseSlideTheme> themes, BaseSlideTheme theme)
    {
        if (themes.Any(t => t.Id == theme.Id)) theme.Id = Guid.NewGuid();
    }

    /// <summary>Asks where to, and writes the theme there; a failure is reported to the user.</summary>
    public static async Task ExportAsync(TopLevel topLevel, BaseSlideTheme theme)
    {
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save File",
            FileTypeChoices = new[] { XmlFileType() }
        });
        if (file == null) return;

        await using var stream = await file.OpenWriteAsync();
        // OpenWriteAsync may not truncate an existing file; stale trailing bytes would corrupt it.
        stream.SetLength(0);
        // Serialize with centralized utility and error handling
        if (!await SlideThemeXmlSerializer.TrySerializeAsync(theme, stream))
        {
            MessageBus.Current.SendMessage(new MessageWindowViewModel()
            {
                Title = "Export failed",
                Content = "There was a problem writing the XML for this theme. Please check logs for details."
            });
        }
    }

    /// <summary>Asks for a file and reads a theme from it: null if cancelled, or unreadable (which is reported).</summary>
    public static async Task<BaseSlideTheme?> PickImportAsync(TopLevel topLevel)
    {
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open File",
            FileTypeFilter = new[] { XmlFileType() }
        });
        if (files.Count < 1) return null;

        await using var stream = await files[0].OpenReadAsync();
        if (SlideThemeXmlSerializer.TryDeserialize(stream, out var theme) && theme != null) return theme;

        MessageBus.Current.SendMessage(new MessageWindowViewModel()
        {
            Title = "Import failed",
            Content = "There was a problem reading the XML for this theme. The file may be invalid or corrupted."
        });
        return null;
    }

    private static FilePickerFileType XmlFileType() => new("XML Document")
    {
        Patterns = new[] { "*.xml" },
        MimeTypes = new[] { "text/xml" }
    };

    private BaseSlideTheme AddTheme(BaseSlideTheme theme)
    {
        var themes = _playlist.Designs;
        using (ExternalThemeEdit.Begin()) themes.Add(theme);

        _playlist.UndoStack.Record(StructureStep(themes, theme, themes.IndexOf(theme), add: true, "Add Theme"));
        return theme;
    }

    private IUndoableAction StructureStep(ObservableCollection<BaseSlideTheme> themes, BaseSlideTheme theme, int index,
        bool add, string description)
    {
        var id = theme.Id;
        return new ExternalThemeAction(
            new ThemeStructureAction(themes, ThemeSnapshot.Of(theme), index, add, description), add,
            // the same rule as for removing it by hand
            () => themes.FirstOrDefault(t => t.Id == id) is { } current
                  && RemoveRefusal(current, _playlist, Globals.Instance.AppPreferences) != null);
    }

    // Writes the type alone: a whole-theme snapshot would also take back what a designer window changed since.
    private sealed class ThemeTypeAction : IUndoableAction
    {
        private readonly PlaylistInstance _playlist;
        private readonly Guid _id;
        private readonly SlideThemeType _before;
        private readonly SlideThemeType _after;

        public ThemeTypeAction(PlaylistInstance playlist, Guid id, SlideThemeType before, SlideThemeType after)
        {
            _playlist = playlist;
            _id = id;
            _before = before;
            _after = after;
        }

        public string Description => "Move Theme";

        public void Do() => Write(_after);
        public void Undo() => Write(_before);

        private void Write(SlideThemeType type)
        {
            // it may have been removed in a designer window since
            if (_playlist.Designs.FirstOrDefault(t => t.Id == _id) is { } theme) theme.Type = type;
        }
    }
}

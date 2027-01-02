using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class DesignActionsTests
{
    private static Task Run(Action<PlaylistInstance, DesignActions> body) => DispatcherTestThread.Run(() =>
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        var playlist = new PlaylistInstance
        {
            Designs = new ObservableCollection<BaseSlideTheme>
            {
                new() { Name = "Default", FontSize = 100 },
                new() { Name = "Worship", Type = SlideThemeType.SongTheme, FontSize = 90 },
            },
        };
        Dispatcher.UIThread.RunJobs();
        playlist.UndoStack.Clear();
        body(playlist, new DesignActions(playlist));
        return Task.CompletedTask;
    });

    // one Undo takes the change back, leaving nothing else to undo, and Redo repeats it
    private static void AssertOneStep(PlaylistInstance playlist, string description, Action before, Action after)
    {
        var stack = playlist.UndoStack;
        after();
        Assert.AreEqual("Undo " + description, stack.UndoMenuText);
        Assert.IsTrue(stack.Undo());
        before();
        Assert.IsFalse(stack.CanUndo);
        Assert.IsTrue(stack.Redo());
        after();
    }

    [TestMethod]
    public Task Add_IsOneStep() => Run((playlist, actions) =>
    {
        var added = actions.Add(SlideThemeType.ScriptureTheme);

        Assert.AreSame(added, playlist.Designs[2]);
        AssertOneStep(playlist, "Add Theme",
            () => Assert.AreEqual(2, playlist.Designs.Count),
            () =>
            {
                Assert.AreEqual(added.Id, playlist.Designs[2].Id);
                Assert.AreEqual(SlideThemeType.ScriptureTheme, playlist.Designs[2].Type);
            });
    });

    [TestMethod]
    public Task Add_UndoAndRedo_KeepsEditsMadeSince() => Run((playlist, actions) =>
    {
        var added = actions.Add(SlideThemeType.General);
        added.FontSize = 42; // as the designer window would: not in this history

        playlist.UndoStack.Undo();
        playlist.UndoStack.Redo();

        Assert.AreEqual(42, playlist.Designs[2].FontSize);
    });

    [TestMethod]
    public Task Duplicate_IsOneStep() => Run((playlist, actions) =>
    {
        var source = playlist.Designs[1];

        var copy = actions.Duplicate(source);

        Assert.AreNotEqual(source.Id, copy.Id);
        AssertOneStep(playlist, "Add Theme",
            () => Assert.AreEqual(2, playlist.Designs.Count),
            () =>
            {
                Assert.AreEqual(copy.Id, playlist.Designs[2].Id);
                Assert.AreEqual("Worship (Copy)", playlist.Designs[2].Name);
                Assert.AreEqual(90, playlist.Designs[2].FontSize);
                Assert.AreEqual(SlideThemeType.SongTheme, playlist.Designs[2].Type);
            });
    });

    [TestMethod]
    public Task AddImported_IsOneStep_AndReplacesAClashingId() => Run((playlist, actions) =>
    {
        var taken = playlist.Designs[0].Id;
        var imported = new BaseSlideTheme { Name = "Imported", Id = taken };

        actions.AddImported(imported);

        Assert.AreNotEqual(taken, imported.Id);
        AssertOneStep(playlist, "Add Theme",
            () => Assert.AreEqual(2, playlist.Designs.Count),
            () => Assert.AreEqual(imported.Id, playlist.Designs[2].Id));
    });

    [TestMethod]
    public Task Remove_IsOneStep() => Run((playlist, actions) =>
    {
        var id = playlist.Designs[1].Id;

        Assert.IsNull(actions.Remove(playlist.Designs[1]));

        AssertOneStep(playlist, "Delete Theme",
            () =>
            {
                Assert.AreEqual(id, playlist.Designs[1].Id);
                Assert.AreEqual("Worship", playlist.Designs[1].Name);
            },
            () => Assert.AreEqual(1, playlist.Designs.Count));
    });

    [TestMethod]
    public Task MoveTo_IsOneStep() => Run((playlist, actions) =>
    {
        var theme = playlist.Designs[1];

        actions.MoveTo(theme, SlideThemeType.ScriptureTheme);

        AssertOneStep(playlist, "Move Theme",
            () => Assert.AreEqual(SlideThemeType.SongTheme, theme.Type),
            () => Assert.AreEqual(SlideThemeType.ScriptureTheme, theme.Type));
    });

    [TestMethod]
    public Task MoveTo_UndoLeavesEditsMadeSince() => Run((playlist, actions) =>
    {
        var theme = playlist.Designs[1];
        actions.MoveTo(theme, SlideThemeType.ScriptureTheme);
        theme.FontSize = 42; // as the designer window would: not in this history

        playlist.UndoStack.Undo();

        Assert.AreEqual(SlideThemeType.SongTheme, theme.Type);
        Assert.AreEqual(42, theme.FontSize);
    });

    [TestMethod]
    public Task MoveTo_TheSameType_RecordsNothing() => Run((playlist, actions) =>
    {
        actions.MoveTo(playlist.Designs[1], SlideThemeType.SongTheme);

        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task SetDefault_IsOneStep() => Run((playlist, actions) =>
    {
        var prefs = Globals.Instance.AppPreferences;
        var chosen = playlist.Designs[1];

        actions.SetDefault(chosen, DefaultThemeKind.Song);

        AssertOneStep(playlist, "Set Default Song Theme",
            () => Assert.IsNull(prefs.DefaultSongThemeId),
            () => Assert.AreEqual(chosen.Id, prefs.DefaultSongThemeId));
    });

    [TestMethod]
    public Task RemovingADefault_IsRefused_AndRecordsNothing() => Run((playlist, actions) =>
    {
        playlist.DefaultScriptureThemeId = playlist.Designs[1].Id;
        playlist.UndoStack.Clear();

        var refusal = actions.Remove(playlist.Designs[1]);

        Assert.AreEqual("Cannot remove a theme that is set as a default", refusal);
        Assert.AreEqual(2, playlist.Designs.Count);
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task RemovingTheLastTheme_IsRefused_AndRecordsNothing() => Run((playlist, actions) =>
    {
        playlist.Designs.RemoveAt(1);
        playlist.UndoStack.Clear();

        var refusal = actions.Remove(playlist.Designs[0]);

        Assert.AreEqual("Must have at least one slide theme", refusal);
        Assert.AreEqual(1, playlist.Designs.Count);
        Assert.IsFalse(playlist.UndoStack.CanUndo);
    });

    [TestMethod]
    public Task DesignerRecorder_DoesNotAlsoRecord() => Run((playlist, actions) =>
    {
        var designer = new UndoStack();
        using var recorder = new ThemeEditRecorder(designer, playlist.Designs);

        void StepAndBack()
        {
            Assert.IsFalse(designer.CanUndo);
            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsFalse(designer.CanUndo);
            Assert.IsTrue(playlist.UndoStack.Redo());
            Assert.IsFalse(designer.CanUndo);
        }

        var added = actions.Add(SlideThemeType.General);
        StepAndBack();
        actions.MoveTo(playlist.Designs[1], SlideThemeType.ScriptureTheme);
        StepAndBack();
        Assert.IsNull(actions.Remove(playlist.Designs.Single(t => t.Id == added.Id)));
        StepAndBack();

        // a direct edit afterwards is still the designer's, compared with the theme as it is now
        playlist.Designs[1].FontSize = 55;
        Assert.AreEqual("Undo Change Font", designer.UndoMenuText);
        designer.Undo();
        Assert.IsFalse(designer.CanUndo);
        Assert.AreEqual(90, playlist.Designs[1].FontSize);
        Assert.AreEqual(SlideThemeType.ScriptureTheme, playlist.Designs[1].Type);
    });
}

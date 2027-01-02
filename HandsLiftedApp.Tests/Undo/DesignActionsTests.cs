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

    // ---------------- the designer window's history alongside ----------------

    private static Task RunWithDesigner(Action<PlaylistInstance, DesignActions, UndoStack> body) =>
        Run((playlist, actions) =>
        {
            var designer = new UndoStack();
            using var recorder = new ThemeEditRecorder(designer, playlist.Designs);
            body(playlist, actions, designer);
        });

    // an earlier gallery step, which must survive whatever the later one runs into
    private static void EarlierStep(DesignActions actions, PlaylistInstance playlist) =>
        actions.SetDefault(playlist.Designs[0], DefaultThemeKind.Scripture);

    private static BaseSlideTheme? Find(PlaylistInstance playlist, Guid id) =>
        playlist.Designs.FirstOrDefault(t => t.Id == id);

    [TestMethod]
    public Task UndoingAGalleryAdd_OfADesignDeletedInTheDesigner_DoesNothing() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            EarlierStep(actions, playlist);
            var id = actions.Add(SlideThemeType.General).Id;
            playlist.Designs.Remove(Find(playlist, id)!);

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(playlist.UndoStack.Redo());
            Assert.IsNull(Find(playlist, id), "deleted in the designer: redo does not bring it back");
            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(playlist.UndoStack.Undo(), "the earlier step is still there");

            // the designer can still take its delete back
            Assert.IsTrue(designer.Undo());
            Assert.IsNotNull(Find(playlist, id));
        });

    [TestMethod]
    public Task UndoingAGalleryMove_OfADesignDeletedInTheDesigner_DoesNothing() =>
        RunWithDesigner((playlist, actions, _) =>
        {
            EarlierStep(actions, playlist);
            var theme = playlist.Designs[1];
            actions.MoveTo(theme, SlideThemeType.ScriptureTheme);
            playlist.Designs.Remove(theme);

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(playlist.UndoStack.Redo());
            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(playlist.UndoStack.CanUndo);
            Assert.AreEqual(1, playlist.Designs.Count);
        });

    [TestMethod]
    public Task UndoingADesignerEdit_OfADesignRemovedInTheGallery_DoesNothing() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            playlist.Designs[0].FontSize = 10;
            var theme = playlist.Designs[1];
            theme.FontSize = 55;
            Assert.IsNull(actions.Remove(theme));

            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(designer.Redo());
            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(designer.Undo(), "the earlier step is still there");
            Assert.AreEqual(100, playlist.Designs[0].FontSize);

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.AreEqual(55, playlist.Designs[1].FontSize);
        });

    [TestMethod]
    public Task UndoingDesignerSteps_OfAGalleryAddSinceUndone_DoesNothing() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            playlist.Designs[0].FontSize = 10;
            var added = actions.Add(SlideThemeType.General);
            added.FontSize = 55;
            Assert.IsTrue(playlist.UndoStack.Undo());

            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(designer.Undo());
            Assert.AreEqual(100, playlist.Designs[0].FontSize);
        });

    [TestMethod]
    public Task UndoingADesignerAdd_OfADesignRemovedInTheGallery_DoesNothing() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            var added = new BaseSlideTheme();
            playlist.Designs.Add(added);
            Assert.IsNull(actions.Remove(added));

            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(designer.Redo());
            Assert.IsNull(Find(playlist, added.Id));

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.AreEqual(1, playlist.Designs.Count(t => t.Id == added.Id));
        });

    [TestMethod]
    public Task UndoingADesignerDelete_OfADesignAlreadyRestoredByTheGallery_DoesNotAddItTwice() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            var id = actions.Add(SlideThemeType.General).Id;
            playlist.Designs.Remove(Find(playlist, id)!);
            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(designer.Redo());
            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(designer.Undo());
            Assert.IsTrue(playlist.UndoStack.Redo());

            Assert.AreEqual(1, playlist.Designs.Count(t => t.Id == id));
        });

    [TestMethod]
    public Task UndoingADesignerEdit_LeavesALaterGalleryMove() =>
        RunWithDesigner((playlist, actions, designer) =>
        {
            var theme = playlist.Designs[1];
            theme.FontSize = 55;
            actions.MoveTo(theme, SlideThemeType.ScriptureTheme);

            Assert.IsTrue(designer.Undo());
            Assert.AreEqual(90, theme.FontSize);
            Assert.AreEqual(SlideThemeType.ScriptureTheme, theme.Type);
            Assert.IsTrue(designer.Redo());
            Assert.AreEqual(55, theme.FontSize);
            Assert.AreEqual(SlideThemeType.ScriptureTheme, theme.Type);
        });

    [TestMethod]
    public Task UndoingAGalleryAdd_OfADesignSinceMadeADefault_LeavesIt() =>
        RunWithDesigner((playlist, actions, _) =>
        {
            EarlierStep(actions, playlist);
            var id = actions.Add(SlideThemeType.SongTheme).Id;
            Globals.Instance.AppPreferences.DefaultSongThemeId = id; // as the designer window would

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsNotNull(Find(playlist, id));
            Assert.IsTrue(playlist.UndoStack.Redo());
            Assert.AreEqual(1, playlist.Designs.Count(t => t.Id == id));

            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.IsTrue(playlist.UndoStack.Undo(), "the earlier step is still there");
        });

    [TestMethod]
    public Task RedoingAGalleryRemove_OfADesignSinceMadeADefault_LeavesIt() =>
        RunWithDesigner((playlist, actions, _) =>
        {
            var id = playlist.Designs[1].Id;
            actions.Remove(playlist.Designs[1]);
            playlist.UndoStack.Undo();
            Globals.Instance.AppPreferences.DefaultSongThemeId = id;

            Assert.IsTrue(playlist.UndoStack.Redo());
            Assert.IsTrue(playlist.UndoStack.Undo());
            Assert.AreEqual(1, playlist.Designs.Count(t => t.Id == id));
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

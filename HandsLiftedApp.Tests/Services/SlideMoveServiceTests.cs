using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Tests.Services;

[TestClass]
public class SlideMoveServiceTests
{
    [TestInitialize]
    public void Setup()
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        SlideMarks.Instance.Clear();
    }

    [TestCleanup]
    public void Teardown() => SlideMarks.Instance.Clear();

    private static MediaGroupItem.MediaItem Media(string path) => new() { SourceMediaFilePath = path };

    private static MediaGroupItemInstance Group(PlaylistInstance p, params string[] paths)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        foreach (var path in paths) g.Items.Add(Media(path));
        p.Items.Add(g);
        p.UndoStack.Clear();
        return g;
    }

    private static string Paths(MediaGroupItem g) =>
        string.Join(",", g.Items.Select(i => i is MediaGroupItem.MediaItem m ? m.SourceMediaFilePath : "<slide>"));

    // n CustomSlide-backed items: real Slides with stable identity
    private static MediaGroupItemInstance SlideGroup(PlaylistInstance p, int n)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        for (var i = 0; i < n; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    private static MoveSlideCommand Cmd(Item from, int[] indices, Item to, int gap) => new()
    {
        SourceItemUUID = from.UUID,
        SourceSlideIndex = indices.Min(),
        SourceSlideIndices = indices,
        DestItemUUID = to.UUID,
        DestSlideIndex = gap,
    };

    // ---------------- same group ----------------

    [TestMethod]
    [DataRow(new[] { 0 }, 3, "B,C,A,D")]
    [DataRow(new[] { 3 }, 1, "A,D,B,C")]
    [DataRow(new[] { 1, 2 }, 4, "A,D,B,C")]
    [DataRow(new[] { 0, 2 }, 1, "A,C,B,D")]
    public Task SameGroup_MovesToGap(int[] indices, int gap, string expected) => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B", "C", "D");

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g, indices, g, gap)));

        Assert.AreEqual(expected, Paths(g));
        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C,D", Paths(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public Task Execute_DropInsideOrAdjacentToMarkedRun_ReturnsFalse_NoUndoStep_MarksKept(int gap) =>
        DispatcherTestThread.Run(() =>
        {
            var p = new PlaylistInstance();
            var g = SlideGroup(p, 4);
            SlideMarks.Instance.Click(g.Slides[1], g, MarkModifier.Ctrl);
            SlideMarks.Instance.Click(g.Slides[2], g, MarkModifier.Ctrl);
            Assert.AreEqual(2, SlideMarks.Instance.Count);

            Assert.IsFalse(SlideMoveService.Execute(p, Cmd(g, new[] { 1, 2 }, g, gap)));

            Assert.IsFalse(p.UndoStack.CanUndo);
            Assert.AreEqual(2, SlideMarks.Instance.Count);
            return Task.CompletedTask;
        });

    // ---------------- cross group ----------------

    [TestMethod]
    public Task CrossGroup_MovesBlock_OneUndoRestoresBoth_RedoRepeats() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = Group(p, "A", "B", "C", "D");
        var g2 = Group(p, "X", "Y");

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g1, new[] { 1, 2 }, g2, 1)));
        Assert.AreEqual("A,D", Paths(g1));
        Assert.AreEqual("X,B,C,Y", Paths(g2));

        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C,D", Paths(g1));
        Assert.AreEqual("X,Y", Paths(g2));
        Assert.IsFalse(p.UndoStack.CanUndo);

        p.UndoStack.Redo();
        Assert.AreEqual("A,D", Paths(g1));
        Assert.AreEqual("X,B,C,Y", Paths(g2));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CrossGroup_MovingTheActiveSlide_SelectsDestinationAtGapPlusRank() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = SlideGroup(p, 4);
        var g2 = SlideGroup(p, 2);
        p.SelectedItemIndex = 0;
        g1.SelectedSlideIndex = 2; // rank 1 within [1,2]
        g2.SelectedSlideIndex = 0;

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g1, new[] { 1, 2 }, g2, 1)));

        Assert.AreSame(g2, p.SelectedItem);
        Assert.AreEqual(1 + 1, g2.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(new[] { 1, 2 }, 2, 1)] // stale source index past the end: would flash blank
    [DataRow(new[] { 1 }, 1, 0)] // stale source index now on the next slide: would flash that slide
    public Task CrossGroup_MovingTheActiveSlide_NeverEmitsAnotherActiveSlide(int[] indices, int active, int gap) =>
        DispatcherTestThread.Run(() =>
        {
            var p = new PlaylistInstance();
            var g1 = SlideGroup(p, 4);
            var g2 = SlideGroup(p, 2);
            p.SelectedItemIndex = 0;
            g1.SelectedSlideIndex = active;
            g2.SelectedSlideIndex = 0;
            Dispatcher.UIThread.RunJobs();
            var live = g1.Slides[active];
            Assert.AreSame(live, p.ActiveSlide, "precondition");

            var emitted = new List<Slide?>();
            using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

            Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g1, indices, g2, gap)));
            Dispatcher.UIThread.RunJobs();

            // the projector must stay on the live slide (now in g2): no blank or other slide in between
            Assert.IsTrue(emitted.All(s => ReferenceEquals(s, live)),
                "emitted: " + string.Join(", ", emitted.Select(s => s?.GetType().Name ?? "null")));
            Assert.AreSame(live, p.ActiveSlide);
            Assert.AreEqual(-1, g1.SelectedSlideIndex);
            Assert.AreEqual(gap + Array.IndexOf(indices, active), g2.SelectedSlideIndex);
            Assert.AreSame(g2, p.SelectedItem);
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task CrossGroup_ActiveSlideNotMoved_BothGroupsKeepTheirActiveSlide() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = SlideGroup(p, 4);
        var g2 = SlideGroup(p, 2);
        p.SelectedItemIndex = 0;
        g1.SelectedSlideIndex = 3;
        g2.SelectedSlideIndex = 1;
        var active1 = g1.Slides[3];
        var active2 = g2.Slides[1];

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g1, new[] { 0, 1 }, g2, 0)));

        Assert.AreSame(g1, p.SelectedItem);
        Assert.AreSame(active1, g1.Slides[g1.SelectedSlideIndex]);
        Assert.AreSame(active2, g2.Slides[g2.SelectedSlideIndex]);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SameGroup_ActiveSlideKeptByReference() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        p.SelectedItemIndex = 0;
        g.SelectedSlideIndex = 3;
        var active = g.Slides[3];

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g, new[] { 0, 1 }, g, 4)));

        Assert.AreSame(active, g.Slides[g.SelectedSlideIndex]);
        return Task.CompletedTask;
    });

    // ---------------- invalid ----------------

    [TestMethod]
    public Task Invalid_SourceOrDestNotAMediaGroup_ReturnsFalse() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B");
        var other = new BlankItem(); // not a MediaGroupItem
        p.Items.Add(other);
        p.UndoStack.Clear();

        Assert.IsFalse(SlideMoveService.Execute(p, Cmd(g, new[] { 0 }, other, 0)));
        Assert.IsFalse(SlideMoveService.Execute(p, Cmd(other, new[] { 0 }, g, 0)));
        Assert.IsFalse(SlideMoveService.Execute(p, new MoveSlideCommand
        {
            SourceItemUUID = Guid.NewGuid(), SourceSlideIndices = new[] { 0 }, DestItemUUID = g.UUID, DestSlideIndex = 0
        }));
        Assert.AreEqual("A,B", Paths(g));
        Assert.IsFalse(p.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Invalid_IndexOutOfRange_ReturnsFalse_NothingChanges() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = Group(p, "A", "B");
        var g2 = Group(p, "X");

        Assert.IsFalse(SlideMoveService.Execute(p, Cmd(g1, new[] { 5 }, g2, 0)));
        Assert.IsFalse(SlideMoveService.Execute(p, Cmd(g1, new[] { 0, 5 }, g1, 0)));
        Assert.IsFalse(SlideMoveService.Execute(p, Cmd(g1, new[] { -1 }, g2, 0)));

        Assert.AreEqual("A,B", Paths(g1));
        Assert.AreEqual("X", Paths(g2));
        Assert.IsFalse(p.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task LegacySingleIndexCommand_StillWorks() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B", "C");

        Assert.IsTrue(SlideMoveService.Execute(p, new MoveSlideCommand
        {
            SourceItemUUID = g.UUID, SourceSlideIndex = 0, DestItemUUID = g.UUID, DestSlideIndex = 3
        }));

        Assert.AreEqual("B,C,A", Paths(g));
        return Task.CompletedTask;
    });

    // ---------------- marks ----------------

    [TestMethod]
    public Task Marks_AreClearedAfterASuccessfulMove() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = SlideGroup(p, 4);
        var g2 = SlideGroup(p, 2);
        SlideMarks.Instance.Click(g1.Slides[0], g1, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(g1.Slides[1], g1, MarkModifier.Ctrl);
        Assert.AreEqual(2, SlideMarks.Instance.Count);

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(g1, new[] { 0, 1 }, g2, 2)));

        Assert.AreEqual(0, SlideMarks.Instance.Count);
        return Task.CompletedTask;
    });
}

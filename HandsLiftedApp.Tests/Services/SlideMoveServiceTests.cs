using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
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

    // ---------------- extract into a new group ----------------

    private static MoveSlideCommand Extract(Item from, int[] indices, int at) => new()
    {
        SourceItemUUID = from.UUID,
        SourceSlideIndex = indices.Min(),
        SourceSlideIndices = indices,
        DestItemInsertIndex = at,
    };

    private static string Layout(PlaylistInstance p) =>
        string.Join(" | ", p.Items.Select(i => $"{i.Title}:{Paths((MediaGroupItem)i)}"));

    [TestMethod]
    public Task Extract_MakesNewGroupAtIndex_OneUndoStep() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B", "C");

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 1 }, 1)));
        Assert.AreEqual("G:A,C | B:B", Layout(p));
        var newId = p.Items[1].UUID;

        p.UndoStack.Undo();
        Assert.AreEqual("G:A,B,C", Layout(p));
        Assert.IsFalse(p.UndoStack.CanUndo);

        p.UndoStack.Redo();
        Assert.AreEqual("G:A,C | B:B", Layout(p));
        Assert.AreEqual(newId, p.Items[1].UUID);
        Assert.AreEqual(1, ((MediaGroupItemInstance)p.Items[1]).Slides.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_AboveSource() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B", "C");

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 1 }, 0)));

        Assert.AreEqual("B:B | G:A,C", Layout(p));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_Several_KeepsOrder_DefaultTitle() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B", "C");
        g.GenerateSlides();
        SlideMarks.Instance.Click(g.Slides[0], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(g.Slides[2], g, MarkModifier.Ctrl);
        Assert.AreEqual(2, SlideMarks.Instance.Count);

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0, 2 }, 1)));

        Assert.AreEqual("G:B | New media group:A,C", Layout(p));
        Assert.AreEqual(0, SlideMarks.Instance.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_SingleMedia_TitleIsFileName() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, @"C:\media\photo.png", "B");

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0 }, 1)));

        Assert.AreEqual("photo.png", p.Items[1].Title);
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(0)] // above the source
    [DataRow(1)] // below it
    public Task Extract_OnlySlide_RemovesSource_OneUndoStep(int at) => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A");

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0 }, at)));
        Assert.AreEqual("A:A", Layout(p));

        p.UndoStack.Undo();
        Assert.AreEqual("G:A", Layout(p));
        Assert.IsFalse(p.UndoStack.CanUndo);

        p.UndoStack.Redo();
        Assert.AreEqual("A:A", Layout(p));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_OnlyLiveSlide_StaysLiveThroughUndoAndRedo() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 1);
        var id = g.UUID;
        MakeLive(p, g, 0);

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0 }, 1)));
        Dispatcher.UIThread.RunJobs();
        AssertLiveOnFirstSlide(p, expectSource: false, id);

        p.UndoStack.Undo();
        Dispatcher.UIThread.RunJobs();
        AssertLiveOnFirstSlide(p, expectSource: true, id);

        p.UndoStack.Redo();
        Dispatcher.UIThread.RunJobs();
        AssertLiveOnFirstSlide(p, expectSource: false, id);
        return Task.CompletedTask;
    });

    private static void AssertLiveOnFirstSlide(PlaylistInstance p, bool expectSource, Guid sourceId)
    {
        Assert.AreEqual(1, p.Items.Count);
        var live = (MediaGroupItemInstance)p.SelectedItem!;
        Assert.AreEqual(expectSource, live.UUID == sourceId);
        Assert.AreEqual(0, live.SelectedSlideIndex);
    }

    [TestMethod]
    public Task BetweenGroups_LastSlide_RemovesSource_OneUndoStep() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var source = Group(p, "A");
        var dest = Group(p, "B");

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(source, new[] { 0 }, dest, 1)));
        Assert.AreEqual("G:B,A", Layout(p));

        p.UndoStack.Undo();
        Assert.AreEqual("G:A | G:B", Layout(p));
        Assert.IsFalse(p.UndoStack.CanUndo);

        p.UndoStack.Redo();
        Assert.AreEqual("G:B,A", Layout(p));
        return Task.CompletedTask;
    });

    // an import started on the restored (still empty) deck would add its pages a second time
    [TestMethod]
    public Task Extract_OnlyPdfPage_UndoRestoresDeckWithoutImporting() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var deck = Deck(p, "A");
        var imports = 0;
        var previous = PlaylistItemSnapshot.StartImport;
        PlaylistItemSnapshot.StartImport = _ => imports++;
        try
        {
            Assert.IsTrue(SlideMoveService.Execute(p, Extract(deck, new[] { 0 }, 1)));
            p.UndoStack.Undo();

            Assert.AreEqual("Deck:A", Layout(p));
            Assert.IsInstanceOfType<PDFSlidesGroupItemInstance>(p.Items[0]);
            Assert.AreEqual(0, imports);
        }
        finally
        {
            PlaylistItemSnapshot.StartImport = previous;
        }

        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(0)] // above the source: its index shifts
    [DataRow(1)]
    public Task Extract_LiveSlide_StaysLive(int at) => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        p.SelectedItemIndex = 0;
        g.SelectedSlideIndex = 1;
        Dispatcher.UIThread.RunJobs();
        var live = g.Slides[1];
        Assert.AreSame(live, p.ActiveSlide, "precondition");

        var emitted = new List<Slide?>();
        using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 1 }, at)));
        Dispatcher.UIThread.RunJobs();

        var created = (MediaGroupItemInstance)p.Items[at];
        Assert.AreSame(created, p.SelectedItem);
        Assert.AreSame(live, created.Slides[created.SelectedSlideIndex]);
        Assert.IsTrue(emitted.All(s => ReferenceEquals(s, live)),
            "emitted: " + string.Join(", ", emitted.Select(s => s?.GetType().Name ?? "null")));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_AboveSelectedItem_SelectionUnchanged() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 2);
        var other = SlideGroup(p, 2);
        p.SelectedItemIndex = 1;
        other.SelectedSlideIndex = 1;

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0 }, 0)));

        Assert.AreSame(other, p.SelectedItem);
        Assert.AreEqual(1, other.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(99, 1)]
    [DataRow(-5, 0)]
    public Task Extract_IndexOutOfPlaylist_IsClamped(int at, int expected) => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B");

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 0 }, at)));

        Assert.AreEqual("A", p.Items[expected].Title);
        Assert.AreEqual(2, p.Items.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Extract_InvalidSource_ReturnsFalse_NothingAdded() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = Group(p, "A", "B");
        var block = new SlideBlockItemInstance(p) { SlideBlockId = Guid.NewGuid() };
        p.Items.Add(block);
        p.UndoStack.Clear();

        Assert.IsFalse(SlideMoveService.CanExtract(p, Guid.NewGuid()));
        Assert.IsFalse(SlideMoveService.CanExtract(p, block.UUID));
        Assert.IsTrue(SlideMoveService.CanExtract(p, g.UUID));

        Assert.IsFalse(SlideMoveService.Execute(p, new MoveSlideCommand
        {
            SourceItemUUID = Guid.NewGuid(), SourceSlideIndices = new[] { 0 }, DestItemInsertIndex = 0
        }));
        Assert.IsFalse(SlideMoveService.Execute(p, Extract(g, new[] { 5 }, 0)));
        Assert.IsFalse(SlideMoveService.Execute(p, Extract(block, new[] { 0 }, 0)));

        Assert.AreEqual(2, p.Items.Count);
        Assert.AreEqual("A,B", Paths(g));
        Assert.IsFalse(p.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    // ---------------- the live slide through move, undo and redo ----------------

    private static PDFSlidesGroupItemInstance Deck(PlaylistInstance p, params string[] pages)
    {
        var g = new PDFSlidesGroupItemInstance(p) { Title = "Deck" };
        foreach (var page in pages) g.Items.Add(Media(page));
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    private static void MakeLive(PlaylistInstance p, IItemInstance item, int slide)
    {
        p.SelectedItemIndex = p.Items.IndexOf((Item)item);
        item.SelectedSlideIndex = slide;
        Dispatcher.UIThread.RunJobs();
    }

    private static void AssertNeverBlank(List<Slide?> emitted) =>
        Assert.IsTrue(emitted.All(s => s is not null and not BlankSlide),
            "emitted: " + string.Join(", ", emitted.Select(s => s?.GetType().Name ?? "null")));

    /// <summary>The deck's page <paramref name="page"/> is what is selected and on the projector.</summary>
    private static void AssertLivePage(PlaylistInstance p, PDFSlidesGroupItemInstance deck, int page)
    {
        Dispatcher.UIThread.RunJobs();
        Assert.AreSame(deck, p.SelectedItem);
        Assert.AreEqual(page, deck.SelectedSlideIndex);
        Assert.AreSame(deck.Slides[page], p.ActiveSlide);
    }

    [TestMethod]
    [DataRow(2, 0, 1)] // live last page, one above it leaves: the old index is past the end
    [DataRow(1, 0, 0)]
    [DataRow(0, 2, 0)]
    public Task LiveDeck_OtherPageDraggedOut_StaysLive(int live, int dragged, int liveAfter) =>
        DispatcherTestThread.Run(() =>
        {
            var p = new PlaylistInstance();
            var deck = Deck(p, "A.png", "B.png", "C.png");
            var other = Group(p, "X");
            MakeLive(p, deck, live);

            var emitted = new List<Slide?>();
            using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

            Assert.IsTrue(SlideMoveService.Execute(p, Cmd(deck, new[] { dragged }, other, 0)));
            AssertLivePage(p, deck, liveAfter);
            p.UndoStack.Undo();
            AssertLivePage(p, deck, live);
            p.UndoStack.Redo();
            AssertLivePage(p, deck, liveAfter);
            AssertNeverBlank(emitted);
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task LiveDeck_ReceivingASlide_StaysOnItsPage() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var deck = Deck(p, "A.png", "B.png");
        var other = Group(p, "X.png");
        MakeLive(p, deck, 1);

        var emitted = new List<Slide?>();
        using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(other, new[] { 0 }, deck, 0)));
        AssertLivePage(p, deck, 2);
        p.UndoStack.Undo();
        AssertLivePage(p, deck, 1);
        AssertNeverBlank(emitted);
        return Task.CompletedTask;
    });

    [TestMethod]
    [DataRow(0)] // new group above the source
    [DataRow(1)]
    [DataRow(null)] // into an existing group instead
    public Task LiveSlideMoved_UndoAndRedo_FollowIt(int? newGroupAt) => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        var other = SlideGroup(p, 2);
        MakeLive(p, g, 1);
        var live = g.Slides[1];

        var emitted = new List<Slide?>();
        using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

        Assert.IsTrue(SlideMoveService.Execute(p,
            newGroupAt is { } at ? Extract(g, new[] { 1 }, at) : Cmd(g, new[] { 1 }, other, 1)));

        void AssertLiveIn(bool source)
        {
            Dispatcher.UIThread.RunJobs();
            var group = source ? g : (MediaGroupItemInstance)p.Items[newGroupAt ?? 1];
            Assert.AreSame(group, p.SelectedItem);
            Assert.AreSame(live, group.Slides[group.SelectedSlideIndex]);
            Assert.AreSame(live, p.ActiveSlide);
        }

        AssertLiveIn(source: false);
        p.UndoStack.Undo();
        AssertLiveIn(source: true);
        p.UndoStack.Redo();
        AssertLiveIn(source: false);
        p.UndoStack.Undo();
        AssertLiveIn(source: true);
        Assert.IsTrue(emitted.All(s => ReferenceEquals(s, live)),
            "emitted: " + string.Join(", ", emitted.Select(s => s?.GetType().Name ?? "null")));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SlideMadeLiveAfterTheMove_UndoFollowsItBack() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        var moved = g.Slides[2];
        Assert.IsTrue(SlideMoveService.Execute(p, Extract(g, new[] { 2 }, 1)));
        MakeLive(p, (MediaGroupItemInstance)p.Items[1], 0);

        var emitted = new List<Slide?>();
        using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));
        p.UndoStack.Undo();
        Dispatcher.UIThread.RunJobs();

        Assert.AreSame(g, p.SelectedItem);
        Assert.AreSame(moved, p.ActiveSlide);
        AssertNeverBlank(emitted);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task LiveDeckPage_Extracted_UndoAndRedo_NeverBlankOrStale() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var deck = Deck(p, "A.png", "B.png", "C.png");
        MakeLive(p, deck, 1);

        var emitted = new List<Slide?>();
        using var _ = p.WhenAnyValue(x => x.ActiveSlide).Subscribe(s => emitted.Add(s));

        Assert.IsTrue(SlideMoveService.Execute(p, Extract(deck, new[] { 1 }, 0)));

        void AssertExtracted()
        {
            Dispatcher.UIThread.RunJobs();
            var created = (MediaGroupItemInstance)p.Items[0];
            Assert.AreSame(created, p.SelectedItem);
            Assert.AreEqual(0, created.SelectedSlideIndex);
            Assert.AreSame(created.Slides[0], p.ActiveSlide);
        }

        AssertExtracted();
        p.UndoStack.Undo();
        AssertLivePage(p, deck, 1);
        p.UndoStack.Redo();
        AssertExtracted();
        AssertNeverBlank(emitted);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HoldLeftBySync_DoesNotResurface_WhenTheLiveSlideIsFollowed() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var deck = Deck(p, "A.png", "B.png");
        var other = Deck(p, "X.png");
        MakeLive(p, deck, 1);
        deck.HeldSlide = deck.Slides[1]; // as a Sync leaves the live item
        other.HeldSlide = new BlankSlide(); // a leftover on the group about to be selected
        Dispatcher.UIThread.RunJobs();

        Assert.IsTrue(SlideMoveService.Execute(p, Cmd(deck, new[] { 1 }, other, 1)));
        Dispatcher.UIThread.RunJobs();
        Assert.IsNull(deck.HeldSlide, "the group left behind");
        Assert.IsNull(other.HeldSlide, "the group selected");
        AssertLivePage(p, other, 1);

        other.HeldSlide = other.Slides[1];
        p.UndoStack.Undo();
        Assert.IsNull(deck.HeldSlide);
        Assert.IsNull(other.HeldSlide);
        AssertLivePage(p, deck, 1);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task FailedDeckEdit_DoesNotLeaveTheLiveSlideHeld() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var deck = Deck(p, "A.png", "B.png");
        MakeLive(p, deck, 1);
        deck.Items.CollectionChanged += (_, _) => throw new InvalidOperationException("boom");

        Assert.ThrowsExactly<InvalidOperationException>(() => GroupSlideEdits.RemoveAt(deck, 0));

        Assert.IsNull(deck.HeldSlide);
        return Task.CompletedTask;
    });
}

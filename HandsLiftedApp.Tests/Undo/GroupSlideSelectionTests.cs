using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

/// <summary>
/// PDF / PowerPoint / Google Slides / online-video groups build NEW slide objects on every GenerateSlides(), so the
/// selected slide can't be found again by reference after an edit. The live slide must still stay the same page.
/// </summary>
[TestClass]
public class GroupSlideSelectionTests
{
    [TestInitialize]
    public void Setup() => Globals.Instance.AppPreferences = new AppPreferencesViewModel();

    private static MediaGroupItem.MediaItem Media(string path) => new() { SourceMediaFilePath = path };

    private static PDFSlidesGroupItemInstance Pdf(PlaylistInstance p, int liveIndex, params string[] paths)
    {
        var pdf = new PDFSlidesGroupItemInstance(p);
        p.Items.Add(pdf);
        foreach (var path in paths) pdf.Items.Add(Media(path));
        pdf.GenerateSlides();
        pdf.SelectedSlideIndex = liveIndex;
        p.UndoStack.Clear();
        return pdf;
    }

    private static string Live(PDFSlidesGroupItemInstance pdf) =>
        ((MediaGroupItem.MediaItem)pdf.Items[pdf.SelectedSlideIndex]).SourceMediaFilePath!;

    private static string[] Six => new[] { "A.png", "B.png", "C.png", "D.png", "E.png", "F.png" };

    [TestMethod]
    public Task MoveBlockFromBeforeLivePageToAfterIt_LivePageStaysTheSame() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3, Six); // D is live

        Assert.IsTrue(GroupSlideEdits.MoveRange(pdf, new[] { 0, 1 }, 6)); // C D E F A B
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(3, pdf.SelectedSlideIndex);

        p.UndoStack.Redo();
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task MoveBlockFromAfterLivePageToBeforeIt_LivePageStaysTheSame() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 1, Six); // B is live

        Assert.IsTrue(GroupSlideEdits.MoveRange(pdf, new[] { 4, 5 }, 0)); // E F A B C D
        Assert.AreEqual("B.png", Live(pdf));
        Assert.AreEqual(3, pdf.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual("B.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);

        p.UndoStack.Redo();
        Assert.AreEqual("B.png", Live(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SingleMovePastTheLivePage_LivePageStaysTheSame() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 2, Six); // C is live

        GroupSlideEdits.Move(pdf, 0, 5); // B C D E F A
        Assert.AreEqual("C.png", Live(pdf));

        GroupSlideEdits.Move(pdf, 5, 0); // A B C D E F
        Assert.AreEqual("C.png", Live(pdf));

        p.UndoStack.Undo();
        Assert.AreEqual("C.png", Live(pdf));
        p.UndoStack.Undo();
        Assert.AreEqual("C.png", Live(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DeleteSlidesBeforeTheLivePage_LivePageStaysTheSame_AndUndoRedoToo() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3, Six); // D is live

        GroupSlideEdits.RemoveRange(pdf, new[] { 0, 1 }); // C D E F
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(3, pdf.SelectedSlideIndex);

        p.UndoStack.Redo();
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DeleteOneSlideBeforeTheLivePage_LivePageStaysTheSame() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 4, Six); // E is live

        GroupSlideEdits.RemoveAt(pdf, 1);
        Assert.AreEqual("E.png", Live(pdf));

        p.UndoStack.Undo();
        Assert.AreEqual("E.png", Live(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task InsertSlidesBeforeTheLivePage_LivePageStaysTheSame() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 1, "A.png", "B.png", "C.png"); // B is live

        GroupSlideEdits.InsertRange(pdf, 0, new MediaGroupItem.GroupItem[] { Media("X.png"), Media("Y.png") });
        Assert.AreEqual("B.png", Live(pdf));
        Assert.AreEqual(3, pdf.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual("B.png", Live(pdf));
        return Task.CompletedTask;
    });

    // ---------------- removing the live slide never makes a hidden slide live ----------------

    private static void HideAt(MediaGroupItem g, params int[] indices)
    {
        GroupSlideEdits.SetHidden(g, indices, true);
        PlaylistOf(g).UndoStack.Clear();
    }

    private static PlaylistInstance PlaylistOf(MediaGroupItem g) => GroupSlideEdits.PlaylistOf(g)!;

    private static string LiveOf(MediaGroupItem g) =>
        ((MediaGroupItem.MediaItem)g.Items[((Core.Models.RuntimeData.IItemInstance)g).SelectedSlideIndex]).SourceMediaFilePath!;

    private static MediaGroupItemInstance HandMade(PlaylistInstance p, int liveIndex, params string[] paths)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        p.Items.Add(g);
        foreach (var path in paths) g.Items.Add(Media(path));
        g.GenerateSlides();
        g.SelectedSlideIndex = liveIndex;
        p.UndoStack.Clear();
        return g;
    }

    [TestMethod]
    public Task DeletingTheLivePage_WhenTheNextIsHidden_SelectsTheNextVisible_AndUndoBringsItBack() =>
        DispatcherTestThread.Run(() =>
        {
            var p = new PlaylistInstance();
            var pdf = Pdf(p, 3, Six); // D is live
            HideAt(pdf, 4); // E

            GroupSlideEdits.RemoveRange(pdf, new[] { 3 }); // A B C E(h) F
            Assert.AreEqual("F.png", Live(pdf));

            p.UndoStack.Undo();
            Assert.AreEqual("D.png", Live(pdf));
            Assert.AreEqual(3, pdf.SelectedSlideIndex);

            p.UndoStack.Redo();
            Assert.AreEqual("F.png", Live(pdf));
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task DeletingTheLivePage_WhenNoLaterSlideIsVisible_SelectsThePreviousVisible() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3, Six); // D is live
        HideAt(pdf, 2, 4, 5); // C, E, F

        GroupSlideEdits.RemoveAt(pdf, 3); // A B C(h) E(h) F(h)
        Assert.AreEqual("B.png", Live(pdf));

        p.UndoStack.Undo();
        Assert.AreEqual("D.png", Live(pdf));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DeletingTheLivePage_WhenEverythingLeftIsHidden_ClearsTheSelection() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 1, "A.png", "B.png", "C.png"); // B is live
        HideAt(pdf, 0, 2);

        GroupSlideEdits.RemoveRange(pdf, new[] { 1 }); // A(h) C(h)
        Assert.AreEqual(-1, pdf.SelectedSlideIndex);

        p.UndoStack.Undo();
        Assert.AreEqual("B.png", Live(pdf));
        Assert.AreEqual(1, pdf.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task DeletingTheLivePage_InAHandMadeGroup_SkipsHiddenSlides() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = HandMade(p, 1, "A.png", "B.png", "C.png", "D.png"); // B is live
        HideAt(g, 2);

        GroupSlideEdits.RemoveAt(g, 1); // A C(h) D
        Assert.AreEqual("D.png", LiveOf(g));

        p.UndoStack.Undo();
        Assert.AreEqual("B.png", LiveOf(g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HidingTheLiveSlide_ThenDeletingAnother_KeepsTheLiveSlide() => DispatcherTestThread.Run(() =>
    {
        // the live slide itself may be hidden: only a slide that slides INTO the live index is skipped
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3, Six); // D is live
        HideAt(pdf, 3);

        GroupSlideEdits.RemoveAt(pdf, 0);
        Assert.AreEqual("D.png", Live(pdf));
        Assert.AreEqual(2, pdf.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Split_LiveSlideInTheTail_LandsOnAVisibleSlideOfTheKeptPart() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = HandMade(p, 3, "A.png", "B.png", "C.png", "D.png", "E.png"); // D is live
        HideAt(g, 1, 2); // B, C

        p.UndoStack.Execute(new SplitMediaGroupAction(p, g, 3)); // keeps A B(h) C(h)
        Assert.AreEqual("A.png", LiveOf(g));

        var pdf = Pdf(p, 2, "1.png", "2.png", "3.png"); // 3 is live
        HideAt(pdf, 0, 1);
        p.UndoStack.Execute(new SplitMediaGroupAction(p, pdf, 2)); // keeps 1(h) 2(h)
        Assert.AreEqual(-1, pdf.SelectedSlideIndex);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task MovingTheLiveSlideToAnotherGroup_NeverLeavesAHiddenSlideSelectedInTheSource() =>
        DispatcherTestThread.Run(() =>
        {
            var p = new PlaylistInstance();
            var source = HandMade(p, 1, "A.png", "B.png", "C.png"); // B is live
            var dest = HandMade(p, -1, "X.png");
            HideAt(source, 2);
            p.SelectedItemIndex = 0;

            Assert.IsTrue(SlideMoveService.Execute(p, new MoveSlideCommand
            {
                SourceItemUUID = source.UUID, SourceSlideIndex = 1, DestItemUUID = dest.UUID, DestSlideIndex = 1,
            }));

            var index = source.SelectedSlideIndex;
            Assert.IsTrue(index < 0 || !source.Slides[index].IsHidden, $"source selection {index} is a hidden slide");
            Assert.AreEqual("B.png", LiveOf(dest));
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task DeletingTheLivePageItself_KeepsTheOldIndex_AndUndoBringsItBack() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var pdf = Pdf(p, 3, Six); // D is live

        GroupSlideEdits.RemoveRange(pdf, new[] { 1, 3 }); // A C E F - D is gone
        Assert.AreEqual(3, pdf.SelectedSlideIndex, "as before: the index is kept when the live slide was removed");

        p.UndoStack.Undo();
        Assert.AreEqual(6, pdf.Items.Count);
        return Task.CompletedTask;
    });
}

using System.Threading.Tasks;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static HandsLiftedApp.Tests.TestSupport.ReflowBlocks;

namespace HandsLiftedApp.Tests.ViewModels;

[TestClass]
public class ReflowViewModelTests
{
    [TestMethod]
    public Task Typing_PreviewsWithoutWriting_ThenCommitWritesOneStep() => DispatcherTestThread.Run(() =>
    {
        var g = Block("old");
        using var vm = new ReflowViewModel(g);
        var row = vm.Rows[0];

        row.Draft = "new";

        Assert.IsTrue(row.IsDirty);
        Assert.AreEqual("old", Box(g, 0).Text, "the slide is not written while typing");
        Assert.AreEqual("new", SlideReflow.MainBox(row.Preview!)!.Text);
        Assert.IsFalse(g.UndoStack.CanUndo);

        vm.Commit(row);
        Assert.IsFalse(row.IsDirty);
        Assert.AreEqual("new", Box(g, 0).Text);

        g.UndoStack.Undo();
        Assert.AreEqual("old", row.Draft, "undo refreshes the row");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Rows_FollowTheItems_AndKeepUnwrittenTyping() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a", "b");
        using var vm = new ReflowViewModel(g);
        var second = vm.Rows[1];
        second.Draft = "typing";

        SlideReflow.AddBlankBelow(g, 0);

        Assert.AreEqual(3, vm.Rows.Count);
        Assert.AreSame(second, vm.Rows[2], "the row object survives");
        Assert.AreEqual((3, "typing"), (second.Number, second.Draft));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task LockedRows_SayWhatTheyAre() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a");
        g.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = @"C:\media\waves.mp4" });
        g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        using var vm = new ReflowViewModel(g);

        Assert.AreEqual((false, "Media: waves.mp4", false), (vm.Rows[1].HasText, vm.Rows[1].Label, vm.Rows[1].CanAddText));
        Assert.AreEqual((false, "Slide without text", true), (vm.Rows[2].HasText, vm.Rows[2].Label, vm.Rows[2].CanAddText));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Refresh_PicksUpChangesThatLeaveTheItemsAlone() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a");
        g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        using var vm = new ReflowViewModel(g);
        var locked = vm.Rows[1];
        Assert.AreSame(Slide(g, 1), locked.Preview, "a locked slide previews itself");
        Assert.AreNotSame(Slide(g, 0), vm.Rows[0].Preview, "a text row previews a copy");

        g.Items[0].IsHidden = true;
        SlideReflow.AddTextBox(g, 1);
        vm.Refresh();

        Assert.AreEqual((true, "Show"), (vm.Rows[0].IsHidden, vm.Rows[0].HideLabel));
        Assert.AreEqual("Hide", locked.HideLabel);
        Assert.IsTrue(locked.HasText);
        Assert.AreNotSame(Slide(g, 1), locked.Preview);

        locked.Draft = "typed";
        Assert.AreEqual("", Box(g, 1).Text);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task CommitOfARemovedRow_DoesNothing() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a", "b");
        using var vm = new ReflowViewModel(g);
        var gone = vm.Rows[1];
        gone.Draft = "typing";

        g.Items.RemoveAt(1);
        vm.Commit(gone);

        Assert.IsFalse(g.UndoStack.CanUndo);
        return Task.CompletedTask;
    });

    // the box holds four lines
    private const string NineLines = "1\n2\n3\n4\n5\n6\n7\n8\n9";

    [TestMethod]
    public Task Warning_FollowsTheDraft() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a");
        g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        using var vm = new ReflowViewModel(g);
        var row = vm.Rows[0];
        Assert.IsFalse(row.HasWarning);

        row.Draft = NineLines;
        Assert.AreEqual(("Text doesn't fit", true), (row.Warning, row.HasWarning), "before any commit");
        row.Draft = "a";
        Assert.IsNull(row.Warning);
        Assert.IsFalse(row.HasWarning);
        Assert.IsNull(vm.Rows[1].Warning, "a locked row");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Warning_FollowsUndoAndChangesMadeElsewhere() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a");
        using var vm = new ReflowViewModel(g);
        var row = vm.Rows[0];
        row.Draft = NineLines;
        vm.Commit(row);

        g.UndoStack.Undo();
        Assert.IsNull(row.Warning);
        g.UndoStack.Redo();
        Assert.IsTrue(row.HasWarning);

        // as the slide editor or Apply theme would, with no change to the text
        Box(g, 0).Height = 1000;
        vm.Refresh();
        Assert.IsNull(row.Warning);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Status_IsClearedByTheNextChange() => DispatcherTestThread.Run(() =>
    {
        var g = Block("a", "b");
        using var vm = new ReflowViewModel(g);
        var row = vm.Rows[0];

        vm.Status = "Changed 1 slide";
        vm.Commit(row);
        Assert.AreEqual("Changed 1 slide", vm.Status, "nothing was written");
        row.Draft = "new";
        Assert.AreEqual("", vm.Status, "typing is a change too");
        vm.Commit(row);

        vm.Status = "Changed 1 slide";
        g.UndoStack.Undo();
        Assert.AreEqual("", vm.Status);

        vm.Status = "Everything already fits";
        SlideReflow.AddBlankBelow(g, 0);
        Assert.AreEqual("", vm.Status);
        return Task.CompletedTask;
    });
}

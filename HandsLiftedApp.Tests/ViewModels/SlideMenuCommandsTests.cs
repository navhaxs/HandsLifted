using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Tests.ViewModels;

/// <summary>The slide context menu's Delete / Duplicate commands act on the marked slides (one undo step each).</summary>
[TestClass]
public class SlideMenuCommandsTests
{
    [TestInitialize]
    public void Setup()
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
        SlideMarks.Instance.Clear();
    }

    [TestCleanup]
    public void Teardown() => SlideMarks.Instance.Clear();

    private static MediaGroupItemInstance SlideGroup(PlaylistInstance p, int n)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        for (var i = 0; i < n; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    private static ReadOnlyCollection<object> Param(Slide slide, MediaGroupItemInstance g) =>
        new(new object[] { slide, g });

    private static async Task Run(ReactiveUI.Reactive.ReactiveCommand<object, System.Reactive.Unit> command, object parameter) =>
        await command.Execute(parameter).FirstAsync();

    [TestMethod]
    public Task Delete_OnMarkedSlide_RemovesAllMarked_OneUndoStep() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);

        await Run(vm.DeleteSlideCommand, Param(s[3], g));

        Assert.AreEqual(3, g.Items.Count);
        Assert.AreEqual(0, SlideMarks.Instance.Count, "marks are cleared after the action");

        vm.Playlist.UndoStack.Undo();
        Assert.AreEqual(5, g.Items.Count, "one undo step restores both slides");
        Assert.IsFalse(vm.Playlist.UndoStack.CanUndo, "the delete was a single step");
    });

    [TestMethod]
    public Task Delete_OnUnmarkedSlide_DeletesOnlyThatOne() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);

        await Run(vm.DeleteSlideCommand, Param(s[4], g));

        Assert.AreEqual(4, g.Items.Count);
    });

    [TestMethod]
    public Task Delete_IncludingActiveSlide_UndoRestoresActive() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        g.SelectedSlideIndex = 3;
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[4], g, MarkModifier.Ctrl);

        await Run(vm.DeleteSlideCommand, Param(s[3], g));
        Assert.AreEqual(3, g.Items.Count);

        vm.Playlist.UndoStack.Undo();
        Assert.AreEqual(5, g.Items.Count);
        Assert.AreEqual(3, g.SelectedSlideIndex);
    });

    [TestMethod]
    public Task Duplicate_MarkedRange_InsertsBlockAfterLastMarked_InOrder() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        var original = g.Items.ToList();
        SlideMarks.Instance.Click(s[0], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[2], g, MarkModifier.Ctrl);

        await Run(vm.DuplicateSlideCommand, Param(s[2], g));

        // A B C D E -> A B C A' C' D E (copies are new objects, the originals stay put)
        Assert.AreEqual(7, g.Items.Count);
        Assert.AreSame(original[0], g.Items[0]);
        Assert.AreSame(original[1], g.Items[1]);
        Assert.AreSame(original[2], g.Items[2]);
        Assert.AreSame(original[3], g.Items[5]);
        Assert.AreSame(original[4], g.Items[6]);
        Assert.IsFalse(original.Contains(g.Items[3]), "copy of the first marked slide is a new object");
        Assert.IsFalse(original.Contains(g.Items[4]), "copy of the second marked slide is a new object");
        Assert.AreNotSame(g.Items[3], g.Items[4]);
        Assert.AreEqual(0, SlideMarks.Instance.Count);

        vm.Playlist.UndoStack.Undo();
        Assert.AreEqual(5, g.Items.Count);
        CollectionAssert.AreEqual(original, g.Items.ToList());
        Assert.IsFalse(vm.Playlist.UndoStack.CanUndo, "the duplicate was a single step");
    });

    [TestMethod]
    public Task ToggleSlideHidden_HidesSlide() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 3);
        var s = g.Slides.ToList();

        await Run(vm.ToggleSlideHiddenCommand, Param(s[1], g));

        Assert.IsTrue(g.Items[1].IsHidden);
        Assert.IsFalse(g.Items[0].IsHidden);
        Assert.IsFalse(g.Items[2].IsHidden);
        Assert.IsTrue(vm.Playlist.UndoStack.CanUndo, "hiding is undoable");
    });

    [TestMethod]
    public Task ToggleSlideHidden_InPdfGroup_KeepsTheLiveSlideObject() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var pdf = new PDFSlidesGroupItemInstance(vm.Playlist) { Title = "Pdf" };
        for (var i = 0; i < 3; i++) pdf.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = $"p{i}.png" });
        vm.Playlist.Items.Add(pdf);
        pdf.GenerateSlides();
        vm.Playlist.UndoStack.Clear();
        vm.Playlist.SelectedItemIndex = 0;
        pdf.SelectedSlideIndex = 1;
        await Task.Delay(150);
        var slides = pdf.Slides.ToList();
        var live = pdf.ActiveSlide;

        // hiding the live slide must not rebuild it (that would re-send it to the projector)
        await Run(vm.ToggleSlideHiddenCommand, new ReadOnlyCollection<object>(new object[] { slides[1], pdf }));
        await Task.Delay(150);

        Assert.IsTrue(pdf.Items[1].IsHidden);
        Assert.IsTrue(slides[1].IsHidden);
        Assert.AreSame(live, pdf.ActiveSlide);
        for (var i = 0; i < 3; i++) Assert.AreSame(slides[i], pdf.Slides[i]);
    });

    [TestMethod]
    public Task ToggleSlideHidden_OnHiddenSlide_Unhides() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 3);
        var s = g.Slides.ToList();
        await Run(vm.ToggleSlideHiddenCommand, Param(s[1], g));
        Assert.IsTrue(g.Items[1].IsHidden, "precondition");

        await Run(vm.ToggleSlideHiddenCommand, Param(g.Slides[1], g));

        Assert.IsFalse(g.Items[1].IsHidden);
    });

    [TestMethod]
    public Task ToggleSlideHidden_WithMarks_HidesAllMarked_ThenClearsMarks() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);

        await Run(vm.ToggleSlideHiddenCommand, Param(s[3], g));

        CollectionAssert.AreEqual(new[] { false, true, false, true, false }, g.Items.Select(i => i.IsHidden).ToArray());
        Assert.AreEqual(0, SlideMarks.Instance.Count, "marks are cleared after the action");

        vm.Playlist.UndoStack.Undo();
        Assert.IsFalse(g.Items.Any(i => i.IsHidden), "one undo step reverts both");
        Assert.IsFalse(vm.Playlist.UndoStack.CanUndo, "the hide was a single step");
    });

    [TestMethod]
    public Task ToggleSlideHidden_ClickedSlideDecidesDirection_ForAllMarked() => DispatcherTestThread.Run(async () =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 4);
        var s = g.Slides.ToList();
        await Run(vm.ToggleSlideHiddenCommand, Param(s[1], g)); // only slide 1 hidden
        SlideMarks.Instance.Click(g.Slides[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(g.Slides[2], g, MarkModifier.Ctrl);

        // the clicked slide (2) is visible, so the action is "hide" for both marked slides
        await Run(vm.ToggleSlideHiddenCommand, Param(g.Slides[2], g));

        CollectionAssert.AreEqual(new[] { false, true, true, false }, g.Items.Select(i => i.IsHidden).ToArray());
    });

    [TestMethod]
    public Task HideHeader_ReflectsMarkCount() => DispatcherTestThread.Run(() =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        Assert.AreEqual("Hide", SlideMarks.Instance.HideHeader);
        Assert.AreEqual("Unhide", SlideMarks.Instance.UnhideHeader);

        var raised = new System.Collections.Generic.List<string?>();
        SlideMarks.Instance.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[2], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);

        Assert.AreEqual("Hide 3 slides", SlideMarks.Instance.HideHeader);
        Assert.AreEqual("Unhide 3 slides", SlideMarks.Instance.UnhideHeader);
        CollectionAssert.Contains(raised, "HideHeader");
        CollectionAssert.Contains(raised, "UnhideHeader");

        SlideMarks.Instance.Clear();
        Assert.AreEqual("Hide", SlideMarks.Instance.HideHeader);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Delete_MarkedSlides_ThenUndo_PrunesMarks_NoStaleReferences() => DispatcherTestThread.Run(() =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[2], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[3], g, MarkModifier.Ctrl);

        // directly, not via the menu command (which Clears the marks itself): only the pruning is at work here
        Core.Undo.GroupSlideEdits.RemoveRange(g, new[] { 1, 2 });

        Assert.AreEqual(1, SlideMarks.Instance.Count, "the removed slides' marks were pruned");
        Assert.IsFalse(SlideMarks.Instance.IsMarked(s[1]));
        Assert.IsFalse(SlideMarks.Instance.IsMarked(s[2]));
        Assert.IsTrue(SlideMarks.Instance.IsMarked(s[3]), "the surviving mark stays");
        Assert.AreEqual(g.UUID, SlideMarks.Instance.OwnerGroupId);

        vm.Playlist.UndoStack.Undo();

        Assert.AreSame(s[1], g.Slides[1], "precondition: undo brought the very same slides back");
        Assert.AreEqual(1, SlideMarks.Instance.Count, "undo never restores marks");
        Assert.IsFalse(SlideMarks.Instance.IsMarked(s[1]));
        Assert.IsFalse(SlideMarks.Instance.IsMarked(s[2]));
        Assert.IsTrue(SlideMarks.Instance.IsMarked(s[3]));
        CollectionAssert.AreEqual(new[] { s[3] }, SlideMarks.Instance.Resolve(s[3], g).ToArray(),
            "no stale slide is resolved as marked");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PlaylistItemsReplacedByLoad_ClearsMarksEagerly() => DispatcherTestThread.Run(() =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        SlideMarks.Instance.Click(g.Slides[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(g.Slides[2], g, MarkModifier.Ctrl);
        var raised = new System.Collections.Generic.List<string?>();
        SlideMarks.Instance.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // a playlist load keeps the PlaylistInstance and swaps its Items
        vm.Playlist.Items = new PlaylistItemInstanceCollection<Item>();

        CollectionAssert.Contains(raised, "Version", "bindings hear about it without anyone reading the marks");
        Assert.AreEqual(0, SlideMarks.Instance.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PlaylistReplaced_ClearsMarks() => DispatcherTestThread.Run(() =>
    {
        var vm = new MainViewModel();
        var g = SlideGroup(vm.Playlist, 5);
        var s = g.Slides.ToList();
        SlideMarks.Instance.Click(s[1], g, MarkModifier.Ctrl);
        SlideMarks.Instance.Click(s[2], g, MarkModifier.Ctrl);
        Assert.AreEqual(2, SlideMarks.Instance.Count);

        vm.Playlist = new PlaylistInstance();

        Assert.AreEqual(0, SlideMarks.Instance.Count);
        return Task.CompletedTask;
    });
}

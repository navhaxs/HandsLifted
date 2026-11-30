using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.UI;

[TestClass]
public class SlideMarksTests
{
    [TestInitialize]
    public void Setup() => Globals.Instance.AppPreferences = new AppPreferencesViewModel();

    private static MediaGroupItemInstance SlideGroup(PlaylistInstance p, int n)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        for (var i = 0; i < n; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    /// <summary>The indices (into the group's Slides) of every marked slide.</summary>
    private static int[] Marked(SlideMarks marks, MediaGroupItemInstance g) =>
        g.Slides.Select((s, i) => (s, i)).Where(t => marks.IsMarked(t.s)).Select(t => t.i).ToArray();

    [TestMethod]
    public Task Plain_Click_ClearsMarks_AndSetsAnchor() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[3], g, MarkModifier.Ctrl);

        marks.Click(s[5], g, MarkModifier.None);

        Assert.AreEqual(0, marks.Count);
        Assert.IsFalse(marks.IsMarked(s[1]));
        Assert.IsNull(marks.OwnerGroupId);
        // the plain click set the anchor: a shift-click ranges from it
        marks.Click(s[3], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 3, 4, 5 }, Marked(marks, g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Ctrl_Toggles() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();

        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[3], g, MarkModifier.Ctrl);
        Assert.AreEqual(2, marks.Count);

        marks.Click(s[1], g, MarkModifier.Ctrl);
        Assert.AreEqual(1, marks.Count);
        CollectionAssert.AreEqual(new[] { 3 }, Marked(marks, g));
        Assert.AreEqual(g.UUID, marks.OwnerGroupId);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Shift_MarksInclusiveRange_FromPlainClickAnchor() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();

        marks.Click(s[1], g, MarkModifier.None);
        marks.Click(s[3], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Marked(marks, g));

        marks.Click(s[0], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 0, 1 }, Marked(marks, g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Shift_WithNoAnchor_UsesActiveSlide() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();

        g.SelectedSlideIndex = 2;
        var marks = new SlideMarks();
        marks.Click(s[4], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, Marked(marks, g));

        g.SelectedSlideIndex = -1;
        var fresh = new SlideMarks();
        fresh.Click(s[4], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 4 }, Marked(fresh, g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Click_InAnotherGroup_ClearsFirstGroup() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g1 = SlideGroup(p, 3);
        var g2 = SlideGroup(p, 3);
        var marks = new SlideMarks();

        marks.Click(g1.Slides[0], g1, MarkModifier.Ctrl);
        marks.Click(g2.Slides[1], g2, MarkModifier.Ctrl);

        Assert.AreEqual(g2.UUID, marks.OwnerGroupId);
        Assert.AreEqual(1, marks.Count);
        Assert.IsFalse(marks.IsMarked(g1.Slides[0]));
        Assert.IsTrue(marks.IsMarked(g2.Slides[1]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Resolve_UnmarkedSlide_ReturnsJustThatSlide_MarkedReturnsWholeMarkingInOrder() =>
        DispatcherTestThread.Run(() =>
        {
            var g = SlideGroup(new PlaylistInstance(), 6);
            var s = g.Slides.ToList();
            var marks = new SlideMarks();
            marks.Click(s[3], g, MarkModifier.Ctrl);
            marks.Click(s[1], g, MarkModifier.Ctrl);

            CollectionAssert.AreEqual(new[] { s[4] }, marks.Resolve(s[4], g).ToArray());
            CollectionAssert.AreEqual(new[] { s[1], s[3] }, marks.Resolve(s[3], g).ToArray());
            CollectionAssert.AreEqual(new[] { s[1], s[3] }, marks.Resolve(s[1], g).ToArray());
            return Task.CompletedTask;
        });

    [TestMethod]
    public Task Resolve_SlideNotInGroup_ReturnsJustThatSlide() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        var other = SlideGroup(p, 2);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);

        var stranger = other.Slides[0];
        CollectionAssert.AreEqual(new[] { stranger }, marks.Resolve(stranger, g).ToArray());
        CollectionAssert.AreEqual(new[] { stranger }, marks.Resolve(stranger, other).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task ResolveIndices_AreAscendingItemsIndices() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[3], g, MarkModifier.Ctrl);
        marks.Click(s[1], g, MarkModifier.Ctrl);

        CollectionAssert.AreEqual(new[] { 1, 3 }, marks.ResolveIndices(s[3], g).ToArray());
        CollectionAssert.AreEqual(new[] { 5 }, marks.ResolveIndices(s[5], g).ToArray());
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Prune_WhenMarkedSlideRemoved() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[2], g, MarkModifier.Ctrl);

        GroupSlideEdits.RemoveAt(g, 1);

        Assert.AreEqual(1, marks.Count);
        Assert.IsTrue(marks.IsMarked(s[2]));

        GroupSlideEdits.RemoveAt(g, 1); // s[2] is now at index 1
        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Marks_SurviveReorder() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);

        GroupSlideEdits.Move(g, 1, 4);

        Assert.IsTrue(marks.IsMarked(s[1]));
        Assert.AreEqual(1, marks.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Clear_Resets_And_RaisesPropertyChanged() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[2], g, MarkModifier.Ctrl);

        var raised = new List<string?>();
        marks.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        var versionBefore = marks.Version;

        marks.Clear();

        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        Assert.IsFalse(marks.IsMarked(s[1]));
        Assert.IsTrue(marks.Version > versionBefore);
        CollectionAssert.IsSubsetOf(new[] { "Count", "IsMultiple", "DeleteHeader", "DuplicateHeader", "Version" },
            raised);

        // Clear also forgets the anchor: a shift-click now ranges from the active slide, not the old anchor
        marks.Click(s[1], g, MarkModifier.None);
        marks.Clear();
        g.SelectedSlideIndex = 4;
        marks.Click(s[5], g, MarkModifier.Shift);
        CollectionAssert.AreEqual(new[] { 4, 5 }, Marked(marks, g));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Headers_ReflectCount() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();

        Assert.AreEqual("Delete item", marks.DeleteHeader);
        Assert.AreEqual("Duplicate", marks.DuplicateHeader);
        Assert.IsFalse(marks.IsMultiple);

        marks.Click(s[0], g, MarkModifier.Ctrl);
        Assert.AreEqual("Delete item", marks.DeleteHeader);
        Assert.AreEqual("Duplicate", marks.DuplicateHeader);

        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[2], g, MarkModifier.Ctrl);
        Assert.AreEqual("Delete 3 slides", marks.DeleteHeader);
        Assert.AreEqual("Duplicate 3 slides", marks.DuplicateHeader);
        Assert.IsTrue(marks.IsMultiple);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Anchor_Removed_FallsBackToActiveSlide() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 6);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[2], g, MarkModifier.None); // anchor

        GroupSlideEdits.RemoveAt(g, 2);
        g.SelectedSlideIndex = 0;
        marks.Click(s[4], g, MarkModifier.Shift);

        // s[4] is now at index 3; the range runs from the active slide (0) to it
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, Marked(marks, g));
        Assert.IsTrue(marks.IsMarked(s[0]));
        Assert.IsTrue(marks.IsMarked(s[1]));
        Assert.IsTrue(marks.IsMarked(s[3]));
        Assert.IsTrue(marks.IsMarked(s[4]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task Click_OnGroupWithoutThatSlide_DoesNothing() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        var other = SlideGroup(p, 2);
        var marks = new SlideMarks();

        marks.Click(other.Slides[0], g, MarkModifier.Ctrl);

        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task OwnerGroupRemovedFromPlaylist_ClearsMarks_AndReleasesTheGroup() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[0], g, MarkModifier.Ctrl);
        marks.Click(s[1], g, MarkModifier.Ctrl);
        Assert.AreEqual("Delete 2 slides", marks.DeleteHeader);

        var raised = new List<string?>();
        marks.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        p.Items.Remove(g);

        CollectionAssert.Contains(raised, "Count"); // eager: bindings hear about it without anyone reading
        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        Assert.IsFalse(marks.IsMultiple);
        Assert.AreEqual("Delete item", marks.DeleteHeader);
        Assert.AreEqual("Duplicate", marks.DuplicateHeader);
        Assert.IsFalse(marks.IsMarked(s[0]));

        // no stale subscription: editing the old group's slides now neither throws nor notifies
        raised.Clear();
        g.Slides.RemoveAt(0);
        g.Slides.Add(new CustomSlide());
        Assert.AreEqual(0, raised.Count);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task UndoOfGroupDelete_DoesNotResurrectMarks() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl);

        p.UndoStack.Execute(new RemovePlaylistItemAction(p, g));
        Assert.AreEqual(0, marks.Count);

        p.UndoStack.Undo();
        Assert.IsTrue(p.Items.Any(i => i.UUID == g.UUID)); // the group is back (as a fresh instance)
        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        foreach (var slide in p.Items.OfType<MediaGroupItemInstance>().SelectMany(m => m.Slides))
            Assert.IsFalse(marks.IsMarked(slide));
        return Task.CompletedTask;
    });

    // ---------------- groups whose Slides is a fresh collection per read (PDF, PowerPoint, ...) ----------------

    private static List<MediaGroupItem.GroupItem> NewSlideItems(int n) => Enumerable.Range(0, n)
        .Select(_ => (MediaGroupItem.GroupItem)new MediaGroupItem.SlideItem { SlideData = new CustomSlide() })
        .ToList();

    /// <summary>A PDF group backed by SlideItems (no files needed). Its Slides is rebuilt on every read.</summary>
    private static PDFSlidesGroupItemInstance PdfGroup(PlaylistInstance p, int n)
    {
        var g = new PDFSlidesGroupItemInstance(p) { Title = "PDF" };
        foreach (var item in NewSlideItems(n)) g.Items.Add(item);
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    /// <summary>What a PDF/PowerPoint re-import does: new Items, then GenerateSlides makes NEW slide objects.</summary>
    private static void Reimport(PDFSlidesGroupItemInstance g, int n)
    {
        g.Items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(NewSlideItems(n));
        g.GenerateSlides();
    }

    [TestMethod]
    public Task RebuiltSlidesGroup_PrunesMarkedSlideRemoved() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = PdfGroup(p, 4);
        Assert.AreNotSame(g.Slides, g.Slides, "precondition: Slides is a fresh collection per read");
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[2], g, MarkModifier.Ctrl);

        GroupSlideEdits.RemoveAt(g, 1);

        Assert.AreEqual(1, marks.Count);
        Assert.IsTrue(marks.IsMarked(s[2]));
        Assert.IsFalse(marks.IsMarked(s[1]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task RebuiltSlidesGroup_Regenerated_ClearsMarks_Eagerly() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = PdfGroup(p, 4);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl);
        var raised = new List<string?>();
        marks.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Reimport(g, 4);

        CollectionAssert.Contains(raised, "Version"); // thumbnails hear about it without anyone reading
        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        foreach (var slide in g.Slides) Assert.IsFalse(marks.IsMarked(slide));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task RebuiltSlidesGroup_RegeneratedOnWorkerThread_ClearsMarksOnUiThread() => DispatcherTestThread.Run(async () =>
    {
        var p = new PlaylistInstance();
        var g = PdfGroup(p, 4);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);
        marks.Click(g.Slides[2], g, MarkModifier.Ctrl);
        var uiThread = System.Environment.CurrentManagedThreadId;
        var raisedOn = new List<int>();
        marks.PropertyChanged += (_, _) => { lock (raisedOn) raisedOn.Add(System.Environment.CurrentManagedThreadId); };

        // as PDFSlidesGroupItemInstance.ApplySlidesFromDirectory does on the import worker thread
        await Task.Run(() => Reimport(g, 3));

        var deadline = System.DateTime.UtcNow.AddSeconds(5);
        while (marks.Count != 0 && System.DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        lock (raisedOn)
        {
            Assert.IsTrue(raisedOn.Count > 0, "the marks announced the change");
            Assert.IsTrue(raisedOn.All(t => t == uiThread), "PropertyChanged raised off the UI thread");
        }
    });

    [TestMethod]
    public Task MediaGroup_MarksStillSurviveRegenerate() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 4);
        var s = g.Slides.ToList();
        var marks = new SlideMarks();
        marks.Click(s[1], g, MarkModifier.Ctrl);
        marks.Click(s[3], g, MarkModifier.Ctrl);

        g.GenerateSlides();
        GroupSlideEdits.MoveRange(g, new[] { 3 }, 0);

        Assert.AreEqual(2, marks.Count);
        Assert.IsTrue(marks.IsMarked(s[1]));
        Assert.IsTrue(marks.IsMarked(s[3]));
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task PlaylistItemsReplaced_OwnerCountsAsGone_OnNextRead() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 3);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);

        p.Items = new PlaylistItemInstanceCollection<Item>(); // a playlist load swaps the whole collection

        Assert.AreEqual(0, marks.Count);
        Assert.IsNull(marks.OwnerGroupId);
        return Task.CompletedTask;
    });

    // ---------------- HasMarks / SelectionLabel (the Clear bar's bindings) ----------------

    [TestMethod]
    public Task HasMarks_FalseAtZero_TrueAfterAClick() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 4);
        var marks = new SlideMarks();
        Assert.IsFalse(marks.HasMarks);

        marks.Click(g.Slides[1], g, MarkModifier.Ctrl);
        Assert.IsTrue(marks.HasMarks);

        marks.Clear();
        Assert.IsFalse(marks.HasMarks);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task SelectionLabel_SingularAndPlural() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 4);
        var marks = new SlideMarks();

        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);
        Assert.AreEqual("1 slide selected", marks.SelectionLabel);
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl);
        Assert.AreEqual("2 slides selected", marks.SelectionLabel);
        marks.Click(g.Slides[2], g, MarkModifier.Ctrl);
        Assert.AreEqual("3 slides selected", marks.SelectionLabel);
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HasMarksAndSelectionLabel_RaisePropertyChanged_OnEveryChange() => DispatcherTestThread.Run(() =>
    {
        var g = SlideGroup(new PlaylistInstance(), 4);
        var marks = new SlideMarks();
        var raised = new List<string?>();
        marks.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        void ExpectBoth(string step)
        {
            CollectionAssert.Contains(raised, "HasMarks", step + ": HasMarks not raised");
            CollectionAssert.Contains(raised, "SelectionLabel", step + ": SelectionLabel not raised");
            raised.Clear();
        }

        marks.Click(g.Slides[0], g, MarkModifier.Ctrl); ExpectBoth("first ctrl-click");
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl); ExpectBoth("second ctrl-click");
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl); ExpectBoth("ctrl-toggle 2 -> 1");
        Assert.AreEqual("1 slide selected", marks.SelectionLabel);
        marks.Clear(); ExpectBoth("Clear");
        return Task.CompletedTask;
    });

    [TestMethod]
    public Task HasMarks_FalseWhenOwnerGroupLeavesThePlaylist() => DispatcherTestThread.Run(() =>
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        var marks = new SlideMarks();
        marks.Click(g.Slides[0], g, MarkModifier.Ctrl);
        marks.Click(g.Slides[1], g, MarkModifier.Ctrl);
        Assert.IsTrue(marks.HasMarks);

        var raised = new List<string?>();
        marks.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        p.Items.Remove(g);

        CollectionAssert.Contains(raised, "HasMarks"); // eager: the bar hides without anyone reading
        CollectionAssert.Contains(raised, "SelectionLabel");
        Assert.IsFalse(marks.HasMarks);
        Assert.AreNotEqual("2 slides selected", marks.SelectionLabel);
        return Task.CompletedTask;
    });
}

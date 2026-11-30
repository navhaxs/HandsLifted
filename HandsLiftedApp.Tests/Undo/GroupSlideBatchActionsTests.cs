using System;
using System.Linq;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Undo;

[TestClass]
public class GroupSlideBatchActionsTests
{
    [TestInitialize]
    public void Setup()
    {
        Globals.Instance.AppPreferences = new AppPreferencesViewModel();
    }

    private static MediaGroupItem.MediaItem Media(string path) => new() { SourceMediaFilePath = path };

    private static MediaGroupItemInstance Group(PlaylistInstance p, string title, params string[] paths)
    {
        var g = new MediaGroupItemInstance(p) { Title = title };
        foreach (var path in paths) g.Items.Add(Media(path));
        p.Items.Add(g);
        p.UndoStack.Clear();
        return g;
    }

    private static string Paths(MediaGroupItem g) =>
        string.Join(",", g.Items.Select(i => i is MediaGroupItem.MediaItem m ? m.SourceMediaFilePath : "<slide>"));

    private static MediaGroupItemInstance SlideGroup(PlaylistInstance p, int n)
    {
        var g = new MediaGroupItemInstance(p) { Title = "G" };
        for (var i = 0; i < n; i++) g.Items.Add(new MediaGroupItem.SlideItem { SlideData = new CustomSlide() });
        p.Items.Add(g);
        g.GenerateSlides();
        p.UndoStack.Clear();
        return g;
    }

    // ---------------- ComputeOrder ----------------

    [TestMethod]
    public void ComputeOrder_Cases()
    {
        CollectionAssert.AreEqual(new[] { 1, 2, 0, 3 }, GroupSlideBatch.ComputeOrder(4, new[] { 0 }, 3));
        CollectionAssert.AreEqual(new[] { 0, 3, 1, 2 }, GroupSlideBatch.ComputeOrder(4, new[] { 3 }, 1));
        CollectionAssert.AreEqual(new[] { 0, 3, 1, 2 }, GroupSlideBatch.ComputeOrder(4, new[] { 1, 2 }, 4));
        CollectionAssert.AreEqual(new[] { 0, 2, 1, 3 }, GroupSlideBatch.ComputeOrder(4, new[] { 0, 2 }, 1));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, GroupSlideBatch.ComputeOrder(4, new[] { 1 }, 1));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, GroupSlideBatch.ComputeOrder(4, new[] { 1 }, 2));
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, GroupSlideBatch.ComputeOrder(4, new[] { 0, 1, 2, 3 }, 0));
    }

    // ---------------- remove ----------------

    [TestMethod]
    public void RemoveRange_UndoRestoresEachAtItsPosition_RedoRemovesAgain()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C", "D");

        GroupSlideEdits.RemoveRange(g, new[] { 0, 2 });
        Assert.AreEqual("B,D", Paths(g));

        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C,D", Paths(g));
        Assert.IsFalse(p.UndoStack.CanUndo, "the whole delete was a single step");

        p.UndoStack.Redo();
        Assert.AreEqual("B,D", Paths(g));

        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C,D", Paths(g));
    }

    [TestMethod]
    public void RemoveRange_UnsortedAndDuplicateIndices_AreTolerated()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C", "D");

        GroupSlideEdits.RemoveRange(g, new[] { 2, 0, 2 });

        Assert.AreEqual("B,D", Paths(g));
        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C,D", Paths(g));
    }

    [TestMethod]
    public void RemoveRange_OutOfRangeIndex_Throws_AndChangesNothing()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B");

        Assert.ThrowsException<InvalidOperationException>(() => GroupSlideEdits.RemoveRange(g, new[] { 0, 5 }));

        Assert.AreEqual("A,B", Paths(g));
        Assert.IsFalse(p.UndoStack.CanUndo);
    }

    [TestMethod]
    public void RemoveRange_AllSlides_LeavesEmptyGroup_UndoRestores()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C");

        GroupSlideEdits.RemoveRange(g, new[] { 0, 1, 2 });
        Assert.AreEqual("", Paths(g));

        p.UndoStack.Undo();
        Assert.AreEqual("A,B,C", Paths(g));
    }

    [TestMethod]
    public void RemoveRange_IncludingSelectedSlide_UndoReselectsIt()
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        g.SelectedSlideIndex = 2;
        var selected = g.Slides[2];

        GroupSlideEdits.RemoveRange(g, new[] { 1, 2 });
        p.UndoStack.Undo();

        Assert.AreEqual(2, g.SelectedSlideIndex);
        Assert.AreSame(selected, g.Slides[2], "the very same slide object comes back");
    }

    [TestMethod]
    public void RemoveRange_NotIncludingSelectedSlide_SelectionFollowsTheSameSlide()
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        g.SelectedSlideIndex = 2;
        var selected = g.Slides[2];

        GroupSlideEdits.RemoveRange(g, new[] { 0 });
        Assert.AreSame(selected, g.Slides[g.SelectedSlideIndex]);

        p.UndoStack.Undo();
        Assert.AreSame(selected, g.Slides[g.SelectedSlideIndex]);
    }

    // ---------------- insert ----------------

    [TestMethod]
    public void InsertRange_InsertsContiguousBlock_UndoRemovesBlock_RedoRestores()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "D");

        GroupSlideEdits.InsertRange(g, 1, new MediaGroupItem.GroupItem[] { Media("B"), Media("C") });
        Assert.AreEqual("A,B,C,D", Paths(g));

        p.UndoStack.Undo();
        Assert.AreEqual("A,D", Paths(g));
        Assert.IsFalse(p.UndoStack.CanUndo, "the whole insert was a single step");

        p.UndoStack.Redo();
        Assert.AreEqual("A,B,C,D", Paths(g));
    }

    [TestMethod]
    public void InsertRange_PastTheEnd_IsClamped()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A");

        GroupSlideEdits.InsertRange(g, 99, new MediaGroupItem.GroupItem[] { Media("B"), Media("C") });
        Assert.AreEqual("A,B,C", Paths(g));

        p.UndoStack.Undo();
        Assert.AreEqual("A", Paths(g));

        p.UndoStack.Redo();
        Assert.AreEqual("A,B,C", Paths(g));
    }

    // ---------------- move ----------------

    [TestMethod]
    public void MoveRange_ForwardBackAndBlock()
    {
        var cases = new (int[] From, int Gap, string Expected)[]
        {
            (new[] { 0 }, 3, "B,C,A,D"),
            (new[] { 3 }, 1, "A,D,B,C"),
            (new[] { 1, 2 }, 4, "A,D,B,C"),
            (new[] { 0, 2 }, 1, "A,C,B,D"),
        };

        foreach (var (from, gap, expected) in cases)
        {
            var p = new PlaylistInstance();
            var g = Group(p, "G", "A", "B", "C", "D");

            Assert.IsTrue(GroupSlideEdits.MoveRange(g, from, gap));
            Assert.AreEqual(expected, Paths(g), $"move [{string.Join(",", from)}] to gap {gap}");

            p.UndoStack.Undo();
            Assert.AreEqual("A,B,C,D", Paths(g), "undo");
            Assert.IsFalse(p.UndoStack.CanUndo, "the whole move was a single step");

            p.UndoStack.Redo();
            Assert.AreEqual(expected, Paths(g), "redo");
        }
    }

    [TestMethod]
    public void MoveRange_Identity_PushesNoUndoStep()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C", "D");

        Assert.IsFalse(GroupSlideEdits.MoveRange(g, new[] { 1 }, 1));
        Assert.IsFalse(GroupSlideEdits.MoveRange(g, new[] { 1 }, 2));

        Assert.IsFalse(p.UndoStack.CanUndo);
        Assert.AreEqual("A,B,C,D", Paths(g));
    }

    [TestMethod]
    public void MoveRange_RaisesAtMostOneItemsChangePerMovedSlide_ForDoUndoAndRedo()
    {
        // Each Items change rebuilds every thumbnail on groups whose Slides is a fresh collection per read (PDF,
        // PowerPoint), so a move must touch only the moved slides, never every slot a moved slide passes.
        var cases = new (int[] From, int Gap)[]
        {
            (new[] { 0 }, 50), // first to the end
            (new[] { 49 }, 0), // last to the front
            (new[] { 0, 1, 2 }, 50), // a block to the end
            (new[] { 3, 20, 41 }, 0), // scattered slides to the front
            (new[] { 5, 6, 30 }, 25), // into the middle
        };

        foreach (var (from, gap) in cases)
        {
            var p = new PlaylistInstance();
            var g = Group(p, "G", Enumerable.Range(0, 50).Select(i => $"P{i}").ToArray());
            var original = Paths(g);
            var expected = string.Join(",",
                GroupSlideBatch.ComputeOrder(50, from, gap).Select(i => $"P{i}"));
            var events = 0;
            g.Items.CollectionChanged += (_, _) => events++;
            var label = $"move [{string.Join(",", from)}] to gap {gap}";

            Assert.IsTrue(GroupSlideEdits.MoveRange(g, from, gap));
            Assert.AreEqual(expected, Paths(g), label);
            Assert.IsTrue(events <= from.Length, $"{label}: do raised {events} Items changes");

            events = 0;
            p.UndoStack.Undo();
            Assert.AreEqual(original, Paths(g), $"{label}: undo");
            Assert.IsTrue(events <= from.Length, $"{label}: undo raised {events} Items changes");

            events = 0;
            p.UndoStack.Redo();
            Assert.AreEqual(expected, Paths(g), $"{label}: redo");
            Assert.IsTrue(events <= from.Length, $"{label}: redo raised {events} Items changes");
        }
    }

    [TestMethod]
    public void ApplyOrder_EveryBlockMoveOfSixSlides_AndItsInverse_IsExact_WithAtMostKMoves()
    {
        const int n = 6;
        for (var mask = 1; mask < 1 << n; mask++)
        {
            var from = Enumerable.Range(0, n).Where(i => (mask & (1 << i)) != 0).ToArray();
            for (var gap = 0; gap <= n; gap++)
            {
                var order = GroupSlideBatch.ComputeOrder(n, from, gap);
                var items = new TrulyObservableCollection<MediaGroupItem.GroupItem>(
                    Enumerable.Range(0, n).Select(i => (MediaGroupItem.GroupItem)Media($"{i}")).ToList());
                var original = items.ToList();
                var events = 0;
                items.CollectionChanged += (_, _) => events++;

                GroupSlideBatch.ApplyOrder(items, order);
                CollectionAssert.AreEqual(order.Select(i => original[i]).ToList(), items.ToList(),
                    $"[{string.Join(",", from)}] gap {gap}");
                Assert.IsTrue(events <= from.Length);

                events = 0;
                GroupSlideBatch.ApplyOrder(items, GroupSlideBatch.Invert(order));
                CollectionAssert.AreEqual(original, items.ToList(), $"inverse of [{string.Join(",", from)}] gap {gap}");
                Assert.IsTrue(events <= from.Length);
            }
        }
    }

    // ---------------- interplay ----------------

    [TestMethod]
    public void BatchActions_SurviveGroupRebuiltBetweenUndoAndRedo()
    {
        var p = new PlaylistInstance();
        var g = Group(p, "G", "A", "B", "C", "D");

        GroupSlideEdits.RemoveRange(g, new[] { 0, 2 }); // B,D
        GroupSlideEdits.MoveRange(g, new[] { 0 }, 2); // D,B
        p.UndoStack.Execute(new RemovePlaylistItemAction(p, g));
        p.UndoStack.Undo(); // the group is back, rebuilt as a fresh instance

        var rebuilt = (MediaGroupItemInstance)p.Items.Single();
        Assert.AreNotSame(g, rebuilt, "the group really was rebuilt");
        Assert.AreEqual("D,B", Paths(rebuilt));

        p.UndoStack.Undo(); // the move, on the rebuilt group
        Assert.AreEqual("B,D", Paths(rebuilt));
        p.UndoStack.Undo(); // the delete
        Assert.AreEqual("A,B,C,D", Paths(rebuilt));

        p.UndoStack.Redo();
        Assert.AreEqual("B,D", Paths(rebuilt));
        p.UndoStack.Redo();
        Assert.AreEqual("D,B", Paths(rebuilt));
    }

    [TestMethod]
    public void BatchActions_RegenerateExactlyOncePerDoUndoRedo()
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 10);
        // "Slides" changed is raised once per GenerateSlides call, but ALSO once per Items mutation
        // (MediaGroupItem._items_CollectionChanged), so subtract the latter to count regenerations.
        var slidesChanged = 0;
        var itemsMutations = 0;
        g.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MediaGroupItemInstance.Slides)) slidesChanged++;
        };
        g.Items.CollectionChanged += (_, _) => itemsMutations++;

        void Expect(string step, Action act)
        {
            slidesChanged = 0;
            itemsMutations = 0;
            act();
            Assert.IsTrue(itemsMutations > 0, $"{step} should have edited Items");
            Assert.AreEqual(1, slidesChanged - itemsMutations, $"{step} should regenerate the slides exactly once");
        }

        var indices = new[] { 0, 2, 4, 6, 8 };
        Expect("RemoveRange", () => GroupSlideEdits.RemoveRange(g, indices));
        Expect("undo RemoveRange", () => p.UndoStack.Undo());
        Expect("redo RemoveRange", () => p.UndoStack.Redo());
        Expect("undo RemoveRange again", () => p.UndoStack.Undo());

        Expect("MoveRange", () => GroupSlideEdits.MoveRange(g, indices, 10));
        Expect("undo MoveRange", () => p.UndoStack.Undo());
        Expect("redo MoveRange", () => p.UndoStack.Redo());
        Expect("undo MoveRange again", () => p.UndoStack.Undo());

        Expect("InsertRange", () => GroupSlideEdits.InsertRange(g, 3, Enumerable.Range(0, 5)
            .Select(_ => (MediaGroupItem.GroupItem)new MediaGroupItem.SlideItem { SlideData = new CustomSlide() })
            .ToList()));
        Expect("undo InsertRange", () => p.UndoStack.Undo());
        Expect("redo InsertRange", () => p.UndoStack.Redo());
    }

    [TestMethod]
    public void BatchActions_SlidesStayConsistentWithItems()
    {
        var p = new PlaylistInstance();
        var g = SlideGroup(p, 4);
        var s = g.Slides.ToList();

        GroupSlideEdits.RemoveRange(g, new[] { 0, 2 });
        CollectionAssert.AreEqual(new[] { s[1], s[3] }, g.Slides.ToArray());

        p.UndoStack.Undo();
        CollectionAssert.AreEqual(s.ToArray(), g.Slides.ToArray());

        p.UndoStack.Redo();
        CollectionAssert.AreEqual(new[] { s[1], s[3] }, g.Slides.ToArray());
        p.UndoStack.Undo();

        GroupSlideEdits.MoveRange(g, new[] { 0 }, 4);
        CollectionAssert.AreEqual(new[] { s[1], s[2], s[3], s[0] }, g.Slides.ToArray());
        p.UndoStack.Undo();
        CollectionAssert.AreEqual(s.ToArray(), g.Slides.ToArray());

        GroupSlideEdits.InsertRange(g, 1, new MediaGroupItem.GroupItem[]
        {
            new MediaGroupItem.SlideItem { SlideData = new CustomSlide() },
            new MediaGroupItem.SlideItem { SlideData = new CustomSlide() },
        });
        Assert.AreEqual(6, g.Slides.Count);
        Assert.AreEqual(g.Items.Count, g.Slides.Count);
        p.UndoStack.Undo();
        CollectionAssert.AreEqual(s.ToArray(), g.Slides.ToArray());
    }
}

using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

/// <summary>The playlist's slide menu on a slide block: it does what it says to the shared block.</summary>
[TestClass]
public class SlideBlockSlideMenuUiTests
{
    private sealed record Setup(Window Main, SlideBlockItem Block, SlideBlockItemInstance Item)
    {
        public UndoStack Playlist => Item.ParentPlaylist.UndoStack;

        public string Texts => string.Join(",", Block.Items.OfType<MediaGroupItem.SlideItem>()
            .Select(i => i.SlideData.SlideElements.OfType<TextElement>().First().Text));

        // right-click the slide's thumbnail in the playlist and pick from its menu
        public void Menu(int slide, string header)
        {
            Main.Activate();
            Main.UpdateLayout();    // the strip may have just gained or lost a slide
            UiTestHelpers.Settle();
            var list = Main.GetVisualDescendants().OfType<ListBox>().First(l => l.DataContext == Item);
            var thumbnail = (ListBoxItem)list.ContainerFromIndex(slide)!;
            Main.RightClick(thumbnail.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_Border"));
            var menu = thumbnail.ContextMenu!;
            Assert.IsTrue(menu.IsOpen, "a right-click did not open the slide menu");
            Assert.AreSame(Item.Slides[slide], menu.DataContext, "the menu is for another slide");
            menu.Items.OfType<MenuItem>().First(m => m.IsVisible && m.Header?.ToString() == header).ClickInPopup();
            UiTestHelpers.Settle();
            menu.Close();
            UiTestHelpers.Settle();
        }
    }

    private static MediaGroupItem.SlideItem Slide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = text, X = 20, Y = 20, Width = 600, Height = 200 });
        return new MediaGroupItem.SlideItem { SlideData = slide };
    }

    private static Task Run(Action<Setup> body) => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockSlideMenu_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SlideMarks.Instance.Clear();
        var main = UiTestHelpers.OpenMainWindow();
        var block = new SlideBlockItem { Title = "Confession" };
        foreach (var text in new[] { "A", "B", "C" }) block.Items.Add(Slide(text));
        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "c.slideblock.xml"), dir);

        var playlist = Globals.Instance.MainViewModel!.Playlist;
        playlist.Items.Clear();
        var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
        playlist.Items.Add(item);
        UiTestHelpers.Settle();
        playlist.UndoStack.Clear();
        try
        {
            body(new Setup(main, block, item));
        }
        finally
        {
            SlideBlockEditorWindow.Find(block.UUID)?.Close();
            main.Close();
            UiTestHelpers.Settle();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    private static void Step(UndoStack stack, bool undo = true)
    {
        Assert.IsTrue(undo ? stack.Undo() : stack.Redo(), "nothing to step");
        UiTestHelpers.Settle();
    }

    [TestMethod]
    [DataRow("Delete item", "A,C", DisplayName = "Delete")]
    [DataRow("Duplicate", "A,B,B,C", DisplayName = "Duplicate")]
    public Task MenuAction_ChangesTheBlock_AndThePlaylistCanUndoIt(string header, string expected) => Run(s =>
    {
        s.Menu(1, header);

        Assert.AreEqual(expected, s.Texts);
        Assert.AreEqual(expected.Split(',').Length, s.Item.Slides.Count, "the playlist does not show it");
        Assert.IsNull(SlideBlockEditorWindow.Find(s.Block.UUID), "the editor opened");
        Step(s.Playlist);
        Assert.AreEqual("A,B,C", s.Texts);
        Step(s.Playlist, undo: false);
        Assert.AreEqual(expected, s.Texts);
    });

    [TestMethod]
    public Task Hide_KeepsTheLiveSlideLive_AndCanBeUndone() => Run(s =>
    {
        s.Item.SelectedSlideIndex = 1;

        s.Menu(1, "Hide");

        Assert.IsTrue(s.Block.Items[1].IsHidden);
        Assert.IsTrue(s.Item.Slides[1].IsHidden);
        Assert.AreEqual(1, s.Item.SelectedSlideIndex, "hiding moved the live slide");
        Step(s.Playlist);
        Assert.IsFalse(s.Block.Items[1].IsHidden);
        Assert.AreEqual(1, s.Item.SelectedSlideIndex);
    });

    [TestMethod]
    public Task DeletingASlideBeforeTheLiveOne_KeepsTheSameSlideLive() => Run(s =>
    {
        s.Item.SelectedSlideIndex = 1;
        var live = s.Item.Slides[1];

        s.Menu(0, "Delete item");

        Assert.AreSame(live, s.Item.Slides[s.Item.SelectedSlideIndex]);
    });

    // the editor's undo steps say "slide N": an edit from the playlist must not make them hit another slide
    [TestMethod]
    [DataRow("Delete item", "D,B,C", DisplayName = "Delete")]
    [DataRow("Duplicate", "D,A,A,B,C", DisplayName = "Duplicate")]
    public Task WithTheEditorOpen_ItsUndoStillHitsTheRightSlides(string header, string expected) => Run(s =>
    {
        var editor = SlideBlockEditorWindow.Open(s.Block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)editor.DataContext!;
        GroupSlideEdits.Insert(vm.Editing, 0, Slide("D"), "Add Slide");

        s.Menu(1, header);                              // acts on A, after the D added in the editor
        Assert.AreEqual(expected, s.Texts);

        Step(vm.UndoStack);
        Assert.AreEqual("D,A,B,C", s.Texts, "the editor's undo did not take the menu's change back");
        Step(vm.UndoStack);
        Assert.AreEqual("A,B,C", s.Texts);
    });

    [TestMethod]
    public Task WithTheEditorOpen_ThePlaylistsUndo_AndThenTheEditors_StayInStep() => Run(s =>
    {
        var editor = SlideBlockEditorWindow.Open(s.Block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)editor.DataContext!;
        GroupSlideEdits.Insert(vm.Editing, 0, Slide("D"), "Add Slide");
        s.Menu(2, "Delete item");                       // B
        Assert.AreEqual("D,A,C", s.Texts);

        Step(s.Playlist);
        Assert.AreEqual("D,A,B,C", s.Texts);

        Step(vm.UndoStack);                             // the playlist's undo, as the editor saw it
        Assert.AreEqual("D,A,C", s.Texts);
        Step(vm.UndoStack);                             // the delete
        Assert.AreEqual("D,A,B,C", s.Texts);
        Step(vm.UndoStack);                             // the D
        Assert.AreEqual("A,B,C", s.Texts);
    });

    // the editor closed: its history is gone, and the playlist's step must find its slides among later changes
    [TestMethod]
    [DataRow("Delete item", "D,A,B,C", DisplayName = "Delete")]
    [DataRow("Duplicate", "D,A,B,C", DisplayName = "Duplicate")]
    public Task AfterEditingInTheEditor_ThePlaylistsUndoHitsTheRightSlide(string header, string expected) => Run(s =>
    {
        s.Menu(1, header);                              // B

        var editor = SlideBlockEditorWindow.Open(s.Block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)editor.DataContext!;
        GroupSlideEdits.Insert(vm.Editing, 0, Slide("D"), "Add Slide");
        editor.Close();
        UiTestHelpers.Settle();

        Step(s.Playlist);

        Assert.AreEqual(expected, s.Texts);
    });

    // the menu's "Change Media..." asks for a file first, so the edit behind it is called directly
    [TestMethod]
    public Task ChangeMedia_CanBeUndone_WithTheEditorOpenToo() => Run(s =>
    {
        var media = new MediaGroupItem.MediaItem { SourceMediaFilePath = @"C:\none\old.png" };
        s.Block.Items.Add(media);
        SlideBlockEditorWindow.Open(s.Block);
        UiTestHelpers.Settle();

        SlideBlockEdits.SetMediaPath(s.Item, media, @"C:\none\new.png");

        Assert.AreEqual(@"C:\none\new.png", media.SourceMediaFilePath);
        Step(s.Playlist);
        Assert.AreEqual(@"C:\none\old.png", media.SourceMediaFilePath);
    });

    [TestMethod]
    public Task Hide_WithTheEditorOpen_IsOnBothHistories() => Run(s =>
    {
        var editor = SlideBlockEditorWindow.Open(s.Block);
        UiTestHelpers.Settle();
        var vm = (SlideBlockEditorViewModel)editor.DataContext!;

        s.Menu(1, "Hide");
        Step(vm.UndoStack);

        Assert.IsFalse(s.Block.Items[1].IsHidden);
        Step(s.Playlist);                               // nothing left to take back, and no harm in it
        Assert.IsFalse(s.Block.Items[1].IsHidden);
        Assert.AreEqual("A,B,C", s.Texts);
    });
}

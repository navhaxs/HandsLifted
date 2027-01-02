using Avalonia.Threading;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class DesignDropApplyWindowTests
{
    [TestMethod]
    public Task Block_EditorOpenedAfterTheDrop_UndoDoesNotBringTheThemeBack() => HeadlessSession.Run(() =>
        OpenedAfterTheDrop((playlist, window, vm, slides, before) =>
        {
            // an edit taken back again: the window's history now holds states of the themed slide
            var themed = SlideSnapshot.Of(slides[0]);
            Body(slides[0]).Text = "edited";
            Assert.IsTrue(vm.UndoStack.Undo());
            Assert.AreEqual(themed, SlideSnapshot.Of(slides[0]));

            Assert.IsTrue(playlist.UndoStack.Undo());
            UiTestHelpers.Settle();
            CollectionAssert.AreEqual(before, slides.Select(SlideSnapshot.Of).ToArray());

            vm.UndoStack.Undo();
            vm.UndoStack.Redo();
            CollectionAssert.AreEqual(before, slides.Select(SlideSnapshot.Of).ToArray());
        }));

    [TestMethod]
    public Task Block_EditorOpenedAfterTheDrop_UndoKeepsTheLaterEdit() => HeadlessSession.Run(() =>
        OpenedAfterTheDrop((playlist, window, vm, slides, before) =>
        {
            var themed = SlideSnapshot.Of(slides[0]);
            Body(slides[0]).Text = "typo fixed";
            var edited = SlideSnapshot.Of(slides[0]);

            Assert.IsTrue(playlist.UndoStack.Undo());
            UiTestHelpers.Settle();
            Assert.AreEqual(edited, SlideSnapshot.Of(slides[0]));
            Assert.AreEqual(before[1], SlideSnapshot.Of(slides[1]));

            Assert.IsTrue(vm.UndoStack.Undo(), "the window still has its own edit");
            Assert.AreEqual(themed, SlideSnapshot.Of(slides[0]));
            Assert.AreEqual(before[1], SlideSnapshot.Of(slides[1]));
        }));

    [TestMethod]
    public Task Block_EditorOpenedAfterTheDrop_UndoNeverDropsPartOfTheWindowsPositionalHistory() => HeadlessSession.Run(() =>
        OpenedAfterTheDrop((playlist, window, vm, slides, before) =>
        {
            var original = vm.Block.Items[1];
            GroupSlideEdits.Insert(vm.Editing, 2, original.Clone(), "Duplicate Slide", regenerate: false);
            SlideReflow.Split(vm.Editing, 0, 1);
            SlideReflow.SetText(vm.Editing, 0, "one");

            Assert.IsTrue(playlist.UndoStack.Undo());
            UiTestHelpers.Settle();
            var items = vm.Block.Items.ToArray();

            while (vm.UndoStack.CanUndo) Assert.IsTrue(vm.UndoStack.Undo());

            CollectionAssert.Contains(vm.Block.Items.ToArray(), original, "the original slide is not removed");
            CollectionAssert.AreEqual(items, vm.Block.Items.ToArray());
            Assert.IsFalse(vm.UndoStack.CanRedo);
        }));

    private static TextElement Body(CustomSlide slide) =>
        slide.SlideElements.OfType<TextElement>().Single(t => t.Role == TextRole.Body);

    // drops a design on a two-slide block, then opens the block's editor
    private static void OpenedAfterTheDrop(
        Action<PlaylistInstance, SlideBlockEditorWindow, SlideBlockEditorViewModel, CustomSlide[], SlideSnapshot[]> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "DesignDropWindow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SlideBlockEditorWindow? window = null;
        try
        {
            UiTestHelpers.OpenMainWindow();
            var playlist = Globals.Instance.MainViewModel!.Playlist;

            var layout = new CustomSlide();
            layout.SlideElements.Add(new TextElement
                { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 });
            var theme = new BaseSlideTheme { Name = "Blue", Type = SlideThemeType.General };
            theme.SetLayouts(layout, null, null, null, null);
            Dispatcher.UIThread.RunJobs();
            playlist.Designs.Add(theme);

            var slides = new[] { "one", "two" }.Select(text =>
            {
                var slide = new CustomSlide();
                slide.SlideElements.Add(new TextElement { Text = text, X = 20, Y = 20, Width = 600, Height = 200 });
                return slide;
            }).ToArray();
            var block = new SlideBlockItem { Title = "Drop" };
            foreach (var slide in slides) block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Drop.slideblock.xml"), dir);
            var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
            playlist.Items.Add(item);
            playlist.UndoStack.Clear();
            var before = slides.Select(SlideSnapshot.Of).ToArray();

            var plan = DesignDrop.Plan(theme, item);
            Assert.IsNotNull(plan);
            Assert.IsTrue(DesignDropApply.Execute(playlist, item, theme, plan));

            window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            test(playlist, window, (SlideBlockEditorViewModel)window.DataContext!, slides, before);
        }
        finally
        {
            window?.Close();
            UiTestHelpers.Settle();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [TestMethod]
    public Task Block_Apply_EditorOpen_GoesToWindowHistory() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "DesignDropWindow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        SlideBlockEditorWindow? window = null;
        try
        {
            UiTestHelpers.OpenMainWindow();
            var playlist = Globals.Instance.MainViewModel!.Playlist;

            var layout = new CustomSlide();
            layout.SlideElements.Add(new TextElement
                { Role = TextRole.Body, X = 100, Y = 250, Width = 1700, Height = 300, FontSize = 72 });
            var theme = new BaseSlideTheme { Name = "Blue", Type = SlideThemeType.General };
            theme.SetLayouts(layout, null, null, null, null);
            Dispatcher.UIThread.RunJobs();
            playlist.Designs.Add(theme);

            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = "words", X = 20, Y = 20, Width = 600, Height = 200 });
            var block = new SlideBlockItem { Title = "Drop" };
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Drop.slideblock.xml"), dir);
            var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
            playlist.Items.Add(item);

            window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            playlist.UndoStack.Clear();
            vm.UndoStack.Clear();
            var before = SlideSnapshot.Of(slide);

            var plan = DesignDrop.Plan(theme, item);
            Assert.IsNotNull(plan);
            Assert.IsTrue(DesignDropApply.Execute(playlist, item, theme, plan));
            UiTestHelpers.Settle();

            Assert.AreNotEqual(before, SlideSnapshot.Of(slide));
            Assert.IsFalse(playlist.UndoStack.CanUndo);
            Assert.IsTrue(vm.UndoStack.Undo());
            Assert.AreEqual(before, SlideSnapshot.Of(slide));
            Assert.IsFalse(vm.UndoStack.CanUndo);

            Assert.IsTrue(vm.UndoStack.Redo());
            Assert.IsFalse(DesignDropApply.Execute(playlist, item, theme, plan), "nothing left to change");
        }
        finally
        {
            window?.Close();
            UiTestHelpers.Settle();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}

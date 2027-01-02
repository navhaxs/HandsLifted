using Avalonia.Threading;
using HandsLiftedApp.Core;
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
    public Task Block_Apply_EditorOpen_GoesToWindowHistory() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "DesignDropWindow_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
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

            var window = SlideBlockEditorWindow.Open(block);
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

            window.Close();
            UiTestHelpers.Settle();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}

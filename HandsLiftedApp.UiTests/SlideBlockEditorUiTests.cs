using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using MediaGroupItemEditor = HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor.MediaGroupItemEditor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SlideBlockEditorUiTests
{
    private static bool WaitFor(Func<bool> condition, int timeoutMs = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < end)
        {
            UiTestHelpers.Settle();
            if (condition()) return true;
            Thread.Sleep(50);
        }

        return condition();
    }

    private static int SlideCount(string file) =>
        System.Xml.Linq.XDocument.Load(file).Descendants().Count(e => e.Name.LocalName == "SlideData");

    private static SlideBlockItem TwoSlideBlock(string dir)
    {
        var block = new SlideBlockItem { Title = "Confession" };
        for (var i = 0; i < 2; i++)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement { Text = $"Line {i + 1}", X = 20, Y = 20, Width = 600, Height = 200 });
            block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "Confession.slideblock.xml"), dir);
        return block;
    }

    [TestMethod]
    public Task SelectItemIn_OpensTheGroupEditorOnTheRequestedSlide() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditorUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var block = TwoSlideBlock(dir);
            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            MediaGroupItemEditor.SelectItemIn(window, 1);
            UiTestHelpers.Settle();

            var strip = window.GetVisualDescendants().OfType<MediaGroupItemEditor>().First()
                .FindControl<ListBox>("Thumbstrip")!;
            Assert.AreEqual(1, strip.SelectedIndex, "the editor did not jump to the second slide");
            var zoom = window.GetVisualDescendants().OfType<Avalonia.Controls.PanAndZoom.ZoomBorder>().First();
            Assert.IsTrue(WaitFor(() => zoom.Opacity == 1), "the canvas stayed hidden: the first fit never ran");
            Assert.IsTrue(zoom.ZoomX < 1.0, "the slide was revealed unfitted (still at 100%)");

            MediaGroupItemEditor.SelectItemIn(window, 99);
            UiTestHelpers.Settle();
            Assert.AreEqual(1, strip.SelectedIndex, "an out-of-range index must be ignored");
            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task AddingASlideInTheBlockEditor_WritesTheLibraryFile() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockEditorUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var block = TwoSlideBlock(dir);

            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            Assert.IsTrue(SlideBlockEditorWindow.IsOpen(block.UUID));
            Assert.AreSame(window, SlideBlockEditorWindow.Open(block), "one window per block");

            var insert = window.FindByText<Button>("Insert Item");
            Assert.IsNotNull(insert, "Insert Item button not found");
            window.Click(insert!);
            UiTestHelpers.Settle();
            Assert.IsTrue(insert.Flyout!.IsOpen, "Insert Item flyout did not open");
            var addSlide = insert.FindFlyoutMenuItem("Add Slide");
            Assert.IsNotNull(addSlide, "Add Slide menu item not found");
            addSlide!.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.AreEqual(3, block.Items.Count);
            var file = Path.Combine(dir, "Confession.slideblock.xml");
            Assert.IsTrue(WaitFor(() => File.Exists(file) && SlideCount(file) == 3),
                "the library file never got the third slide: " +
                (File.Exists(file) ? File.ReadAllText(file) : "(no file)"));

            window.Screenshot("slide-block-editor");

            var vm = (SlideBlockEditorViewModel)window.DataContext!;
            Assert.IsTrue(vm.UndoStack.CanUndo, "the add is in the window's own history");

            window.Close();
            UiTestHelpers.Settle();
            Assert.IsFalse(SlideBlockEditorWindow.IsOpen(block.UUID));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}

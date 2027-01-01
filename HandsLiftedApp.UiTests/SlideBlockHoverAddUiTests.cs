using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SlideBlockHoverAddUiTests
{
    private static MediaGroupItem.SlideItem Slide(string text)
    {
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = text, X = 20, Y = 20, Width = 600, Height = 200 });
        return new MediaGroupItem.SlideItem { SlideData = slide };
    }

    private static string[] Texts(SlideBlockItem block) => block.Items.OfType<MediaGroupItem.SlideItem>()
        .Select(i => i.SlideData.SlideElements.OfType<TextElement>().FirstOrDefault()?.Text ?? "(blank)")
        .ToArray();

    private static void WithPlaylistBlock(Action<Window, SlideBlockItem> body) =>
        WithTempDir(dir =>
        {
            var main = UiTestHelpers.OpenMainWindow();
            var block = new SlideBlockItem { Title = "Confession" };
            block.Items.Add(Slide("Line 1"));
            block.Items.Add(Slide("Line 2"));
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "c.slideblock.xml"), dir);

            var playlist = Globals.Instance.MainViewModel!.Playlist;
            playlist.Items.Clear();
            playlist.Items.Add(new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID });
            UiTestHelpers.Settle();

            body(main, block);
        });

    private static void WithTempDir(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockHoverAdd_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            body(dir);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    // hovers just left of the playlist's first thumbnail (the "+" for "before the first slide") and picks from its menu
    private static void PickFromHoverPlus(Window main, string choice)
    {
        var thumbnail = main.GetVisualDescendants().OfType<Control>()
            .First(c => c.Name == "PART_Thumbnail" && c.IsEffectivelyVisible);
        var left = thumbnail.TranslatePoint(new Point(0, thumbnail.Bounds.Height / 2), main)!.Value;
        var overlay = main.GetVisualDescendants().OfType<Canvas>().First(c => c.Name == "InsertOverlay");
        var origin = overlay.TranslatePoint(new Point(0, 0), main)!.Value;
        main.Activate();
        main.MouseMove(new Point(origin.X + Math.Max((left.X - origin.X) / 2, 0) + 1, left.Y));
        UiTestHelpers.Settle();

        var plus = overlay.Children.OfType<Button>().Single(b => b.IsVisible);
        main.Click(plus);
        UiTestHelpers.Settle();
        var menuItem = plus.FindFlyoutMenuItem(choice);
        Assert.IsNotNull(menuItem, $"{choice} is not in the hover menu");
        menuItem!.ClickInPopup();
        UiTestHelpers.Settle();
    }

    // Adding with the playlist's hover "+" shifted the slides under the open editor, whose undo steps say "slide N",
    // so its Undo removed (and the library file lost) somebody else's slide.
    [TestMethod]
    public Task HoverPlusOnABlock_WhileItsEditorIsOpen_DoesNotMisdirectTheEditorsUndo() => HeadlessSession.Run(() =>
        WithPlaylistBlock((main, block) =>
        {
            var editor = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var vm = (SlideBlockEditorViewModel)editor.DataContext!;
            GroupSlideEdits.Insert(vm.Editing, 2, Slide("Added in the editor"), "Add Slide", regenerate: false);
            UiTestHelpers.Settle();

            PickFromHoverPlus(main, "Add Custom Slide");
            vm.UndoStack.Undo();
            UiTestHelpers.Settle();

            Assert.AreEqual("Line 1, Line 2", string.Join(", ", Texts(block)),
                "the editor's undo did not remove just the slide the editor added");
            editor.Close();
            UiTestHelpers.Settle();
        }));

    // like the slide menu's Delete / Duplicate and files dropped on a block: nothing is changed from the playlist
    [TestMethod]
    [DataRow("Add Custom Slide")]
    [DataRow("Add Media")]
    public Task HoverPlusOnABlock_OpensTheBlockEditorInsteadOfAdding(string choice) => HeadlessSession.Run(() =>
        WithPlaylistBlock((main, block) =>
        {
            Assert.IsFalse(SlideBlockEditorWindow.IsOpen(block.UUID));

            PickFromHoverPlus(main, choice);

            Assert.IsTrue(SlideBlockEditorWindow.IsOpen(block.UUID), "the block's editor did not open");
            Assert.AreEqual("Line 1, Line 2", string.Join(", ", Texts(block)));
            SlideBlockEditorWindow.Open(block).Close();
            UiTestHelpers.Settle();
        }));
}

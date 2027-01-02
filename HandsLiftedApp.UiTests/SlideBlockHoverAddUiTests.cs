using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Platform.Storage;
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
using ReactiveUI.Reactive;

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

    // Adding with the playlist's hover "+" once shifted the slides under the open editor, whose undo steps say
    // "slide N", so its Undo removed (and the library file lost) somebody else's slide.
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
            Assert.AreEqual("(blank), Line 1, Line 2, Added in the editor", string.Join(", ", Texts(block)));

            vm.UndoStack.Undo();
            UiTestHelpers.Settle();
            Assert.AreEqual("Line 1, Line 2, Added in the editor", string.Join(", ", Texts(block)));
            vm.UndoStack.Undo();
            UiTestHelpers.Settle();
            Assert.AreEqual("Line 1, Line 2", string.Join(", ", Texts(block)));

            editor.Close();
            UiTestHelpers.Settle();
        }));

    [TestMethod]
    public Task HoverPlusOnABlock_AddsToTheBlock_AndThePlaylistCanUndoIt() => HeadlessSession.Run(() =>
        WithPlaylistBlock((main, block) =>
        {
            var playlist = Globals.Instance.MainViewModel!.Playlist;
            playlist.UndoStack.Clear();

            PickFromHoverPlus(main, "Add Custom Slide");

            Assert.IsFalse(SlideBlockEditorWindow.IsOpen(block.UUID), "the editor opened");
            Assert.AreEqual("(blank), Line 1, Line 2", string.Join(", ", Texts(block)));
            Assert.AreEqual(3, ((SlideBlockItemInstance)playlist.Items[0]).Slides.Count);
            Assert.IsTrue(playlist.UndoStack.Undo());
            UiTestHelpers.Settle();
            Assert.AreEqual("Line 1, Line 2", string.Join(", ", Texts(block)));
        }));

    [TestMethod]
    public Task FilesDroppedOnABlock_AreAddedInOrder() => HeadlessSession.RunAsync(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockDrop_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var library = Globals.Instance.AppPreferences;
        string? previous = null;
        try
        {
            var main = UiTestHelpers.OpenMainWindow();
            library = Globals.Instance.AppPreferences;
            previous = library.MediaLibraryPath;
            library.MediaLibraryPath = dir;

            var block = new SlideBlockItem { Title = "Confession" };
            block.Items.Add(Slide("Line 1"));
            block.Items.Add(Slide("Line 2"));
            Globals.Instance.SlideBlockIndex.Register(block, Path.Combine(dir, "c.slideblock.xml"), dir);
            var playlist = Globals.Instance.MainViewModel!.Playlist;
            playlist.Items.Clear();
            var item = new SlideBlockItemInstance(playlist) { SlideBlockId = block.UUID };
            playlist.Items.Add(item);
            UiTestHelpers.Settle();
            playlist.UndoStack.Clear();

            var files = new List<IStorageItem>();
            foreach (var name in new[] { "one.png", "two.png" })
            {
                var path = Path.Combine(dir, name);
                File.WriteAllBytes(path, new byte[] { 1 });
                files.Add((await main.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!);
            }

            MessageBus.Current.SendMessage(new AddFilesToGroupItemCommand
                { SourceFiles = files, DestItemUUID = item.UUID, DestSlideIndex = 1 });
            UiTestHelpers.Settle();

            Assert.IsFalse(SlideBlockEditorWindow.IsOpen(block.UUID), "the editor opened");
            CollectionAssert.AreEqual(new[] { "one.png", "two.png" }, block.Items.Skip(1).Take(2)
                .Select(i => Path.GetFileName(((MediaGroupItem.MediaItem)i).SourceMediaFilePath)).ToArray());
            Assert.AreEqual(4, block.Items.Count);
            Assert.IsTrue(playlist.UndoStack.Undo(), "one step for all the files");
            UiTestHelpers.Settle();
            Assert.AreEqual("Line 1, Line 2", string.Join(", ", Texts(block)));
            main.Close();
        }
        finally
        {
            if (library != null && previous != null) library.MediaLibraryPath = previous;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task FilesDroppedOnAMediaGroup_AreAddedInOrder() => HeadlessSession.RunAsync(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "MediaGroupDrop_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var main = UiTestHelpers.OpenMainWindow();
        var preferences = Globals.Instance.AppPreferences!;
        var previous = preferences.MediaLibraryPath;
        try
        {
            preferences.MediaLibraryPath = dir;
            var playlist = Globals.Instance.MainViewModel!.Playlist;
            playlist.Items.Clear();
            var group = new MediaGroupItemInstance(playlist) { Title = "Notices" };
            playlist.Items.Add(group);
            UiTestHelpers.Settle();
            playlist.UndoStack.Clear();

            var files = new List<IStorageItem>();
            foreach (var name in new[] { "one.png", "two.png", "three.png" })
            {
                var path = Path.Combine(dir, name);
                File.WriteAllBytes(path, new byte[] { 1 });
                files.Add((await main.StorageProvider.TryGetFileFromPathAsync(new Uri(path)))!);
            }

            MessageBus.Current.SendMessage(new AddFilesToGroupItemCommand
                { SourceFiles = files, DestItemUUID = group.UUID, DestSlideIndex = 0 });
            UiTestHelpers.Settle();

            CollectionAssert.AreEqual(new[] { "one.png", "two.png", "three.png" }, group.Items
                .Select(i => Path.GetFileName(((MediaGroupItem.MediaItem)i).SourceMediaFilePath)).ToArray());
            Assert.AreEqual(3, group.Slides.Count);
            Assert.IsTrue(playlist.UndoStack.Undo(), "one step for all the files");
            Assert.AreEqual(0, group.Items.Count);
        }
        finally
        {
            preferences.MediaLibraryPath = previous;
            main.Close();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}

using Avalonia.Controls;
using Avalonia.VisualTree;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Core.Views.LibraryView;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class SlideBlockLibraryUiTests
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

    private static SlideBlockLibrary NewLibrary(string dir) =>
        new(new LibraryConfig.LibraryDefinition
        {
            Type = LibraryType.SlideBlock, Label = "Blocks", Directory = dir
        });

    private static SlideBlockItem WriteBlock(SlideBlockLibrary library, string title)
    {
        var block = new SlideBlockItem { Title = title };
        var slide = new CustomSlide();
        slide.SlideElements.Add(new TextElement { Text = title, X = 20, Y = 20, Width = 600, Height = 200 });
        block.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        library.CreateFile(block);
        return block;
    }

    [TestMethod]
    public Task LibraryList_ShowsBlockTitle_AndSlideBlockPreview() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockLibUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var window = UiTestHelpers.OpenMainWindow();
            var library = NewLibrary(dir);
            WriteBlock(library, "Confession");
            var vm = new LibraryQueryViewModel(new List<Library> { library });
            var view = new LibraryQueryView { DataContext = vm };
            window.Content = view;
            UiTestHelpers.Settle();

            Assert.IsTrue(vm.IsSlideBlockLibrary);
            Assert.IsTrue(WaitFor(() => vm.SearchResults?.Any() == true), "the block never listed");
            Assert.IsNotNull(view.FindByText<TextBlock>("Confession"), "the block row is not shown by title");
            Assert.IsNotNull(view.FindByText<Button>("New slide block"), "new slide block button not shown");

            vm.SelectedLibraryItem = vm.SearchResults!.First();
            Assert.IsTrue(WaitFor(() => vm.SelectedSlideBlock != null), "the preview never resolved the block");
            var preview = view.GetVisualDescendants().OfType<SlideBlockPreview>().First();
            UiTestHelpers.Settle();
            Assert.IsTrue(preview.IsVisible);
            Assert.AreEqual("Confession", vm.SelectedSlideBlock!.Title);

            // thumbnails draw on a debounce and the render queue: give them time before looking
            var thumb = preview.GetVisualDescendants().OfType<HandsLiftedApp.Core.Render.CustomSlide.CustomSlideThumbnail>().FirstOrDefault();
            Assert.IsNotNull(thumb, "the preview shows no slide thumbnail");
            WaitFor(() => thumb!.Source != null, 3000);
            window.Screenshot("slide-block-library");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task PreviewSizeSlider_ResizesTheSlideThumbnails() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockLibUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var window = UiTestHelpers.OpenMainWindow();
            var library = NewLibrary(dir);
            WriteBlock(library, "Confession");
            var vm = new LibraryQueryViewModel(new List<Library> { library });
            var view = new LibraryQueryView { DataContext = vm };
            window.Content = view;
            Assert.IsTrue(WaitFor(() => vm.SearchResults?.Any() == true), "the block never listed");
            vm.SelectedLibraryItem = vm.SearchResults!.First();
            Assert.IsTrue(WaitFor(() => vm.SelectedSlideBlock != null), "the preview never resolved the block");
            UiTestHelpers.Settle();

            var preview = view.GetVisualDescendants().OfType<SlideBlockPreview>().First();
            var slider = preview.GetVisualDescendants().OfType<HandsLiftedApp.Controls.ThumbnailSizeSlider>().Single();
            var thumb = preview.GetVisualDescendants()
                .OfType<HandsLiftedApp.Core.Render.CustomSlide.CustomSlideThumbnail>().First();
            var preferences = Globals.Instance.AppPreferences;
            var original = preferences.SlideBlockPreviewSizeMultiplier;
            try
            {
                slider.Value = 80;
                UiTestHelpers.Settle();
                Assert.AreEqual(64, thumb.Bounds.Height, 0.5, "default size changed");

                slider.Value = 150;
                UiTestHelpers.Settle();
                Assert.AreEqual(150, preferences.SlideBlockPreviewSizeMultiplier, "the size is not saved");
                Assert.AreEqual(120, thumb.Bounds.Height, 0.5, "the thumbnail did not grow");

                WaitFor(() => thumb.Source != null, 3000);
                window.Screenshot("slide-block-library-large-preview");
            }
            finally
            {
                preferences.SlideBlockPreviewSizeMultiplier = original;
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task NewSlideBlock_CreatesFile_ListsIt_AndOpensEditor() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockLibUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var library = NewLibrary(dir);

            var block = new SlideBlockItem { Title = "Fresh" };
            var path = library.CreateFile(block);
            SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();

            Assert.IsTrue(File.Exists(path), "no file written for the new block");
            Assert.IsTrue(path.EndsWith(".slideblock.xml"));
            Assert.IsTrue(library.Items.Any(i => i.FullFilePath == path), "the new block is not listed");
            Assert.IsTrue(SlideBlockEditorWindow.IsOpen(block.UUID), "the editor did not open");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });

    [TestMethod]
    public Task AddedBlock_EditedInEditor_UpdatesBothPlaylistsInstances() => HeadlessSession.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "SlideBlockLibUi_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            UiTestHelpers.OpenMainWindow();
            var library = NewLibrary(dir);
            var block = WriteBlock(library, "Shared");

            var playlistA = new PlaylistInstance();
            var playlistB = new PlaylistInstance();
            var a = new SlideBlockItemInstance(playlistA) { SlideBlockId = block.UUID };
            var b = new SlideBlockItemInstance(playlistB) { SlideBlockId = block.UUID };
            playlistA.Items.Add(a);
            playlistB.Items.Add(b);
            Assert.AreEqual(1, a.Slides.Count);
            Assert.AreEqual(1, b.Slides.Count);

            var window = SlideBlockEditorWindow.Open(block);
            UiTestHelpers.Settle();
            var insert = window.FindByText<Button>("Insert Item")!;
            window.Click(insert);
            UiTestHelpers.Settle();
            insert.FindFlyoutMenuItem("Add Slide")!.ClickInPopup();
            UiTestHelpers.Settle();

            Assert.IsTrue(WaitFor(() => a.Slides.Count == 2 && b.Slides.Count == 2),
                "playlist instances did not follow the edited block");
            Assert.IsFalse(playlistA.UndoStack.CanUndo, "block edit leaked into playlist A history");
            Assert.IsFalse(playlistB.UndoStack.CanUndo, "block edit leaked into playlist B history");
            var file = Directory.GetFiles(dir, "*.slideblock.xml").Single();
            Assert.IsTrue(WaitFor(() =>
                {
                    // the debounced save may be writing it right now
                    try { return File.ReadAllText(file).Split("SlideData").Length > 4; }
                    catch (IOException) { return false; }
                }),
                "the file on disk did not change");

            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}
